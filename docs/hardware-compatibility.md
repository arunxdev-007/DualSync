# Hardware compatibility and test procedure

## Known inventory

The recorded host inventory showed Realtek speakers and one physical OnePlus Nord Buds 3r headset with stereo and hands-free endpoint modes. These two modes belong to one physical headset. A vivo phone appeared in Windows Bluetooth/media device settings but was not present as a render endpoint in that inventory. This inventory is historical context, not a current runtime compatibility result.

Both three-tone runs reached the Realtek loopback while OnePlus Nord Buds 3r was the Windows multimedia default. The listener confirmed hearing the tones on both devices in both runs. Timing was not measured. Two Bluetooth outputs together, Windows 10 and additional Windows 11 configurations remain unverified.

## Known platform limits

Windows, Bluetooth adapters, radio coexistence, drivers, codecs, endpoint sample-rate support, and device buffering affect whether multiple independent streams can play and how closely they align. DualSync currently creates independent shared-mode output streams and exposes buffer counts plus a fixed delay offset; it does not estimate or correct clock drift. A software selection of two endpoint IDs does not prove two physical devices or synchronized playback.

## Repeatable hardware test procedure

On an approved Windows x64 test system:

1. Record Windows edition/build, adapter and driver versions, output device models, endpoint IDs/names, and which endpoints represent distinct physical devices.
2. Confirm an active multimedia default endpoint. Keep it as the primary endpoint.
3. Select two additional endpoints that correspond to two physically independent devices. Do not count stereo/hands-free profiles twice.
4. Run the opt-in live capture test while playing a non-silent source through the default endpoint.
5. Start DualSync routing to both additional endpoints. Verify audible playback on all three paths, then compare timing using a repeatable test signal or acoustic recording.
6. Change one output's volume, mute, and delay; verify the other output is unaffected.
7. Disconnect and reconnect each additional device during playback; record worker recovery time, errors, drops, underruns, and audible behavior.
8. Change the Windows default endpoint and verify the old additional endpoint is removed from routing when it becomes primary.
9. Repeat at least 10, 30, and 60 minutes and record CPU, memory, thread count, glitches, buffer counters, and failures.

Do not claim compatibility or sync quality unless the actual device models, driver versions, playback observations, and test duration are recorded. Report hardware limitations and failed combinations as clearly as successful ones.
