# Manual Windows runtime verification

## Scope and security requirements

Use an approved Windows x64 host whose existing Application Control policy permits the DualSync app, test modules, and referenced assemblies. Keep that policy unchanged. If Windows blocks any module with `0x800711C7`, record the blocked path and stop that test run; do not copy binaries to another location, change signing or policy settings, or use another execution route.

This guide distinguishes a successful build from executed tests and live behavior. A build does not prove capture, playback, or endpoint handling. Audible output on two devices does not prove synchronized timing.

Record the test date, Windows edition/build, x64 status, .NET SDK/runtime versions, DualSync build configuration, endpoint names and IDs, driver versions, results, and any Application Control events. Treat stereo and hands-free profiles of one headset as one physical device.

## 1. Check the approved host and build

From the repository root in PowerShell:

```powershell
dotnet --info
dotnet --list-runtimes
Get-CimInstance Win32_OperatingSystem | Select-Object Caption, Version, BuildNumber, OSArchitecture
dotnet build DualSync.sln
```

Record the build exit code and warning/error totals. Confirm that `Microsoft.WindowsDesktop.App` 10.x is installed before launching the WPF application.

Run the complete test suite and record project-level results separately:

```powershell
dotnet test DualSync.sln --no-build
```

Record passed, assertion-failed, skipped, policy-blocked, and undiscovered cases. If the runner reports an assembly load failure due to Application Control, mark those cases blocked. Do not count compilation or test discovery as execution.

## 2. Verify live loopback capture

Use an active multimedia default render endpoint and play non-silent system audio from another application for the whole test. In PowerShell:

```powershell
$env:DUALSYNC_EXPECT_SYSTEM_AUDIO = '1'
try {
    dotnet test tests/DualSync.Platform.Windows.Tests --filter FullyQualifiedName~CapturesSamplesFromSystemMixWhenAudioIsPlaying
    if ($LASTEXITCODE -ne 0) { throw "Live capture test exited with $LASTEXITCODE" }
}
finally {
    Remove-Item Env:DUALSYNC_EXPECT_SYSTEM_AUDIO -ErrorAction SilentlyContinue
}
```

The test waits 750 ms before reading, longer than the 500 ms managed capture ring. It must observe a positive dropped-frame count, finite non-empty samples with measurable signal, and the expected 48 kHz stereo IEEE float format. It then disposes the session. Record the exact test result; a policy-blocked run does not verify capture.

Run the Windows test project again without the opt-in filter to exercise its start, stop, disposal, and restart cases. Record those cases as unverified if the test assembly or dependency is blocked.

## 3. Verify the application route

Keep the current multimedia default endpoint as the normal system output. Connect one additional active render endpoint that is not the current default. Start DualSync from the built output:

```powershell
Start-Process -FilePath (Resolve-Path '.\src\DualSync.App\bin\Debug\net10.0-windows\DualSync.App.exe')
```

Play a continuous, identifiable audio source through the normal default endpoint. Select the additional endpoint in DualSync and start routing. Confirm by listening that audio is audible on both the normal default endpoint and the additional endpoint. Record the endpoint IDs, duration, UI route states, input activity, output buffer/drop/underrun metrics, and any errors. Stop routing, start it again, and confirm that the second run starts without stale workers or an app restart.

This verifies audible duplication for that endpoint pair only. Do not describe the outputs as synchronized without a separate timing measurement against a known signal and a stated tolerance.

## 4. Verify endpoint lifecycle and recovery

With an additional output selected and routing active:

1. Remove or disable that endpoint. Confirm that the route reports the output failure or disappearance and that other outputs continue.
2. Reconnect or re-enable it. Confirm endpoint enumeration and whether the coordinator retries the selected endpoint within its five-second reconciliation interval. Record the actual behavior and any need to reselect it.
3. Attempt to select the current multimedia default, an inactive endpoint, a missing endpoint, and a duplicate ID. Each must be rejected.
4. Change the multimedia default and confirm the default-change event is observed and the new default cannot be added as an additional output.
5. Stop routing, change the default, and start routing again. Confirm capture starts from the newly current multimedia default.

The coordinator checks the multimedia default on notifications and every five seconds. Expect a brief pause as the engine disposes old workers and reopens valid selections. Check that the capture source never becomes its own output. Repeated failures should end in a visible fault after the retry budget. A changed output ID requires explicit selection. Stop during a retry and verify capture stays stopped.

### Opt-in digital delivery check

Pause unrelated audio. This test briefly duplicates the entire Windows mix to the specified second device. Choose separate active render IDs from the listing below. Remove the SWD\\MMDEVAPI\\ prefix from each InstanceId. Use the current multimedia default as primary. Run from a fresh PowerShell window with the SDK on PATH.

~~~powershell
Get-PnpDevice -Class AudioEndpoint -PresentOnly | Format-List FriendlyName,InstanceId
$env:DUALSYNC_TEST_PRIMARY = Read-Host 'Primary render ID'
$env:DUALSYNC_TEST_SECONDARY = Read-Host 'Additional render ID'
try {
    dotnet test tests/DualSync.Platform.Windows.Tests --no-build --filter 'FullyQualifiedName~RoutesTestToneToSpecifiedIndependentRenderEndpoint'
    if ($LASTEXITCODE) { throw "Route test failed" }
} finally {
    Remove-Item Env:DUALSYNC_TEST_PRIMARY, Env:DUALSYNC_TEST_SECONDARY -ErrorAction SilentlyContinue
}
~~~

Confirm one passing case. The test looks for three frequencies at the additional endpoint. Record listening observations separately.

### Check the coordinator with a physical disconnect

Stop app routing first. Set both test IDs as above. The coordinator test uses the same coordinator source as the desktop app, compiled in the Windows test project without WPF. It duplicates the Windows mix for up to four minutes. Watch the newest `DualSync-hotplug-*.log` in the Windows temporary folder from a second terminal. Disconnect the primary only after the initial probe passes. Wait for fallback with zero outputs before reconnecting. Do not unpair. Successful completion requires the original primary ID, one restored worker, a second passing probe, and a stopped engine six seconds after stop.

~~~powershell
$env:DUALSYNC_HOTPLUG = '1'
try {
    dotnet test tests/DualSync.Platform.Windows.Tests --no-build --filter 'FullyQualifiedName~RecoversAfterPhysicalDefaultDisconnectAndReconnect'
    if ($LASTEXITCODE) { throw "Hotplug test failed" }
} finally {
    Remove-Item Env:DUALSYNC_HOTPLUG -ErrorAction SilentlyContinue
}
~~~

With both IDs set, use the filter `FullyQualifiedName~StopsLiveWindowsCaptureDuringReplacement` to run both live engine cancellation cases. Clear the IDs when finished.

### Verify the desktop app before and after a disconnect

Start routing in the app with the same two devices. From the same PowerShell window, set both render IDs again as above. Run the following check before disconnection and after the original default and additional output return. It creates a player and observer only. Leave the app running throughout both checks and close any other audio duplication software.

~~~powershell
$env:DUALSYNC_OBSERVE_APP = '1'
try {
    dotnet test tests/DualSync.Platform.Windows.Tests --no-build --filter 'FullyQualifiedName~DetectsProbeOnAlreadyRunningAppRoute'
    if ($LASTEXITCODE) { throw "App route probe failed" }
} finally {
    Remove-Item Env:DUALSYNC_OBSERVE_APP, Env:DUALSYNC_TEST_PRIMARY, Env:DUALSYNC_TEST_SECONDARY -ErrorAction SilentlyContinue
}
~~~

Disconnect the primary between checks. Wait until Overview shows the speakers as primary with zero additional outputs. Reconnect and confirm exactly one additional output returns automatically. Check Diagnostics for recovery transitions. Stop routing and verify it stays stopped beyond the five-second reconciliation interval.

## 5. Record the verification level

Use these labels in the report:

- **Implemented:** code path exists in the source.
- **Compiled:** the current source built successfully.
- **Automated-tested:** the case executed and passed; a blocked or undiscovered case does not qualify.
- **Runtime-verified:** actual app/service behavior was observed on the approved host.
- **Hardware-verified:** actual named physical endpoint models and drivers were exercised. Report the tested devices and duration.

Phase 1 remains OPEN until the Phase 1 unit and integration tests execute successfully on an approved host, live loopback returns finite non-empty normalized samples while audio is playing, dropped-frame reporting and capture stop/dispose/restart pass, endpoint lifecycle cases pass, and no critical defect remains. Audio duplication and synchronization require their own actual playback and timing evidence.
