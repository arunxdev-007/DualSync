# Troubleshooting

## A device is missing or cannot be selected

Check Windows **Settings → System → Sound** and confirm the endpoint is present and enabled. DualSync only accepts active render endpoints. The current Windows multimedia default remains the primary output and is deliberately excluded from the additional-output selection to prevent routing the captured mix back into its source.

Stereo and hands-free entries for one Bluetooth headset are modes of one physical device. A phone appearing as a Bluetooth media device does not imply Windows exposes it as a render endpoint.

## An output reports a failure or drops

Open **Diagnostics** and check the endpoint worker state, buffered frames, dropped frames, underruns, and recent logs. If a device is disconnected or its driver rejects a stream, reconnect it and let the coordinator retry, or stop and restart routing. One failed output is intended to leave other output workers running.

Output queue overflow drops the newest incoming packet for that output. Underruns are filled with silence. A fixed delay may increase queue occupancy; it does not correct device clock drift.

## Audio is silent or capture stops

Confirm Windows has an active multimedia default render endpoint and that audio is playing there. Check the input activity indicator and output worker status. Capture startup, actual sample arrival, Windows format adaptation, and physical playback have not yet passed live acceptance on this host, so a successful build does not prove audio works.

Export diagnostics from the app. The local log files are in `%LocalAppData%\DualSync\Logs`. They contain endpoint names and IDs; review them before sharing.

## `0x800711C7` during tests

This code is returned by Windows Application Control when the current policy blocks loading a generated test or project assembly. Do not disable, bypass, weaken, or move outputs to a different location to evade the policy. Run the tests on an approved Windows x64 development host whose existing policy allows the signed/trusted build toolchain and the generated test dependencies. The current host result is in [verification notes](verification.md).

## Startup or tray behavior

The startup checkbox uses the current user's Windows Run entry. If Windows denies the registry operation, DualSync reports the error and keeps the prior checkbox state. The tray icon menu can restore the window, toggle routing, or exit. **Start minimized** without **Minimize to system tray** leaves a minimized taskbar window.
