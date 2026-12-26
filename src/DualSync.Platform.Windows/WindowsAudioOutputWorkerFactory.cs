using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using DualSync.Audio;
using DualSync.Core;
using DualSync.Devices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Microsoft.Extensions.Logging;

namespace DualSync.Platform.Windows;

[SupportedOSPlatform("windows")]
public sealed partial class WindowsAudioOutputWorkerFactory : IAudioOutputWorkerFactory
{
    private readonly IAudioEndpointSource _endpointSource;
    private readonly ILogger<WindowsAudioOutputWorkerFactory>? _logger;

    public WindowsAudioOutputWorkerFactory(
        IAudioEndpointSource? endpointSource = null,
        ILogger<WindowsAudioOutputWorkerFactory>? logger = null)
    {
        _endpointSource = endpointSource ?? new WindowsAudioEndpointSource();
        _logger = logger;
    }

    public Task<IAudioOutputWorker> StartAsync(
        string endpointId,
        AudioFormat inputFormat,
        AudioOutputSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(endpointId);
        ArgumentNullException.ThrowIfNull(inputFormat);
        ArgumentNullException.ThrowIfNull(settings);
        return Task.Run<IAudioOutputWorker>(
            () => StartOnWorkerThread(endpointId, inputFormat, settings, null, cancellationToken),
            cancellationToken);
    }

    public Task<IAudioOutputWorker> StartForCaptureAsync(string captureId, string endpointId,
        AudioFormat inputFormat, AudioOutputSettings settings, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(captureId);
        if (string.Equals(captureId, endpointId, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Cannot render to the loopback source.");
        }
        return Task.Run<IAudioOutputWorker>(
            () => StartOnWorkerThread(endpointId, inputFormat, settings, captureId, cancellationToken), cancellationToken);
    }

    private WindowsAudioOutputWorker StartOnWorkerThread(
        string endpointId,
        AudioFormat inputFormat,
        AudioOutputSettings settings,
        string? captureId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var endpointInfo = _endpointSource.EnumerateRenderEndpoints()
            .FirstOrDefault(endpoint => string.Equals(endpoint.Id, endpointId, StringComparison.OrdinalIgnoreCase));
        if (endpointInfo is null || endpointInfo.State != AudioEndpointState.Active)
        {
            throw new InvalidOperationException($"Render endpoint '{endpointId}' is not active.");
        }

        if (endpointInfo.IsDefault && captureId == null)
        {
            throw new InvalidOperationException(
                "The current default render endpoint is reserved for normal playback and loopback capture.");
        }

        using var enumerator = new MMDeviceEnumerator();
        MMDevice? endpoint = null;
        WasapiPlayer? player = null;
        WindowsAudioOutputWorker? worker = null;
        try
        {
            endpoint = enumerator.GetDevice(endpointId);
            if (endpoint.State != DeviceState.Active)
            {
                throw new InvalidOperationException($"Render endpoint '{endpointId}' became unavailable.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            player = new WasapiPlayerBuilder()
                .WithDevice(endpoint)
                .WithSharedMode()
                .WithLatency(50)
                .WithMmcssThreadPriority("Audio")
                .Build();

            worker = new WindowsAudioOutputWorker(endpoint, player, inputFormat, settings, stabilizeDelay: captureId != null);
            endpoint = null;
            player = null;
            cancellationToken.ThrowIfCancellationRequested();
            worker.Start();
            if (captureId != null) worker.WaitForClock(cancellationToken);
            if (_logger is { } logger && logger.IsEnabled(LogLevel.Information))
            {
                LogOutputStarted(
                    logger,
                    worker.EndpointName,
                    worker.EndpointId,
                    inputFormat.SampleRate,
                    inputFormat.ChannelCount);
            }
            return worker;
        }
        catch (Exception exception)
        {
            if (_logger is { } logger)
            {
                LogOutputStartFailed(logger, exception, endpointId);
            }
            if (worker is not null)
            {
                worker.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            else
            {
                try { player?.Dispose(); }
                finally { endpoint?.Dispose(); }
            }

            throw;
        }
    }

    [LoggerMessage(200, LogLevel.Information,
        "Started output worker for {EndpointName} ({EndpointId}) with {SampleRate} Hz, {ChannelCount} channels")]
    private static partial void LogOutputStarted(
        ILogger logger,
        string endpointName,
        string endpointId,
        int sampleRate,
        int channelCount);

    [LoggerMessage(201, LogLevel.Error, "Could not start output worker for {EndpointId}")]
    private static partial void LogOutputStartFailed(ILogger logger, Exception exception, string endpointId);
}

[SupportedOSPlatform("windows")]
internal sealed class WindowsAudioOutputWorker : IAudioOutputWorker
{
    private readonly MMDevice _endpoint;
    private readonly string _endpointId;
    private readonly string _endpointName;
    private readonly WasapiPlayer _player;
    private readonly AudioOutputBuffer _buffer;
    private readonly AudioOutputWaveProvider _provider;
    private readonly object _disposeGate = new();
    private Task? _disposeTask;
    private Exception? _error;
    private int _state = (int)AudioOutputWorkerState.Starting;
    private int _disposed;

    public WindowsAudioOutputWorker(
        MMDevice endpoint,
        WasapiPlayer player,
        AudioFormat format,
        AudioOutputSettings settings,
        bool stabilizeDelay)
    {
        _endpoint = endpoint;
        _endpointId = endpoint.ID;
        _endpointName = endpoint.FriendlyName;
        _player = player;
        _buffer = new AudioOutputBuffer(format, settings, reserveMilliseconds: 30, stabilizeDelay: stabilizeDelay);
        _provider = new AudioOutputWaveProvider(format, _buffer);
        _player.PlaybackStopped += OnPlaybackStopped;
    }

    public string EndpointId => _endpointId;

    public string EndpointName => _endpointName;

    public AudioOutputWorkerState State => (AudioOutputWorkerState)Volatile.Read(ref _state);

    public AudioOutputSettings Settings => _buffer.Settings;

    public Exception? Failure => Volatile.Read(ref _error);

    public AudioOutputMetrics Metrics => new(
        _buffer.BufferedFrames,
        _buffer.DroppedFrames,
        _buffer.UnderrunFrames);

    public bool TryWriteSamples(ReadOnlySpan<float> samples) =>
        State == AudioOutputWorkerState.Running && _buffer.TryWriteSamples(samples);

    public void UpdateSettings(AudioOutputSettings settings) => _buffer.UpdateSettings(settings);

    public void Start()
    {
        _player.Init(_provider);
        Volatile.Write(ref _state, (int)AudioOutputWorkerState.Running);
        _player.Play();
    }

    // Only the background startup thread waits. Never queue live packets while
    // Bluetooth is still negotiating the stream and the driver is not consuming.
    internal void WaitForClock(CancellationToken cancellationToken)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        while (!_provider.ClockRunning)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (State != AudioOutputWorkerState.Running || started.Elapsed > TimeSpan.FromSeconds(4))
            {
                throw new InvalidOperationException("The output clock failed to start.", Failure);
            }
            Thread.Sleep(10);
        }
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
        Interlocked.Exchange(ref _disposed, 1);
        _player.PlaybackStopped -= OnPlaybackStopped;
        try
        {
            await _player.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Interlocked.CompareExchange(ref _error, exception, null);
        }

        try
        {
            _endpoint.Dispose();
        }
        catch (Exception exception)
        {
            Interlocked.CompareExchange(ref _error, exception, null);
        }
        finally
        {
            _buffer.Dispose();
            Volatile.Write(
                ref _state,
                (int)(Failure is null ? AudioOutputWorkerState.Stopped : AudioOutputWorkerState.Faulted));
        }

        if (Failure is not null)
        {
            throw new InvalidOperationException($"Output worker '{EndpointId}' failed during disposal.", Failure);
        }
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs args)
    {
        if (args.Exception is not null)
        {
            Interlocked.CompareExchange(ref _error, args.Exception, null);
            Volatile.Write(ref _state, (int)AudioOutputWorkerState.Faulted);
        }
        else if (Volatile.Read(ref _disposed) == 0)
        {
            Volatile.Write(ref _state, (int)AudioOutputWorkerState.Stopped);
        }
    }
}

internal sealed class AudioOutputWaveProvider(AudioFormat format, AudioOutputBuffer buffer) : IWaveProvider
{
    private readonly WaveFormat _waveFormat = WaveFormat.CreateIeeeFloatWaveFormat(format.SampleRate, format.ChannelCount);

    private int _frames;
    internal bool ClockRunning => Volatile.Read(ref _frames) >= _waveFormat.SampleRate / 3;

    public WaveFormat WaveFormat => _waveFormat;

    public int Read(Span<byte> destination)
    {
        if (destination.Length % _waveFormat.BlockAlign != 0)
        {
            throw new ArgumentException("WASAPI requested an incomplete output audio frame.", nameof(destination));
        }

        buffer.Read(MemoryMarshal.Cast<byte, float>(destination));
        if (!ClockRunning)
        {
            Volatile.Write(ref _frames, _frames + destination.Length / _waveFormat.BlockAlign);
        }
        return destination.Length;
    }
}
