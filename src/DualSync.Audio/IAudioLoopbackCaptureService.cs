namespace DualSync.Audio;

public enum AudioCaptureState
{
    Starting,
    Capturing,
    Stopped,
    Faulted
}

public interface IAudioLoopbackCaptureService
{
    Task<IAudioLoopbackCaptureSession> StartEndpointAsync(string endpointId, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Explicit loopback capture is unavailable.");

    Task<IAudioLoopbackCaptureSession> StartDefaultEndpointAsync(
        CancellationToken cancellationToken = default);
}

/// <summary>
/// A running system-mix capture session normalized to interleaved IEEE float samples.
/// Reads return sample counts, not frame counts, and return zero after capture has stopped.
/// </summary>
public interface IAudioLoopbackCaptureSession : IAsyncDisposable
{
    string EndpointId { get; }

    string EndpointName { get; }

    AudioFormat Format { get; }

    AudioCaptureState State { get; }

    long DroppedFrames { get; }

    Exception? CompletionError { get; }

    Task Completion { get; }

    ValueTask<int> ReadAsync(
        Memory<float> destination,
        CancellationToken cancellationToken = default);
}
