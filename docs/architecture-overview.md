# DualSync architecture overview

```mermaid
flowchart LR
    A[Windows default render endpoint] --> B[WASAPI shared-mode loopback]
    B --> C[48 kHz stereo float normalization]
    C --> D[500 ms bounded SPSC capture ring]
    D --> E[Audio routing engine]
    E --> F1[Output worker A]
    E --> F2[Output worker B]
    F1 --> G1[Independent output queue, gain, mute, delay]
    F2 --> G2[Independent output queue, gain, mute, delay]
    G1 --> H1[WASAPI shared-mode output A]
    G2 --> H2[WASAPI shared-mode output B]
    I[Endpoint service and selection] --> J[Routing coordinator]
    J --> E
    K[WPF MVVM app] --> I
    K --> J
    K --> L[SQLite profiles and settings]
    E --> M[Bounded background JSONL logger]
```

## Project boundaries

- `DualSync.Core` contains platform-neutral endpoint, output-setting, profile, and application-setting models.
- `DualSync.Audio` owns normalized format contracts, the capture pump, routing state, bounded buffers, output worker interfaces, and per-output controls.
- `DualSync.Devices` owns endpoint snapshots, lifecycle contracts, and validation of additional-output selections.
- `DualSync.Platform.Windows` adapts NAudio 3 and Windows Core Audio to the platform-neutral contracts.
- `DualSync.Infrastructure` owns SQLite storage and the bounded structured JSON-lines logger.
- `DualSync.App` is the WPF composition root, coordinator, MVVM UI, tray behavior, and diagnostics export.

## Audio data path and callback rules

The capture service asks NAudio's shared-mode `WasapiRecorder` for 48 kHz, two-channel, 32-bit IEEE float data from the current multimedia default render endpoint. The callback validates complete frames and copies float samples into preallocated ring storage. Silent packets are represented as zeroes. Invalid float values are replaced with zero. If the ring does not have enough free capacity for the packet, the whole packet is dropped and its frame count is recorded.

The routing pump reads normalized blocks and fans them to independent output workers. Each worker owns its playback stream and `AudioOutputBuffer`. The buffer has capacity for the configured maximum five-second delay plus 500 ms of queued audio. Its device read fills the requested output block, applies per-output mute/gain and clamps samples to the finite unit interval. The write path does not wait for free capacity and does not allocate.

SQLite and UI dispatch do not occur in audio data callbacks. Logs go through a fixed-capacity channel to a background file writer. Endpoint notifications use a dispatcher so Core Audio callbacks do not invoke app subscribers directly.

## Synchronization limits

Each output has its own WASAPI stream and device clock. The current delay control is a queue offset; it does not estimate the device's actual playback latency. The app does not measure output clocks, drift, acoustic arrival time, or codec buffering and does not gradually correct clock skew. The displayed buffer, drop, and underrun counts are operational measurements, not synchronization measurements. A manual acoustic calibration workflow remains future work.

Windows shared-mode output delivered the probe to Realtek. Format adaptation across devices remains unmeasured.

## Persistence and logging

Profiles are stored in `%LocalAppData%\DualSync\dualsync.db`. A profile stores endpoint IDs and each endpoint's volume, mute, and delay values. App preferences use a single JSON settings row. Startup registration is held in the current user's Windows Run key because that action is an OS startup setting; the checkbox and registry state are reconciled when the app loads.

Structured logs are written in JSON-lines format under `%LocalAppData%\DualSync\Logs`. The queue is bounded to 2048 records. When full, new log records are dropped and counted rather than blocking a caller. The diagnostics screen shows recent entries and can export current routing/output metrics and recent logs to a user-selected text file.

## Lifecycle

The app composition root owns endpoint monitoring, capture, the routing engine, routing coordinator, settings storage, and the logger factory. The window shutdown path flushes settings writes, stops the coordinator, disposes output/capture workers and endpoint monitoring, then drains and disposes the logger. A faulted capture can be stopped and restarted through the UI. Output workers are reconciled after endpoint changes and retried on a periodic interval.

The coordinator follows the multimedia default. Recovery serializes replacement, rejects obsolete generations, stops the pump and recycles workers to discard queued samples. Automatic retries are bounded. A changed output ID requires explicit selection. See [verification notes](verification.md).
