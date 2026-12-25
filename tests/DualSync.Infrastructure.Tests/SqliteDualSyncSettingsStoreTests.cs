using DualSync.Core;
using DualSync.Infrastructure;

namespace DualSync.Infrastructure.Tests;

public sealed class SqliteDualSyncSettingsStoreTests
{
    [Fact]
    public async Task SavesAndLoadsProfilesAndApplicationSettings()
    {
        var directory = CreateTestDirectory();
        try
        {
            var store = new SqliteDualSyncSettingsStore(Path.Combine(directory, "dualsync.db"));
            var profileId = Guid.NewGuid();
            var profile = new AudioRoutingProfile(
                profileId,
                "Movie night",
                [
                    new("speaker-one", new AudioOutputSettings(0.75, false, TimeSpan.FromMilliseconds(120))),
                    new("headphones-two", new AudioOutputSettings(0.45, true, TimeSpan.FromMilliseconds(240)))
                ],
                new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
            var settings = new ApplicationSettings(
                StartWithWindows: true,
                MinimizeToTray: true,
                StartMinimized: false,
                NotificationsEnabled: false,
                DefaultProfileId: profileId);

            await store.SaveProfileAsync(profile, TestContext.Current.CancellationToken);
            await store.SaveApplicationSettingsAsync(settings, TestContext.Current.CancellationToken);

            var profiles = await store.GetProfilesAsync(TestContext.Current.CancellationToken);
            var loadedSettings = await store.GetApplicationSettingsAsync(TestContext.Current.CancellationToken);
            Assert.Single(profiles);
            Assert.Equal(profile.Name, profiles[0].Name);
            Assert.Equal(profile.Outputs, profiles[0].Outputs);
            Assert.Equal(profile.UpdatedAtUtc, profiles[0].UpdatedAtUtc);
            Assert.Equal(settings, loadedSettings);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ReplacesOutputsAndDeletesProfileTransactionally()
    {
        var directory = CreateTestDirectory();
        try
        {
            var store = new SqliteDualSyncSettingsStore(Path.Combine(directory, "dualsync.db"));
            var profileId = Guid.NewGuid();
            await store.SaveProfileAsync(new AudioRoutingProfile(
                profileId,
                "Travel",
                [new("old-output", new AudioOutputSettings())],
                DateTimeOffset.UtcNow), TestContext.Current.CancellationToken);

            var replacement = new AudioRoutingProfile(
                profileId,
                "Travel",
                [new("new-output", new AudioOutputSettings(volume: 0.4))],
                DateTimeOffset.UtcNow.AddMinutes(1));
            await store.SaveProfileAsync(replacement, TestContext.Current.CancellationToken);

            var updated = Assert.Single(await store.GetProfilesAsync(TestContext.Current.CancellationToken));
            Assert.Equal("new-output", Assert.Single(updated.Outputs).EndpointId);

            await store.DeleteProfileAsync(profileId, TestContext.Current.CancellationToken);
            Assert.Empty(await store.GetProfilesAsync(TestContext.Current.CancellationToken));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task RejectsDuplicateEndpointIdsAndInvalidProfileNames()
    {
        var directory = CreateTestDirectory();
        try
        {
            var store = new SqliteDualSyncSettingsStore(Path.Combine(directory, "dualsync.db"));
            var duplicateProfile = new AudioRoutingProfile(
                Guid.NewGuid(),
                "Duplicates",
                [
                    new("endpoint", new AudioOutputSettings()),
                    new("ENDPOINT", new AudioOutputSettings())
                ],
                DateTimeOffset.UtcNow);

            await Assert.ThrowsAsync<ArgumentException>(() => store.SaveProfileAsync(
                duplicateProfile,
                TestContext.Current.CancellationToken));
            await Assert.ThrowsAsync<ArgumentException>(() => store.SaveProfileAsync(
                duplicateProfile with { Name = " " },
                TestContext.Current.CancellationToken));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateTestDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "DualSync.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }
}
