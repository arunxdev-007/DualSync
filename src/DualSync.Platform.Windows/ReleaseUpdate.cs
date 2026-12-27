using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DualSync.Platform.Windows;

public sealed record ReleaseUpdate(Version Version, string FileName, string Url, long Size, string Hash)
{
    private const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEKNaElVrUnG16s4S5e4irvwacFeAVwm7n8cc2f/LFscI2odSOu+WCrTD8o9b+zBFWHiGLlGBivfiycvEfyP7M8g==";
    private static readonly HttpClient Client = new() { DefaultRequestHeaders = { { "User-Agent", "DualSync-Updater" } } };

    public static async Task<ReleaseUpdate?> CheckAsync(Version current, CancellationToken token)
    {
        using var feed = JsonDocument.Parse(await Client.GetByteArrayAsync(
            "https://api.github.com/repos/arunxdev-007/DualSync/releases?per_page=30", token));
        return Select(feed.RootElement, current);
    }

    internal static ReleaseUpdate? Select(JsonElement feed, Version current)
    {
        ReleaseUpdate? best = null;
        foreach (var item in feed.EnumerateArray())
        {
            if (item.GetProperty("draft").GetBoolean()) continue;
            var tag = item.GetProperty("tag_name").GetString()!;
            var preview = item.GetProperty("prerelease").GetBoolean();
            var suffix = preview ? "-preview" : "";
            if (!tag.StartsWith('v') || !Version.TryParse(tag[1..].Split('-')[0], out var v)
                || v.Build < 0 || v.Revision >= 0 || tag != $"v{v}{suffix}" || v <= (best?.Version ?? current)) continue;

            var name = $"DualSync-Setup-{v}-win-x64{(preview ? "-unsigned-preview" : "")}.exe";
            var url = $"https://github.com/arunxdev-007/DualSync/releases/download/{tag}/{name}";
            var assets = item.GetProperty("assets").EnumerateArray().ToArray();
            if (!assets.Any(a => a.GetProperty("browser_download_url").GetString() == url + ".sig")) continue;
            foreach (var asset in assets)
            {
                if (asset.GetProperty("browser_download_url").GetString() != url) continue;
                var size = asset.GetProperty("size").GetInt64();
                var digest = asset.GetProperty("digest").GetString();
                if (size is > 0 and <= 300_000_000 && digest is { Length: 71 }
                    && digest.StartsWith("sha256:", StringComparison.Ordinal) && digest[7..].All(Uri.IsHexDigit))
                    best = new(v, name, url, size, digest[7..].ToLowerInvariant());
            }
        }
        return best;
    }

    internal bool Verify(byte[] signature, ECDsa key) =>
        key.VerifyData(Encoding.ASCII.GetBytes(FileName + "\n" + Hash), signature, HashAlgorithmName.SHA256);

    public async Task<string> DownloadAsync(CancellationToken token)
    {
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PublicKey), out _);
        if (!Verify(await Client.GetByteArrayAsync(Url + ".sig", token), key))
            throw new InvalidDataException("Invalid release signature.");

        var folder = Directory.CreateTempSubdirectory("DualSync-");
        var path = Path.Combine(folder.FullName, FileName);
        try
        {
            using var input = await Client.GetStreamAsync(Url, token);
            await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[81920];
                int read;
                while ((read = await input.ReadAsync(buffer, token)) > 0)
                {
                    if (output.Position + read > Size) throw new InvalidDataException();
                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), token);
                }
                if (output.Position != Size || Convert.ToHexStringLower(hash.GetHashAndReset()) != Hash)
                    throw new InvalidDataException("Installer download mismatch.");
            }
            await File.WriteAllTextAsync(path + ":Zone.Identifier", $"[ZoneTransfer]\r\nZoneId=3\r\nHostUrl={Url}\r\n", token);
            return path;
        }
        catch
        {
            File.Delete(path);
            throw;
        }
    }
}
