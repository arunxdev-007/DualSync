# DualSync

Play system audio on multiple outputs. Choose your usual output in system settings, then select additional speakers or headphones in DualSync.

| Platform | Desktop app | Audio path | Status |
| --- | --- | --- | --- |
| Windows x64 | WPF | WASAPI loopback with independent playback workers | Phase 1, hardware checks open |
| Linux x64 | Avalonia | PulseAudio monitor and individual output streams | Preview, real hardware unverified |
| macOS Apple silicon | Avalonia | Temporary Core Audio Multi-Output Device | Preview, real hardware unverified |

Windows includes volume, mute, manual delay, profiles, diagnostics, and background routing. The two preview apps support selecting devices, refresh, start and stop. Minimize the window to keep a preview session running. Closing it ends the session. All audio that follows your system output can be heard on the selected devices, including calls.

## Linux and macOS quick start

Install the .NET SDK specified in [global.json](global.json). On Ubuntu install `build-essential pkg-config libpulse-dev libjson-c-dev` and use an active PulseAudio or PipeWire Pulse session. On macOS install Xcode Command Line Tools. Build on the target system so the correct native helper is included.

```sh
dotnet build DualSync.Unix.sln -c Release
dotnet test DualSync.Unix.sln -c Release --no-build
dotnet run --project src/DualSync.Desktop -c Release --no-build
```

On macOS, Start temporarily changes the default output. Stop restores the original device if it is available and you have not manually switched outputs. See [platform notes and recovery steps](docs/platforms.md).

The [GitHub workflow](.github/workflows/build.yml) builds self-contained preview archives for each platform. Download artifacts only from a successful run on a trusted revision. The archives are unsigned development builds.

## Project status

**Phase 1 remains OPEN.** A previous build passed 67 distinct tests across regular and opt-in runs, including recovery with OnePlus Nord Buds 3r as primary and Realtek speakers as the extra output. Physical loss of the extra output alone and changed-ID reconnection remain unverified. Repeat the live routing checks after changes to the application.

The delay slider is a manual queue offset. It is not a measured latency value; device clock drift, Bluetooth buffering, and acoustic arrival time are not measured or corrected. Two endpoint profiles of one headset are still one physical device.

## Windows background playback and appearance

Select additional devices under **Devices**, apply the selection, then choose **Start routing** on Overview. Enable **Settings → Run in background** to keep that routing session alive when you close the window. Launch DualSync again or double-click its notification area icon to return to the same window. Use **Stop routing** to end playback on the extra devices, or choose **Exit** from the tray to quit. Any system audio, including calls, can play on the selected outputs while the window is hidden.

Background mode lasts for the current Windows session. **Start with Windows** launches the app at sign-in. It does not automatically start a new audio route.

Choose an accent in **Settings → Appearance**. The selected color is saved locally. **Reduce motion** makes the change immediate.

Each Windows section has its own entrance. Switch sections with the sidebar or Ctrl+1 through Ctrl+6. Rapid navigation interrupts the previous animation. Slider resets commit the target once while the thumb animates. Windows accessibility settings take precedence over the app's motion preference. For the Linux and macOS previews set `DUALSYNC_REDUCE_MOTION=1` before launch to disable custom feedback.

## Build on Windows

Requirements: Windows x64, the .NET 10 SDK pinned in `global.json`, and NuGet access.

```powershell
dotnet restore DualSync.sln
dotnet build DualSync.sln --no-restore
```

Run tests on an approved Windows host whose existing Application Control policy permits the generated test modules and dependencies:

```powershell
dotnet test DualSync.sln
```

Run `dotnet run -c Release --project tools/DualSync.DisplayCheck` to render the six WPF pages with sample data in all four accents at 100%, 125%, 150%, 175% and 200%. The check verifies the live action color and horizontal button bounds. It leaves Windows scaling unchanged. A physical monitor transition and playback with the window hidden require separate live checks.

Run `dotnet run -c Release --project tools/DualSync.DisplayCheck -- --motion` on Windows to exercise page transitions, rapid switching, theme changes, a button click, slider reset and reduced motion in an isolated WPF window. This checks final visual state and interaction logic. It does not measure frame rate.

Current test execution and exact blockers are recorded in [verification notes](docs/verification.md). Compilation is never counted as test execution. Do not change or bypass Application Control.

## Launch from source

After building, launch:

```powershell
.\src\DualSync.App\bin\Debug\net10.0-windows\DualSync.App.exe
```

Release installer packaging is documented in [installation](docs/installation.md). The current installer has not passed clean-machine install/uninstall or runtime audio acceptance.

## Documentation

- [User guide](docs/user-guide.md)
- [Installation and release packaging](docs/installation.md)
- [Troubleshooting](docs/troubleshooting.md)
- [Developer setup](docs/developer-setup.md)
- [Architecture overview](docs/architecture-overview.md)
- [Hardware compatibility and test procedure](docs/hardware-compatibility.md)
- [Roadmap and acceptance status](docs/roadmap.md)
- [Verification results](docs/verification.md)
- [Foundation architecture decision](docs/architecture/decisions/0001-foundation-and-boundaries.md)
