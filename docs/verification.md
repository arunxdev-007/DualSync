# DualSync verification record

## Windows installer preview 0.1.2

The Windows x64 development PC upgraded from the per-user 0.1.1 preview to 0.1.2. The registered version, install directory, bundled runtime, Start menu and desktop shortcut targets, and installed icon were checked. Profile database and preference file hashes matched across the upgrade. The desktop shortcut launched a responsive 0.1.2 window. Automated motion checks and 120 detached page renders passed. The new Settings link opens the release list for manual updates. Clean-machine acceptance, code signing and installed audio checks remain open.

## Windows installer preview 0.1.1

The Windows x64 Release solution and Desktop test project built with zero warnings and errors. Core (8), Audio (45), Devices (9), Infrastructure (4), Platform.Windows (16) and Desktop (7) passed. Six opt-in Windows tests were skipped. No test was blocked by Application Control in this run.

Inno Setup 7.1.1 produced an explicitly unsigned preview. On the development PC, the per-user install and same-version reinstall registered the application and both shortcuts. Uninstall removed the program directory, shortcuts and Installed apps entry. The profile database and preferences file had identical hashes before installation and after removal. A fresh install launched from the Start menu and loaded the bundled runtime from the install directory. Missing signing credentials were rejected when a signed build was requested.

**Phase 1 remains OPEN.** A clean Windows machine, upgrades across versions, actual signed installation, downloaded-file SmartScreen behavior, and audio through the installed copy were not tested in this pass.

## Desktop animation upgrade • Windows x64

**Phase 1 remains OPEN.** The Windows Release app opened and responded with the saved Electric Violet preference. No physical duplication, synchronization or disconnect test was performed in this pass.

- `dotnet build DualSync.sln -c Release --no-restore` and `dotnet build DualSync.Unix.sln -c Release --no-restore` completed on Windows with zero warnings and errors. The Unix build here covers managed code only. Native helpers and playback require their own operating systems.
- `dotnet test tests/DualSync.<suite>.Tests -c Release --no-build --no-restore` ran for Core (8 passed), Audio (34), Devices (9), Infrastructure (4), Platform.Windows (6 passed, 6 skipped) and Desktop (7). Total 68 passed, 0 failed, 6 opt-in skips, no Application Control blocks. The skipped cases cover hotplug, two cancellation scenarios, active and observed routes, and capture with playing audio.
- `dotnet run -c Release --project tools/DualSync.DisplayCheck --no-restore -- --motion --preview` exercised six pages, 30 rapid navigation changes, four accents, reset and the map. Simulated inputs covered output identity, isolated volume change, back during opening, device removal, silence and 50 reduced-motion cycles. The isolated output test uses a fake settings writer. It does not drive a speaker.
- `dotnet run --project tools/DualSync.DisplayCheck -c Release --no-build` passed 120 detached page renders (six views, four palettes and five scales from 100% through 200%) with device control bounds checked separately. This is simulated scaling.
- The final hidden WPF host measured 292 composition intervals, median 6.9 ms, 95th percentile 21.0 ms and 19 intervals over 16.7 ms. The initial Debug sample had 245 intervals, median 7.0 ms and 95th percentile 21.0 ms. Different runs varied substantially. These callbacks do not measure displayed frame rate or establish a performance improvement.

Outstanding checks include physical 60/120 Hz frame pacing and memory under load, assistive technology, monitor changes, background routing through tray restore, additional-output loss, changed IDs, and audible playback with the current build on each platform. Older hardware results below apply only to their respective builds.

## Windows x64 • 25 December 2026

**Phase 1 remains OPEN.** The Debug solution compiled with zero warnings and errors. The WPF window opened after the input meter binding fix. Overview identified Realtek speakers as primary. Devices showed OnePlus Nord Buds 3r as primary after connection and refresh.

Results below count each distinct case once using its latest result across project and filtered runs. No Application Control blocks occurred during this pass. The earlier 0x800711C7 failures are historical. Windows policy was unchanged.

| Project | Passed | Evidence |
| --- | ---: | --- |
| Core | 8 | Output defaults and validation |
| Audio | 34 | Buffer, overflow, contention, allocation, fan-out, recovery, cancellation and disposal with fakes |
| Devices | 9 | Selection, enumeration and queued lifecycle events with fakes |
| Infrastructure | 4 | Logging, SQLite profile order, deletion and settings |
| Platform.Windows | 12 | Six regular tests and six opt-in live cases |
| Total | 67 | 0 remaining failures, 0 policy blocks |

The first Infrastructure run failed three cases. Cleanup masked a log assertion and profile ordering difference. Tests now check the message suffix, release the logger even on failure and verify the saved output sequence. SQLite connections close without pooling. The four cases passed on retest.

## Live evidence

- A quiet 44.1 kHz mono PCM tone played through Windows during the opt-in loopback run. The test observed finite non-silent samples in the requested 48 kHz stereo float stream, complete frames and positive drops after 750 ms without reading the 500 ms ring. Windows session stop, disposal and restart tests passed. Exact resampling fidelity and channel separation were not measured.
- The routing engine captured Headphones (OnePlus Nord Buds 3r) and drove Speakers (Realtek(R) Audio). Two initial single-tone trials timed out. In the instrumented trial the second stream contained audio but the detector could not identify the tone reliably in the mix. The revised test detected 970, 1570 and 1230 Hz in order at the secondary WASAPI loopback, each for two consecutive 100 ms blocks at over ten times the neighbouring bin energy. The worker was running and the engine stopped with no registered outputs. This measures digital delivery only. It does not measure acoustic timing or Bluetooth synchronization.
- Both three-tone runs reached the Realtek loopback while OnePlus Nord Buds 3r was the Windows multimedia default. The listener confirmed hearing the tones on both devices in both runs. Timing was not measured.
- The framework-dependent win-x64 installer compiled. Clean install, upgrade, uninstall and signing remain open.

## Recovery and desktop checks

- The coordinator test linked the desktop coordinator source without WPF. The first attempt timed out identifying the initial probe. On retry the initial probe passed at 11:29:27 local time, generation 1. At 11:30:06 Realtek became primary with zero extra workers, generation 3. At 11:30:13 OnePlus was primary again with one Realtek worker and a passing probe, generation 5. At 11:30:19 capture and workers were still stopped. The listener reported both devices. This was a same-ID recovery.
- Separate live engine tests stopped and disposed capture at the recovery transition. The stop case also restarted successfully. Deterministic tests cover obsolete callbacks, discarded queues and retry limits.
- The app-only observer initially timed out with silence while the desktop app was stopped. After starting routing in Overview, the independent observer passed without creating another route. Logs confirmed a stop, restart and clean exit with active routing. The shutdown dialog seen before the fix did not recur.
- The Realtek selector toggled both ways and retained its state through Refresh. Applying returned to Overview with one worker. Mute, level and delay controls changed visually and were restored. One Diagnostics snapshot showed 0 dropped and 480 underrun frames. No claim of glitch-free operation. A temporary profile was created, saved, loaded and removed. Tray, minimized launch and notification switches were toggled and restored. Startup registration was untouched.
- The last layout-only changes were built and the app relaunched. The live checks were performed before those label changes.

## Reproduce

From the repository root, use the pinned SDK. This host used PowerShell with the following path.

~~~powershell
$dotnet = Join-Path $env:LOCALAPPDATA 'DualSync\dotnet\dotnet.exe'
& $dotnet build DualSync.sln --no-restore
foreach ($name in 'Audio','Core','Devices','Infrastructure','Platform.Windows') {
    & $dotnet test "tests/DualSync.$name.Tests" --no-build --no-restore
    if ($LASTEXITCODE) { throw "Failed project $name" }
}
~~~

Six live cases skip without opt-in. Follow [manual verification](manual-verification.md) and run the coordinator and app checks separately.

## Open checks

Test loss of only the additional output and a changed ID on hardware. Full desktop exit during a physical reconnect, acoustic stale-sample detection, sustained playback, timing, startup at sign-in and installer acceptance remain open.
