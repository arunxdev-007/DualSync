# DualSync

Play system audio on multiple outputs. Choose your usual output in system settings, then select additional speakers or headphones in DualSync.

<img width="1920" height="1080" alt="DualSync-screenshot" src="https://github.com/user-attachments/assets/44caa6b0-143c-4788-a967-9e71a5b73846" />

**[Download DualSync Setup for Windows x64 · 0.1.3 preview](https://github.com/arunxdev-007/DualSync/releases/download/v0.1.3-preview/DualSync-Setup-0.1.3-win-x64-unsigned-preview.exe)** · [Release notes and checksum](https://github.com/arunxdev-007/DualSync/releases/tag/v0.1.3-preview)

**Unsigned preview.** Windows SmartScreen may warn or block installation. Keep Windows protections enabled. If blocked, wait for a signed release or contact your administrator.

**Updating from 0.1.2 or earlier?** Exit DualSync from the tray and run Setup once. Start the installed copy. Beginning with 0.1.3, Windows checks GitHub on launch and daily. Choose **Settings → Install update** when available. Confirm to download, verify, install and restart. Routing stops during installation. Windows security checks still apply. [Installation guide](https://github.com/arunxdev-007/DualSync/blob/main/docs/installation.md)

| Platform | Desktop app | Audio path | Status |
| --- | --- | --- | --- |
| Windows x64 | WPF | WASAPI loopback with independent playback workers | Phase 1, hardware checks open |
| Linux x64 | Avalonia | PulseAudio monitor and individual output streams | Preview, real hardware unverified |
| macOS Apple silicon | Avalonia | Temporary Core Audio Multi-Output Device | Preview, real hardware unverified |

Windows includes volume, mute, manual delay, profiles, diagnostics, and background routing. The two preview apps support selecting devices, refresh, start and stop. Minimize the window to keep a preview session running. Closing it ends the session. All audio that follows your system output can be heard on the selected devices, including calls.

## Synchronized Windows playback for individual apps

Use **Sync → Start virtual routing** when you need to delay the Windows speakers to match wireless headphones. Ordinary **Start routing** copies the existing Windows output and cannot delay that original sound.

1. Keep your physical speakers as the Windows default. Use a separate, active virtual playback endpoint. DualSync recognizes Nahimic VAD and VB-Audio CABLE Input. Check the exact name shown under **Live app audio**. Leave Windows listening and other monitoring features off to avoid a second copy.
2. In **Devices**, select the physical headphones, then **Apply selection**. Leave the virtual endpoint unchecked.
3. Open **Sync**, set **Windows output delay**, and choose **Start virtual routing**. Use **Test play** to listen on both outputs. The test sends three tones into the virtual device.
4. Open **Volume mixer** and change only the desired app's output to the virtual device shown in DualSync. If the app is missing, play and pause audio in it first. The Windows default stays on the speakers.
5. Use the individual delay controls while listening. Increase speaker delay if the buds are late and reduce it if the speakers are late. During a live check with Realtek speakers and OnePlus Nord Buds 3r, 110 ms on Realtek and 0 ms on OnePlus sounded aligned. Bluetooth timing varies. The initial offset is manual. During virtual routing, DualSync smooths each queue’s timing error and adjusts playback speed by up to 0.1% to compensate for sustained drift. It cannot measure Bluetooth transmission or acoustic arrival time.
6. Keep the route running. **Run in background** keeps playback active when the window closes. After exiting DualSync, reselect the outputs and reapply your delay when starting a new session. To hear the app without DualSync, set that app's Windows output back to **Default**.

**Volume when upgrading:** Lower both devices before starting the updated virtual route. On supported 48 kHz float 5.1 and 7.1 virtual inputs, DualSync now preserves the level of front stereo channels. Earlier Windows stereo conversion could make the same audio substantially quieter. The app does not change Windows master volume.

The virtual source is pinned to its endpoint ID during recovery. A replacement with a different ID requires a new route. Diagnostics count samples skipped when shortening a delay as dropped frames. At 48 kHz, reducing the delay by 40 ms can discard 1,920 queued frames once.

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

**Phase 1 remains OPEN.** The 0.1.2 Windows packaging check passed 89 tests with six opt-in checks skipped. Previous builds were tested with OnePlus Nord Buds 3r and Realtek speakers. Physical loss of the extra output alone and changed-ID reconnection remain unverified. Repeat the live routing checks after changes to the application.

The delay slider specifies a manual queue offset. Automatic queue drift correction applies only to virtual routing. Two endpoint profiles of one headset are still one physical device.

## Windows background playback and appearance

On **Overview**, select available outputs below the signal map, choose **Apply selection**, then **Start routing**. Use **Devices** to manage an active selection. Enable **Settings → Run in background** to keep that routing session alive when you close the window. Launch DualSync again or double-click its notification area icon to return to the same window. Use **Stop routing** to end playback on the extra devices, or choose **Exit** from the tray to quit. Any system audio, including calls, can play on the selected outputs while the window is hidden.

Background mode lasts for the current Windows session. **Start with Windows** launches the app at sign-in. It does not automatically start a new audio route.

Choose an accent in **Settings → Appearance**. The selected color is saved locally. **Reduce motion** makes the change immediate.

On Windows, open **Overview** to see the default device and additional outputs. Select a device to open its controls, or use **Back** or **Esc** to return. The pulses illustrate input activity on enabled routes. They do not measure playback, delay or synchronization at the speakers.

Switch Windows sections with the left sidebar or Ctrl+1 through Ctrl+6. Rapid navigation interrupts the previous animation. Slider resets commit the target once while the thumb animates. Windows accessibility settings take precedence over the app's motion preference. For the Linux and macOS previews set `DUALSYNC_REDUCE_MOTION=1` before launch to disable custom feedback.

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

Release installer packaging is documented in [installation](docs/installation.md). The local upgrade from 0.1.1 to 0.1.2 preserved preferences and profiles. Clean-machine and installed audio checks remain open.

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
