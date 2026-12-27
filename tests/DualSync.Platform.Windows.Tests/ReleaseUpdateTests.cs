using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DualSync.Platform.Windows;

namespace DualSync.Platform.Windows.Tests;

public class ReleaseUpdateTests
{
    [Theory]
    [InlineData("0.1.2", false, true, true)]
    [InlineData("0.1.3", false, true, false)]
    [InlineData("0.1.4", false, true, false)]
    [InlineData("0.1.2", true, true, false)]
    [InlineData("0.1.2", false, false, false)]
    public void FiltersReleases(string current, bool draft, bool signature, bool expected)
    {
        const string url = "https://github.com/arunxdev-007/DualSync/releases/download/v0.1.3-preview/DualSync-Setup-0.1.3-win-x64-unsigned-preview.exe";
        var feed = JsonSerializer.SerializeToElement(new[] { new {
            draft, prerelease = true, tag_name = "v0.1.3-preview",
            assets = new object[] {
                new { browser_download_url = url, size = 123, digest = "sha256:" + new string('a', 64) },
                new { browser_download_url = signature ? url + ".sig" : "https://example.org/file.sig" }
            }
        } });
        Assert.Equal(expected, ReleaseUpdate.Select(feed, Version.Parse(current)) != null);
    }

    [Fact]
    public void SignatureBindsVersionAndContents()
    {
        using var key = ECDsa.Create();
        var update = new ReleaseUpdate(new Version(1, 0), "setup.exe", "", 123, "hash");
        var signature = key.SignData(Encoding.ASCII.GetBytes("setup.exe\nhash"), HashAlgorithmName.SHA256);
        Assert.True(update.Verify(signature, key));
        Assert.False((update with { Hash = "other" }).Verify(signature, key));
        Assert.False((update with { FileName = "new.exe" }).Verify(signature, key));
    }
}
