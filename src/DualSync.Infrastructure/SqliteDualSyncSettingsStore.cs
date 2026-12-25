using System.Globalization;
using System.Text.Json;
using DualSync.Core;
using Microsoft.Data.Sqlite;

namespace DualSync.Infrastructure;

/// <summary>Local SQLite storage for routing profiles and application preferences.</summary>
public sealed class SqliteDualSyncSettingsStore : IDualSyncSettingsStore
{
    private readonly string _connectionString;
    private readonly object _initializeGate = new();
    private Task? _initializeTask;

    public SqliteDualSyncSettingsStore(string? databasePath = null)
    {
        databasePath ??= Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DualSync",
            "dualsync.db");
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        var fullPath = Path.GetFullPath(databasePath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
            Cache = SqliteCacheMode.Shared,
            ForeignKeys = true,
            DefaultTimeout = 5
        }.ToString();
    }

    public Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        Task initializeTask;
        lock (_initializeGate)
        {
            if (_initializeTask is null || _initializeTask.IsFaulted || _initializeTask.IsCanceled)
            {
                _initializeTask = InitializeCoreAsync();
            }

            initializeTask = _initializeTask;
        }

        return cancellationToken.CanBeCanceled
            ? initializeTask.WaitAsync(cancellationToken)
            : initializeTask;
    }

    private async Task InitializeCoreAsync()
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA foreign_keys = ON;
            CREATE TABLE IF NOT EXISTS Profiles (
                Id TEXT NOT NULL PRIMARY KEY,
                Name TEXT NOT NULL COLLATE NOCASE UNIQUE,
                UpdatedUtc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS ProfileOutputs (
                ProfileId TEXT NOT NULL REFERENCES Profiles(Id) ON DELETE CASCADE,
                EndpointId TEXT NOT NULL,
                Volume REAL NOT NULL,
                IsMuted INTEGER NOT NULL,
                DelayTicks INTEGER NOT NULL,
                PRIMARY KEY (ProfileId, EndpointId)
            );
            CREATE TABLE IF NOT EXISTS AppSettings (
                Id INTEGER NOT NULL PRIMARY KEY CHECK (Id = 1),
                Json TEXT NOT NULL
            );
            PRAGMA user_version = 1;
            """;
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AudioRoutingProfile>> GetProfilesAsync(
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var profiles = new Dictionary<Guid, ProfileBuilder>();

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT Id, Name, UpdatedUtc FROM Profiles ORDER BY Name COLLATE NOCASE;";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = Guid.Parse(reader.GetString(0));
                profiles.Add(id, new ProfileBuilder(
                    id,
                    reader.GetString(1),
                    DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind)));
            }
        }

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT ProfileId, EndpointId, Volume, IsMuted, DelayTicks
                FROM ProfileOutputs
                ORDER BY ProfileId, rowid;
                """;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!profiles.TryGetValue(Guid.Parse(reader.GetString(0)), out var profile))
                {
                    continue;
                }

                profile.Outputs.Add(new AudioRoutingProfileOutput(
                    reader.GetString(1),
                    new AudioOutputSettings(
                        reader.GetDouble(2),
                        reader.GetInt32(3) != 0,
                        TimeSpan.FromTicks(reader.GetInt64(4)))));
            }
        }

        return Array.AsReadOnly(profiles.Values.Select(profile => profile.Build()).ToArray());
    }

    public async Task SaveProfileAsync(
        AudioRoutingProfile profile,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ValidateProfile(profile);
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = """
                INSERT INTO Profiles (Id, Name, UpdatedUtc)
                VALUES ($id, $name, $updated)
                ON CONFLICT(Id) DO UPDATE SET Name = excluded.Name, UpdatedUtc = excluded.UpdatedUtc;
                """;
            command.Parameters.AddWithValue("$id", profile.Id.ToString("D"));
            command.Parameters.AddWithValue("$name", profile.Name.Trim());
            command.Parameters.AddWithValue("$updated", profile.UpdatedAtUtc.ToUniversalTime().ToString("O"));
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = "DELETE FROM ProfileOutputs WHERE ProfileId = $id;";
            command.Parameters.AddWithValue("$id", profile.Id.ToString("D"));
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        foreach (var output in profile.Outputs)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = """
                INSERT INTO ProfileOutputs (ProfileId, EndpointId, Volume, IsMuted, DelayTicks)
                VALUES ($profileId, $endpointId, $volume, $muted, $delay);
                """;
            command.Parameters.AddWithValue("$profileId", profile.Id.ToString("D"));
            command.Parameters.AddWithValue("$endpointId", output.EndpointId);
            command.Parameters.AddWithValue("$volume", output.Settings.Volume);
            command.Parameters.AddWithValue("$muted", output.Settings.IsMuted ? 1 : 0);
            command.Parameters.AddWithValue("$delay", output.Settings.DelayOffset.Ticks);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteProfileAsync(Guid profileId, CancellationToken cancellationToken = default)
    {
        if (profileId == Guid.Empty)
        {
            throw new ArgumentException("Profile ID cannot be empty.", nameof(profileId));
        }

        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Profiles WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", profileId.ToString("D"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<ApplicationSettings> GetApplicationSettingsAsync(
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Json FROM AppSettings WHERE Id = 1;";
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (value is not string json)
        {
            return new ApplicationSettings();
        }

        return JsonSerializer.Deserialize<ApplicationSettings>(json) ?? new ApplicationSettings();
    }

    public async Task SaveApplicationSettingsAsync(
        ApplicationSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO AppSettings (Id, Json) VALUES (1, $json)
            ON CONFLICT(Id) DO UPDATE SET Json = excluded.Json;
            """;
        command.Parameters.AddWithValue("$json", JsonSerializer.Serialize(settings));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static void ValidateProfile(AudioRoutingProfile profile)
    {
        if (profile.Id == Guid.Empty)
        {
            throw new ArgumentException("Profile ID cannot be empty.", nameof(profile));
        }

        var name = profile.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 80)
        {
            throw new ArgumentException("Profile name must contain 1 to 80 characters.", nameof(profile));
        }

        ArgumentNullException.ThrowIfNull(profile.Outputs);
        if (profile.Outputs.Any(output => output is null || string.IsNullOrWhiteSpace(output.EndpointId) || output.Settings is null))
        {
            throw new ArgumentException("Profile outputs must contain endpoint IDs and settings.", nameof(profile));
        }

        if (profile.Outputs.Select(output => output.EndpointId)
            .Distinct(StringComparer.OrdinalIgnoreCase).Count() != profile.Outputs.Count)
        {
            throw new ArgumentException("A profile cannot contain the same output endpoint more than once.", nameof(profile));
        }
    }

    private sealed class ProfileBuilder(Guid id, string name, DateTimeOffset updatedAtUtc)
    {
        public List<AudioRoutingProfileOutput> Outputs { get; } = [];

        public AudioRoutingProfile Build() => new(
            id,
            name,
            Array.AsReadOnly(Outputs.ToArray()),
            updatedAtUtc);
    }
}
