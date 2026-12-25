# DualSync roadmap and acceptance record

## Current status

**Phase 1 remains OPEN.** All 67 distinct tests passed across regular and opt-in runs. OnePlus Nord Buds 3r was primary and Realtek speakers were the extra output. Live capture recovery passed for this pair. Physical loss of the extra output alone and changed-ID reconnection remain unverified.

The current Debug solution build completed with zero warnings and zero errors. A Release x64 framework-dependent publish and Inno Setup compiler run also succeeded. These are build results and do not establish test, app, audio, or hardware behavior.

## Phase 1 — Audio foundation and endpoint management

**Implementation status: IMPLEMENTED**  
**Automated tests passed — see [results](verification.md)**
**Runtime verification — partial**
**Acceptance: OPEN**

Implemented behavior:

- Enumerates Windows render endpoints with opaque endpoint ID, friendly name, PnP instance ID when available, state, multimedia-default flag, and best-effort Bluetooth transport classification.
- Queues Core Audio endpoint lifecycle notifications away from the native callback thread.
- Validates additional-output selections and rejects inactive, missing, duplicate, and current-default endpoints.
- Requests default-render shared-mode loopback as 48 kHz, stereo, 32-bit IEEE float.
- Copies capture packets into a preallocated 500 ms SPSC ring, emits zeroes for WASAPI silent packets, converts non-finite float values to zero, and counts frames from rejected packets without waiting for capacity.
- Exposes capture state, format, completion, fault, cancellation, dropped-frame count, async reads, and disposal.

Live loopback, induced drops, capture restart and simulated lifecycle checks passed.

Remaining Phase 1 acceptance criteria:

1. Verify loss of an additional output while primary capture stays active.
2. Confirm a changed endpoint ID requires explicit reselection on hardware.
3. Check stale playback acoustically. Queue isolation and retry exhaustion passed with fakes.
4. Verify a full desktop exit during a physical reconnect. Live engine stop and disposal during replacement passed.
5. Fix any critical defects found by those runtime tests.

See [verification notes](verification.md) and the [manual test guide](manual-verification.md).

## Phase 2 — Multi-output audio engine

**Implementation status: IMPLEMENTED WITH KNOWN GAPS**  
**Automated tests passed — see [results](verification.md)**
**Runtime verification — partial**
**Hardware verification — short OnePlus to Realtek probe only**

Implemented behavior:

- One loopback capture session feeds independent output workers and bounded output queues.
- Each worker has independent playback state, volume, mute, a user-configured delay offset, clipping protection, buffer occupancy, dropped-frame and underrun counters, and disposal.
- An output startup/playback failure is isolated from other workers. Selected active endpoints are reconciled on selection/device notifications and retried periodically.
- Each additional output uses a shared-mode NAudio 3 `WasapiPlayer`.
- The engine serializes capture replacement and recycles workers on recovery. Automated tests cover restart and cancellation.

Known gaps:

- The delay control establishes a fixed queue offset. It is not measured end-to-end latency, automatic synchronization, or drift correction.
- Playback-clock measurement, latency estimates, drift estimation/correction, calibration, and master-volume controls are not implemented.
- Other device pairs, timing, format adaptation and sustained Bluetooth stability need testing.
- The product should not promise synchronized playback across devices with independent clocks, codec delay, buffering, or driver behavior.

## Phase 3 — Windows application

**Implementation status: IMPLEMENTED WITH KNOWN GAPS**  
**Runtime verification — partial**

Implemented UI and behavior:

- Dark graphite WPF shell with dashboard, device selection, synchronization, profiles, diagnostics, and settings pages.
- Device selection, route start/stop/restart, per-output volume/mute/fixed-delay controls, buffer counters, input activity, and user-facing error state are bound to real services.
- Profiles save/load/rename/delete selected endpoints and their volume, mute, and fixed delay through SQLite.
- Startup registration uses the current user's standard Windows Run key; tray behavior supports restore, route toggle, minimize-to-tray, start-minimized, and exit.
- Notifications use the tray balloon; diagnostics show recent structured logs and can export a report.
- An application and tray icon is included.

Known gaps:

- The Debug app opened and displayed the current primary. Full interactive UI acceptance remains open.
- Capture endpoint, buffer size, sample rate, and channel configuration are fixed; advanced capture controls are not available.
- Theme selection is not available; the shipped UI has one dark theme.
- Relative latency and drift values are explicitly unavailable until a timing estimator is implemented.
- A temporary profile was created, saved, loaded and removed. Desktop toggles were restored. Sign-in startup and tray interactions still require verification.

## Phase 4 — Reliability and optimization

**Implementation status: IN PROGRESS**  
**Automated tests passed — see [results](verification.md)**
**Performance verified: NOT STARTED**  
**Hardware verification — short OnePlus to Realtek probe only**

Coverage now includes bounded-buffer wraparound, exact capacity, overflow accounting, single-producer/single-consumer contention, no-allocation write-path checks, format validation, independent output gain/mute/delay, routing fan-out, failure isolation, capture-fault restart, endpoint selection/lifecycle dispatch, SQLite persistence, and structured logger output. See [verification notes](verification.md) for which cases actually ran.

Still required:

- Repeat the suite on release target systems.
- Capture and playback fault injection, endpoint removal/reconnection during playback, cancellation races, and application shutdown while routing.
- Measured CPU, memory, thread count, latency, and stability at 10, 30, and 60 minutes.
- Hardware tests with two physically independent outputs, plus Bluetooth disconnect/reconnect and device switching. Stereo and hands-free modes of one headset do not count as two devices.
- No optimization claims until repeatable measurements exist.

## Phase 5 — Production and release

**Implementation status: IMPLEMENTED WITH KNOWN GAPS**  
**Release acceptance: OPEN**

- `installer/Build-Installer.ps1` publishes a Release `win-x64` app and invokes Inno Setup 7.1.1. The current script successfully produced `artifacts/installer/DualSync-Setup-0.1.0-win-x64.exe`.
- The installer is framework-dependent and checks for the x64 .NET Desktop Runtime 10.0. The Inno Setup output is unsigned.
- Clean installation, upgrades, settings retention and uninstall remain untested.
- Release configuration and installer artifacts do not make the product production-ready while Phase 1, runtime, and hardware gates are open.
- User, installation, troubleshooting, developer, architecture, and hardware notes are present under `docs/`.

Release acceptance still requires clean-machine tests, signing for distribution, installed app playback and persistence checks.

## Hardware baseline and limitations

Both three-tone runs reached the Realtek loopback while OnePlus Nord Buds 3r was the Windows multimedia default. The listener confirmed hearing the tones on both devices in both runs. Timing was not measured. See [hardware compatibility](hardware-compatibility.md).
