# Desktop platform notes

## Architecture

The Windows solution retains WPF, NAudio, the bounded capture ring, routing engine, output workers and SQLite profiles. The Unix solution contains the shared libraries and tests plus a smaller Avalonia launcher. Both shells use the same endpoint descriptor and selection rules. Windows optimizations pause UI polling in the tray or when minimized and refresh logs only in Diagnostics.

On macOS and Linux the launcher validates fresh device IDs, passes arguments directly to a bundled native helper and waits for its readiness response. Audio stays inside the platform audio path. No audio data passes through the desktop interface. A closed control pipe requests cleanup. Device changes can end a preview route. Refresh and confirm the selection before restarting. There is no automatic matching by friendly name.

## Linux

Use a graphical session with X11 or XWayland and a local PulseAudio server or PipeWire with its PulseAudio compatibility service. On Ubuntu 24.04 install build dependencies with `sudo apt install build-essential pkg-config libpulse-dev libjson-c-dev`. The runtime requires libpulse and json-c. Keep the executable and helper together.

The helper reads the monitor of the default output and requests 48 kHz stereo float streams. It targets each selected sink by name, disables automatic stream moves and skips a block for an output if its buffer is full. No permanent audio module is installed. This can cause gaps on slow devices. The preview does not expose Windows-style per-output metrics, delay or drift correction.

## macOS

Use macOS 14 or later on Apple silicon with Xcode Command Line Tools for source builds. The helper creates a public, stacked Core Audio aggregate for the session. The original device provides the main clock. Other members request drift compensation. Apps pinned to another device can bypass this route. Adjust individual volumes before starting because system volume controls may be unavailable during multi-output playback.

Stop routing before disconnecting a device. If the operating system or helper crashes, select the preferred device in System Settings → Sound. In Audio MIDI Setup check for a leftover **DualSync Multi-Output** device. Remove only that inactive temporary device if needed. The preview archives are unsigned and unnotarized. Follow your organization's execution policy.

## Verification checklist

1. Confirm that the original output is identified correctly. With only one device connected, Start must remain disabled.
2. Select a second device, start playback at low volume and check each physical output. Repeat with two additional devices.
3. Stop and confirm normal playback. Repeat while minimized, then close and verify cleanup. On Mac also change the default manually while routing and confirm DualSync respects the new choice.
4. Disconnect one output. Confirm routing stops safely and no other device receives audio unexpectedly. Reconnect, refresh and check IDs before selecting again.
5. Check CPU, dropouts and relative delay over a long session with different device sample rates. Record OS, audio server, devices and actual results separately from CI.

Windows acceptance remains tracked in [the manual guide](manual-verification.md). Neither virtual sinks nor a successful build prove acoustic synchronization.
