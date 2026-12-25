using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using DualSync.Audio;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DualSync.Platform.Windows;

[SupportedOSPlatform("windows")]
public sealed class WindowsLoopbackCaptureService : IAudioLoopbackCaptureService
{
    private const int CaptureBufferMilliseconds = 80;
    private const int ManagedBufferMilliseconds = 500;

    public async Task<IAudioLoopbackCaptureSession> StartDefaultEndpointAsync(
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() => StartOnWorkerThread(cancellationToken), cancellationToken)
            .ConfigureAwait(false);
    }

    private static WindowsLoopbackCaptureSession StartOnWorkerThread(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var enumerator = new MMDeviceEnumerator();
        if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
        {
            throw new InvalidOperationException("Windows has no default render endpoint for multimedia audio.");
        }

        var endpoint = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        WasapiRecorder? recorder = null;
        WindowsLoopbackCaptureSession? session = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (endpoint.State != DeviceState.Active)
            {
                throw new InvalidOperationException(
                    $"The default render endpoint '{endpoint.FriendlyName}' is not active.");
            }

            var targetFormat = AudioFormat.NormalizedLoopback;
            var waveFormat = WindowsLoopbackCaptureFormats.CreateNormalizedWaveFormat();

            recorder = new WasapiRecorderBuilder()
                .WithDevice(endpoint)
                .WithSharedMode()
                .WithLoopbackCapture()
                .WithFormat(waveFormat)
                .WithBufferLength(CaptureBufferMilliseconds)
                .WithMmcssThreadPriority("Audio")
                .Build();

            cancellationToken.ThrowIfCancellationRequested();

            session = new WindowsLoopbackCaptureSession(
                endpoint,
                recorder,
                targetFormat,
                capacityBytes: checked(targetFormat.BytesPerSecond * ManagedBufferMilliseconds / 1_000));
            endpoint = null!;
            recorder = null;

            cancellationToken.ThrowIfCancellationRequested();
            session.Start();
            return session;
        }
        catch
        {
            if (session is not null)
            {
                session.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            else
            {
                try { recorder?.Dispose(); }
                finally { endpoint?.Dispose(); }
            }

            throw;
        }
    }
}

internal static class WindowsLoopbackCaptureFormats
{
    internal static WaveFormat CreateNormalizedWaveFormat()
    {
        var format = AudioFormat.NormalizedLoopback;
        return WaveFormat.CreateIeeeFloatWaveFormat(format.SampleRate, format.ChannelCount);
    }
}

[SupportedOSPlatform("windows")]
internal sealed class WindowsLoopbackCaptureSession : IAudioLoopbackCaptureSession
{
    private readonly MMDevice _endpoint;
    private readonly WasapiRecorder _recorder;
    private readonly BoundedAudioBuffer _buffer;
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Exception? _completionError;
    private int _state = (int)AudioCaptureState.Starting;
    private int _finishStarted;
    private readonly object _disposeGate = new();
    private Task? _disposeTask;

    public WindowsLoopbackCaptureSession(
        MMDevice endpoint,
        WasapiRecorder recorder,
        AudioFormat format,
        int capacityBytes)
    {
        _endpoint = endpoint;
        EndpointId = endpoint.ID;
        EndpointName = endpoint.FriendlyName;
        _recorder = recorder;
        Format = format;
        _buffer = new BoundedAudioBuffer(capacityBytes, format.BytesPerFrame);
        _recorder.DataAvailable += OnDataAvailable;
        _recorder.RecordingStopped += OnRecordingStopped;
    }

    public string EndpointId { get; }

    public string EndpointName { get; }

    public AudioFormat Format { get; }

    public AudioCaptureState State => (AudioCaptureState)Volatile.Read(ref _state);

    public long DroppedFrames => _buffer.DroppedFrames;

    public Exception? CompletionError => Volatile.Read(ref _completionError);

    public Task Completion => _completion.Task;

    public void Start()
    {
        Volatile.Write(ref _state, (int)AudioCaptureState.Capturing);
        try
        {
            _recorder.StartRecording();
        }
        catch (Exception exception)
        {
            Finish(exception);
            throw;
        }
    }

    public async ValueTask<int> ReadAsync(
        Memory<float> destination,
        CancellationToken cancellationToken = default)
    {
        if (destination.Length == 0)
        {
            return 0;
        }

        if (destination.Length % Format.ChannelCount != 0)
        {
            throw new ArgumentException(
                "Sample destination must hold a whole number of interleaved audio frames.",
                nameof(destination));
        }

        while (await _buffer.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var bytesRead = _buffer.TryRead(MemoryMarshal.AsBytes(destination.Span));
            if (bytesRead > 0)
            {
                return bytesRead / sizeof(float);
            }
        }

        return 0;
    }

    public ValueTask DisposeAsync()
    {
        lock (_disposeGate)
        {
            _disposeTask ??= DisposeCoreAsync();
            return new ValueTask(_disposeTask);
        }
    }

    private async Task DisposeCoreAsync()
    {
        List<Exception> errors = [];
        _recorder.DataAvailable -= OnDataAvailable;
        _recorder.RecordingStopped -= OnRecordingStopped;
        try
        {
            _recorder.StopRecording();
        }
        catch (Exception exception)
        {
            errors.Add(exception);
            Interlocked.CompareExchange(ref _completionError, exception, null);
        }

        try
        {
            await _recorder.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            errors.Add(exception);
            Interlocked.CompareExchange(ref _completionError, exception, null);
        }
        finally
        {
            try
            {
                _endpoint.Dispose();
            }
            catch (Exception exception)
            {
                errors.Add(exception);
                Interlocked.CompareExchange(ref _completionError, exception, null);
            }

            _buffer.Dispose();
            Finish(CompletionError);
        }
        if (errors.Count != 0)
        {
            throw new AggregateException("Loopback cleanup failed.", errors);
        }
    }

    private void OnDataAvailable(
        ReadOnlySpan<byte> data,
        AudioClientBufferFlags flags,
        long devicePosition,
        long qpcPosition)
    {
        _ = devicePosition;
        _ = qpcPosition;

        if (data.Length == 0)
        {
            return;
        }

        try
        {
            var bytesPerFrame = Format.BytesPerFrame;
            if (data.Length % bytesPerFrame != 0)
            {
                throw new InvalidDataException(
                    "WASAPI delivered a packet that does not contain complete normalized audio frames.");
            }

            if ((flags & AudioClientBufferFlags.Silent) != 0)
            {
                _buffer.TryWriteSilenceFrames(data.Length / bytesPerFrame);
            }
            else
            {
                _buffer.TryWriteFloatSamples(MemoryMarshal.Cast<byte, float>(data));
            }
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException)
        {
            Finish(new InvalidDataException(
                "WASAPI delivered a packet that does not contain complete normalized audio frames.",
                exception));
        }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs args) => Finish(args.Exception);

    private void Finish(Exception? exception)
    {
        if (exception is not null)
        {
            Interlocked.CompareExchange(ref _completionError, exception, null);
        }

        if (Interlocked.Exchange(ref _finishStarted, 1) == 0)
        {
            SetTerminalState();
            _buffer.Complete();
            _completion.TrySetResult();
        }
        else if (exception is not null)
        {
            Volatile.Write(ref _state, (int)AudioCaptureState.Faulted);
        }
    }

    private void SetTerminalState()
    {
        var terminalState = CompletionError is null ? AudioCaptureState.Stopped : AudioCaptureState.Faulted;
        while (true)
        {
            var currentState = (AudioCaptureState)Volatile.Read(ref _state);
            if (currentState is AudioCaptureState.Stopped or AudioCaptureState.Faulted)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref _state, (int)terminalState, (int)currentState) == (int)currentState)
            {
                return;
            }
        }
    }
}
