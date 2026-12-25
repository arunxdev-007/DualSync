# Developer setup

## Requirements

- Windows x64 for the WPF and native Core Audio projects.
- .NET SDK 10.0.405 or a later permitted servicing patch in the pinned feature band (`global.json`).
- NuGet access.
- An approved Windows Application Control environment for test execution. Do not change policy to run this repository's generated binaries.
- Optional: Inno Setup 7 to compile the installer.

## Restore and build

```powershell
dotnet restore DualSync.sln
dotnet build DualSync.sln --no-restore
```

To run tests on an approved host:

```powershell
dotnet test DualSync.sln
```

Earlier runs encountered Application Control error `0x800711C7`. The latest runs completed without policy changes. See [verification notes](verification.md) and [manual verification](manual-verification.md) for both live tests.

## Opt-in live loopback check

Only run on an approved Windows host with a working multimedia default endpoint and non-silent system audio actively playing:

```powershell
$env:DUALSYNC_EXPECT_SYSTEM_AUDIO = '1'
dotnet test tests/DualSync.Platform.Windows.Tests --filter FullyQualifiedName~CapturesSamplesFromSystemMixWhenAudioIsPlaying
Remove-Item Env:DUALSYNC_EXPECT_SYSTEM_AUDIO
```

The test waits for actual non-empty samples, checks finite values and a measurable signal in the normalized format, checks the reported drop count, then disposes capture. Follow it with the normal Windows test suite to exercise capture restart. A test run without this variable skips the live sample test.

## Solution map

See [architecture overview](architecture-overview.md). Packages are centrally pinned in `Directory.Packages.props`. Test projects target Core models, bounded audio/routing, endpoint behavior, Windows adapters, and SQLite/logging infrastructure.

## Installer

Run `installer\Build-Installer.ps1` after installing the .NET SDK and Inno Setup 7. It creates a Release `win-x64` framework-dependent publish and compiles an installer under `artifacts\installer`. The target machine needs the x64 .NET Desktop Runtime 10.0. The current installer has not gone through clean-machine install, upgrade, audio, or uninstall acceptance.
