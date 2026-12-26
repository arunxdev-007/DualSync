using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using DualSync.Audio;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DualSync.Platform.Windows;

[SupportedOSPlatform("windows")]
public sealed class WindowsLoopbackCaptureService : IAudioLoopbackCaptureService
{
    private const int CaptureBufferMilliseconds = 30;
    private const int ManagedBufferMilliseconds = 500;

    public async Task<IAudioLoopbackCaptureSession> StartDefaultEndpointAsync(
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() => StartOnWorkerThread(null, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<IAudioLoopbackCaptureSession> StartEndpointAsync(string endpointId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(endpointId);
        return Task.Run<IAudioLoopbackCaptureSession>(() => StartOnWorkerThread(endpointId, cancellationToken), cancellationToken);
    }

    private static WindowsLoopbackCaptureSession StartOnWorkerThread(string? id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var enumerator = new MMDeviceEnumerator();
        if (id == null && !enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
        {
            throw new InvalidOperationException("Windows has no default render endpoint for multimedia audio.");
        }

        var endpoint = id == null ? enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia) : enumerator.GetDevice(id);
        WasapiRecorder? recorder = null;
        WindowsLoopbackCaptureSession? session = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (endpoint.State != DeviceState.Active)
            {
                throw new InvalidOperationException(
                    $"The render endpoint '{endpoint.FriendlyName}' is not active.");
            }

            var targetFormat = AudioFormat.NormalizedLoopback;
            var waveFormat = WindowsLoopbackCaptureFormats.CreateNormalizedWaveFormat();

            if (id != null)
            {
                using var client = endpoint.CreateAudioClient();
                var mix = client.MixFormat;
                if (WindowsLoopbackCaptureFormats.UseNativeSurround(mix))
                {
                    waveFormat = mix;
                }
            }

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
                waveFormat.Channels,
                capacityBytes: checked(targetFormat.BytesPerSecond * ManagedBufferMilliseconds / 1_000));
            endpoint = null!;
            recorder = null;

            cancellationToken.ThrowIfCancellationRequested();
            session.Start(keepClockRunning: id != null);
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
    // Only use known FL/FR/FC/LFE/(back or side) channel orders. Retain
    // Windows conversion for other sample rates, masks and encodings.
    internal static bool UseNativeSurround(WaveFormat format) =>
        format is WaveFormatExtensible ext && ext.SampleRate == 48000 &&
        ext.BitsPerSample == 32 && ext.ValidBitsPerSample == 32 &&
        ext.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71") &&
        (ext.Channels, ext.ChannelMask) is (8, 0x63F) or (6, 0x3F or 0x60F);

    internal static int Downmix(ReadOnlySpan<float> input, Span<float> stereo, int channels)
    {
        if (channels is not (6 or 8) || input.Length % channels != 0 ||
            stereo.Length / 2 < input.Length / channels)
        {
            throw new ArgumentException("Expected complete surround frames and a stereo destination.", nameof(input));
        }
        var written = 0;
        const float surround = 0.70710678f;
        for (var i = 0; i < input.Length; i += channels)
        {
            // Keep front-only stereo at unity. LFE is deliberately excluded.
            var center = input[i + 2];
            var left = input[i] + surround * (center + input[i + 4] + (channels == 8 ? input[i + 6] : 0));
            var right = input[i + 1] + surround * (center + input[i + 5] + (channels == 8 ? input[i + 7] : 0));
            var peak = Math.Max(1f, Math.Max(Math.Abs(left), Math.Abs(right)));
            stereo[written++] = left / peak;
            stereo[written++] = right / peak;
        }
        return written;
    }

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
    private readonly int _captureChannels;
    private readonly float[]? _surround;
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
        int captureChannels,
        int capacityBytes)
    {
        _endpoint = endpoint;
        EndpointId = endpoint.ID;
        EndpointName = endpoint.FriendlyName;
        _recorder = recorder;
        Format = format;
        _captureChannels = captureChannels;
        var inputFrameBytes = sizeof(float) * captureChannels;
        _buffer = new BoundedAudioBuffer(capacityBytes / format.BytesPerFrame * inputFrameBytes, inputFrameBytes);
        if (captureChannels != format.ChannelCount)
        {
            _surround = new float[format.SampleRate / 100 * captureChannels];
        }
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

    private WasapiPlayer? _clock;

    private sealed class SilentClock : IWaveProvider
    {
        public WaveFormat WaveFormat { get; } = WindowsLoopbackCaptureFormats.CreateNormalizedWaveFormat();
        public int Read(Span<byte> destination)
        {
            destination.Clear();
            return destination.Length;
        }
    }

    public void Start(bool keepClockRunning = false)
    {
        Volatile.Write(ref _state, (int)AudioCaptureState.Capturing);
        try
        {
            _recorder.StartRecording();
            // Windows can suspend loopback packets when the last source pauses. Keep
            // the virtual mix ticking so delayed tails drain and both queues stay warm.
            if (keepClockRunning)
            {
                _clock = new WasapiPlayerBuilder().WithDevice(_endpoint).WithSharedMode().WithLatency(60).Build();
                _clock.Init(new SilentClock());
                _clock.Play();
            }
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
            // Downmix on the pump, never on the WASAPI capture thread.
            if (_surround != null)
            {
                var frames = Math.Min(destination.Length / Format.ChannelCount, _surround.Length / _captureChannels);
                var source = _surround.AsSpan(0, frames * _captureChannels);
                var count = _buffer.TryRead(MemoryMarshal.AsBytes(source)) / sizeof(float);
                if (count == 0) continue;
                return WindowsLoopbackCaptureFormats.Downmix(source[..count], destination.Span, _captureChannels);
            }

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
        if (_clock != null)
        {
            try { await _clock.DisposeAsync().ConfigureAwait(false); }
            catch (Exception error) { errors.Add(error); }
        }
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
            var bytesPerFrame = _buffer.BytesPerFrame;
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
