using DualSync.Core;

namespace DualSync.Audio;

public enum AudioOutputWorkerState
{
    Starting,
    Running,
    Stopped,
    Faulted
}

public readonly record struct AudioOutputMetrics(
    int BufferedFrames,
    long DroppedFrames,
    long UnderrunFrames);

public sealed record AudioOutputStatus(
    string EndpointId,
    string EndpointName,
    AudioOutputWorkerState State,
    AudioOutputSettings Settings,
    Exception? Failure,
    AudioOutputMetrics Metrics);

public interface IAudioOutputWorker : IAsyncDisposable
{
    string EndpointId { get; }

    string EndpointName { get; }

    AudioOutputWorkerState State { get; }

    AudioOutputSettings Settings { get; }

    Exception? Failure { get; }

    AudioOutputMetrics Metrics { get; }

    bool TryWriteSamples(ReadOnlySpan<float> samples);

    void UpdateSettings(AudioOutputSettings settings);
}

public interface IAudioOutputWorkerFactory
{
    Task<IAudioOutputWorker> StartForCaptureAsync(string captureId, string endpointId,
        AudioFormat inputFormat, AudioOutputSettings settings, CancellationToken cancellationToken) =>
        StartAsync(endpointId, inputFormat, settings, cancellationToken);

    Task<IAudioOutputWorker> StartAsync(
        string endpointId,
        AudioFormat inputFormat,
        AudioOutputSettings settings,
        CancellationToken cancellationToken = default);
}
