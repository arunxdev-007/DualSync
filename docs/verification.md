# DualSync verification record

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
