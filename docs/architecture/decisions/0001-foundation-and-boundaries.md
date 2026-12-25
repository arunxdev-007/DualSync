# ADR 0001: Foundation and project boundaries

- Status: Accepted
- Date: 2026-12-20

## Context

DualSync needs a native Windows UI, system-audio capture, multiple independent playback paths, persistent profiles, and a testable core. Audio callbacks must remain isolated from UI and persistence. Windows APIs and NAudio must not leak into the domain model.

## Decisions

- Target .NET 10 and pin SDK 10.0.405 with servicing-patch roll-forward. Windows desktop projects use net10.0-windows; Core, Audio, Devices, and Infrastructure use net10.0.
- Keep App, Core, Audio, Devices, Infrastructure, and Platform.Windows separate.
- Keep Core free of WPF and NAudio. The Windows platform project owns Core Audio and NAudio adapters. Audio owns platform-neutral formats, routing contracts, and buffering.
- Keep SQLite access in Infrastructure through Microsoft.Data.Sqlite.
- Use xUnit.net v3 with Microsoft Testing Platform.
- Use NAudio 3 WasapiRecorder for loopback capture and WasapiPlayer for each additional output.
- Enumerate all render endpoint states and report opaque IDs, names, state, default status, and best-effort Bluetooth classification. Bluetooth classification remains Unknown when Windows metadata does not expose a recognizable marker.
- Request capture as 48 kHz stereo IEEE float through shared mode. The capture ring is preallocated, frame-aligned, bounded to 500 ms, and single-producer/single-consumer. Silent packets become zeroes, non-finite float samples become zero, and overflow rejects the incoming packet and counts its frames instead of waiting.
- Preserve native playback on the multimedia default render endpoint. Capture only from that default and route to selected additional endpoints. Selection excludes the current default endpoint to prevent a direct loopback feedback path.
- Keep a configured per-device delay as a manual correction offset. It is not a latency measurement, and synchronization across arbitrary Bluetooth hardware cannot be promised.
- A virtual endpoint or driver is a separate architecture investigation. No driver is part of the current implementation.

## Dependency plan

| Package | Version | Project | Compatibility basis |
| --- | --- | --- | --- |
| NAudio | 3.4.0 | Platform.Windows | NAudio 3 includes the modern WASAPI recorder/player and endpoint-notification APIs. |
| Microsoft.Data.Sqlite | 10.0.16 | Infrastructure | .NET 10 target. |
| Microsoft.Extensions.Logging | 10.0.16 | App and shared logging contracts | .NET 10 target. |
| xunit.v3 | 4.0.4 | Test projects | Microsoft Testing Platform integration with the .NET 10 SDK. |

Versions are centrally pinned in Directory.Packages.props.

## Compatibility and hardware limits

The recorded host registry reported Windows 10 in ProductName while DisplayVersion 26H2 and OS build 26300 identified Windows 11 version 26H2. This is Windows 11 host context, not Windows 10 testing. Microsoft's current .NET support table limits Windows 10 to LTSC and Enterprise editions; verify the exact supported edition and lifecycle before deployment.

The prior host inventory showed Realtek speakers and one physical OnePlus Nord Buds 3r device with stereo and hands-free endpoint modes. Those modes are one physical headset. A vivo phone appeared in Bluetooth/media devices but not as a current render endpoint in that inventory. No two independent Bluetooth outputs have been verified.

## Verification record

The Debug build succeeded. See [verification results](../../verification.md) for the latest automated and hardware results.

Phase 1 remains OPEN for the residual hardware checks in the roadmap. Keep Application Control unchanged.

## Implementation update

The composition root constructs a multi-output routing engine and endpoint coordinator, SQLite profile/settings storage, structured background logging, startup registration, and a tray-enabled WPF shell. Per-output workers use separate shared-mode WASAPI streams and bounded queues. Profiles store selected endpoint IDs and per-output volume, mute, and fixed delay settings.

The delay control sets a queue offset. Playback-clock measurement, drift correction, acoustic calibration, endurance and installer acceptance remain open.

## Consequences

- Core Audio and NAudio remain in the Windows platform adapter; Core remains platform-neutral.
- The normal Windows default endpoint remains the primary path and is rejected as an additional output.
- Audio data callbacks remain separate from SQLite and UI work; structured logging uses a bounded background queue.
- Tests with simulated services cover selection and recovery. Live disconnection still requires separate verification.
- A Release installer exists, but it is unsigned and has not passed clean-machine install or audio acceptance.
