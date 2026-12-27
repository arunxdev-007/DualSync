# Install DualSync on Windows

[Download Setup for Windows x64 · 0.1.3 preview](https://github.com/arunxdev-007/DualSync/releases/download/v0.1.3-preview/DualSync-Setup-0.1.3-win-x64-unsigned-preview.exe) · [Release notes and SHA-256 checksum](https://github.com/arunxdev-007/DualSync/releases/tag/v0.1.3-preview)

**Unsigned preview.** Windows SmartScreen may warn about an unrecognized app or unknown publisher. If Windows blocks the file, leave the protection in place. Wait for a trusted signed release or contact your administrator. A matching checksum verifies file integrity only. See [Microsoft’s SmartScreen guidance](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation).

1. Exit an older copy of DualSync from the notification area. Closing the window may leave audio routing active.
2. Download the setup executable from the release. Setup includes the .NET desktop runtime. No ZIP extraction, separate runtime download or administrator rights are normally required.
3. Run Setup if permitted. The desktop shortcut is optional. Open DualSync from the Start menu.
4. Before starting a virtual route, lower both device volumes. Read the [virtual routing guide](../README.md#synchronized-windows-playback-for-individual-apps) to choose your audio source.

Setup installs for the current account under `%LOCALAPPDATA%\Programs\DualSync`. The earlier portable version remains in its original folder. If you used **Start with Windows** in a portable copy, turn it off in that copy and re-enable it in the installed app.

To uninstall, reset any apps routed to a virtual device to **Default** in Windows Volume mixer, exit DualSync, then open **Settings → Apps → Installed apps → DualSync → Uninstall**. The uninstaller keeps profiles and preferences under `%LOCALAPPDATA%\DualSync`.

## Upgrade an existing copy

**Updating from 0.1.2 or earlier?** Exit DualSync from the tray and run Setup once. Start the installed copy. Beginning with 0.1.3, Windows checks GitHub on launch and daily. Choose **Settings → Install update** when available. Confirm to download, verify, install and restart. Routing stops during installation. Windows security checks still apply. [Installation guide](https://github.com/arunxdev-007/DualSync/blob/main/docs/installation.md)

## Build a preview

Use Windows x64, the .NET SDK pinned in [global.json](../global.json), NuGet access, and [Inno Setup 7](https://jrsoftware.org/inno-setup/downloads). Check the compiler’s license for your distribution. From the repository root run

```powershell
.\installer\Build-Installer.ps1 -UnsignedPreview
```

The vector icon is stored in `src/DualSync.App/Assets/DualSyncMark.xaml`. After changing it, run `powershell.exe -NoProfile -STA -File tools\Build-WindowsIcon.ps1` to regenerate the multi-size Windows icon.

The setup script publishes a self-contained win-x64 build to a fresh directory, compiles Setup and writes the executable and a SHA-256 file to `artifacts\installer`. Use `-CompilerPath` if the compiler is installed elsewhere. Verify a download in PowerShell with

```powershell
Get-FileHash .\DualSync-Setup-0.1.3-win-x64-unsigned-preview.exe -Algorithm SHA256
```

Compare the hash to the release checksum. Publish only the intended installer and its matching checksum.

## Build with trusted signing

Provide a valid code-signing identity with a private key in the current user's Personal certificate store and Windows SDK SignTool on PATH (or supply `-SignToolPath`). Keep credentials out of the repository. Supply the certificate thumbprint in the environment and run

```powershell
.\installer\Build-Installer.ps1 -CertificateThumbprint $env:DUALSYNC_SIGNING_THUMBPRINT
```

The script signs DualSync binaries with SHA-256 and an RFC 3161 timestamp. Pass `-TimestampUrl` to choose a different timestamp service. [Inno Setup signing](https://jrsoftware.org/ishelp/topic_setup_signtool.htm) covers Setup and the uninstaller. The build verifies the expected publisher certificate and timestamp on the app binaries and installer. Verify the installed uninstaller separately. The signing path still needs an end-to-end run with a trusted certificate. Newly signed downloads can still trigger SmartScreen until they gain reputation.

## Release checks

Test installation as a standard user on a clean Windows x64 machine without .NET. Check app launch, shortcuts, installed audio routing, upgrades from an older version, startup registration, and removal with profile retention. See [verification notes](verification.md) for completed checks.

## Publishing in-app updates

Increment Version and FileVersion together. Build Setup under the original Windows user using PowerShell 7. The packaging script uses the local Windows CNG key DualSync.Update.v1 to sign the installer filename and SHA-256. Keep this key private and available. Losing it requires a manual migration to another trusted key. This signature is independent of Windows Authenticode.

Publish the generated EXE, .exe.sig and .exe.sha256 together without renaming. For unsigned previews use a GitHub prerelease tagged vX.Y.Z-preview. For signed stable builds use vX.Y.Z. Always increase the numeric version. The Windows client considers both channels in the latest 30 releases, checks the GitHub asset digest and embedded public key, and refuses unverified downloads.