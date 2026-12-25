# Installation and release packaging

## Current installer status

The repository contains an Inno Setup script and build script. The last successful run generated `artifacts/installer/DualSync-Setup-0.1.0-win-x64.exe`. This installer has not been run on a clean machine; installation, upgrade, launch, uninstall, and preservation of user settings have not been verified. The generated setup is unsigned and is not a production release.

The installer is framework-dependent. It checks for the 64-bit .NET Desktop Runtime 10.0 before installing DualSync. WPF requires the Desktop Runtime, not only the base .NET runtime. Obtain the supported x64 runtime from [Microsoft's .NET Windows installation guide](https://learn.microsoft.com/en-us/dotnet/core/install/windows). .NET 10's Windows support table currently limits Windows 10 to LTSC and Enterprise editions; validate the exact edition and servicing lifecycle before deployment.

## Build the installer

Requirements:

- Windows x64.
- .NET 10 SDK (the repository pins the SDK in `global.json`).
- Inno Setup 7. The script was built with Inno Setup 7.1.1. The official project lists 7.x as its recommended version: [Inno Setup downloads](https://jrsoftware.org/inno-setup/downloads).
- NuGet access for restore.

From the repository root:

```powershell
.\installer\Build-Installer.ps1
```

The script publishes `src/DualSync.App/DualSync.App.csproj` in Release for `win-x64`, then invokes `ISCC.exe` on `installer/DualSync.iss`. The output goes to the ignored `artifacts/installer` directory. Supply a nonstandard compiler path with `-CompilerPath`.

Inno Setup's official documentation explains [command-line compilation](https://jrsoftware.org/inno-setup/documentation/topic_compilercmdline.htm). Review the Inno Setup license for the distribution context; the official project asks commercial users to purchase a license.

## Install, upgrade, and uninstall checks still required

On a clean approved Windows x64 test machine with the .NET Desktop Runtime 10.0 installed:

1. Install the setup package and confirm Start menu and optional desktop shortcuts.
2. Launch DualSync and check profile/database creation, endpoint enumeration, tray behavior, and logs.
3. Install a newer build over the same version and confirm the existing profile/settings database is preserved.
4. Uninstall from Windows installed apps and confirm the application files and shortcuts are removed.
5. Confirm user data under `%LocalAppData%\DualSync` is retained unless an explicit data-removal option is added in a later release.
6. Repeat audio capture and multi-output acceptance checks after installation.

Do not distribute the current unsigned package as a production release. Add a trusted signing identity and timestamped signing step before public distribution, then validate SmartScreen and update behavior.
