using DualSync.Core;
using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace DualSync.Audio;

public enum AudioRoutingState
{
    Stopped,
    Starting,
    Running,
    Stopping,
    Recovering,
    Faulted
}

public sealed class AudioRoutingStateChangedEventArgs(AudioRoutingState state) : EventArgs
{
    public AudioRoutingState State { get; } = state;
}

public sealed class AudioRoutingFaultedEventArgs(Exception error) : EventArgs
{
    public Exception Error { get; } = error;
}

public sealed class AudioOutputFailedEventArgs(string endpointId, Exception error) : EventArgs
{
    public string EndpointId { get; } = endpointId;

    public Exception Error { get; } = error;
}

/// <summary>
/// Captures the system mix once and fans each normalized packet into independent endpoint workers.
/// Output workers own their queues, playback clocks, settings, and failure states.
/// </summary>
public sealed partial class AudioRoutingEngine : IAsyncDisposable
{
    private readonly IAudioLoopbackCaptureService _captureService;
    private readonly IAudioOutputWorkerFactory _outputFactory;
    private readonly ILogger<AudioRoutingEngine>? _logger;
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private readonly object _outputGate = new();
    private readonly object _disposeGate = new();
    private readonly Dictionary<string, IAudioOutputWorker> _outputs = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _reportedOutputFailures = new(StringComparer.OrdinalIgnoreCase);
    private IAudioLoopbackCaptureSession? _captureSession;
    private CancellationTokenSource? _pumpCancellation;
    private Task? _pumpTask;
    private CancellationTokenSource _lifetime = new();
    private readonly Func<CancellationToken, Task<string?>>? _resolveDefault;
    private Exception? _unsafeCleanup;
    private int _failures;
    private long _startedAt;
    private Task? _completionObserver;
    private Task? _disposeTask;
    private long _sessionGeneration;
    private int _state = (int)AudioRoutingState.Stopped;
    private int _disposed;
    private float _inputPeak;

    public AudioRoutingEngine(
        IAudioLoopbackCaptureService captureService,
        IAudioOutputWorkerFactory outputFactory,
        ILogger<AudioRoutingEngine>? logger = null,
        Func<CancellationToken, Task<string?>>? resolveDefault = null)
    {
        _captureService = captureService ?? throw new ArgumentNullException(nameof(captureService));
        _outputFactory = outputFactory ?? throw new ArgumentNullException(nameof(outputFactory));
        _logger = logger;
        _resolveDefault = resolveDefault;
    }

    public event EventHandler<AudioRoutingStateChangedEventArgs>? StateChanged;

    public event EventHandler<AudioRoutingFaultedEventArgs>? Faulted;

    public event EventHandler<AudioOutputFailedEventArgs>? OutputFailed;

    public AudioRoutingState State => (AudioRoutingState)Volatile.Read(ref _state);

    public AudioFormat? CaptureFormat => Volatile.Read(ref _captureSession)?.Format;

    public string? CaptureEndpointId => Volatile.Read(ref _captureSession)?.EndpointId;

    public long CaptureGeneration => Volatile.Read(ref _sessionGeneration);

    public float InputPeak => Volatile.Read(ref _inputPeak);

    public IReadOnlyList<AudioOutputStatus> Outputs
    {
        get
        {
            lock (_outputGate)
            {
                return Array.AsReadOnly(_outputs.Values.Select(ToStatus).ToArray());
            }
        }
    }

    private string? _pinnedSource;

    public Task StartAsync(CancellationToken cancellationToken = default) =>
        StartCoreAsync(null, cancellationToken);

    public Task StartFromEndpointAsync(string endpointId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(endpointId);
        return StartCoreAsync(endpointId, cancellationToken);
    }

    private async Task StartCoreAsync(string? endpointId, CancellationToken cancellationToken)
    {
        using var request = LinkRequest(cancellationToken);
        await _operationGate.WaitAsync(request.Token).ConfigureAwait(false);
        try
        {
            request.Token.ThrowIfCancellationRequested();
            EnsureSafeToOpen();
            if (State != AudioRoutingState.Stopped)
            {
                throw new InvalidOperationException($"Cannot start from {State}.");
            }

            _pinnedSource = endpointId;
            _failures = 0;
            SetState(AudioRoutingState.Starting);
            try
            {
                await OpenAsync(request.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested)
            {
                SetState(AudioRoutingState.Stopped);
                throw;
            }
            catch (Exception error)
            {
                SetState(AudioRoutingState.Faulted);
                RaiseFaulted(error);
                throw;
            }
        }
        finally
        {
            _operationGate.Release();
        }
    }

    private CancellationTokenSource LinkRequest(CancellationToken token)
    {
        lock (_disposeGate)
        {
            ObjectDisposedException.ThrowIf(_disposed != 0, this);
            return CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, token);
        }
    }

    private void EnsureSafeToOpen()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (_unsafeCleanup is not null)
        {
            throw new InvalidOperationException("Capture cleanup failed. Restart the application.", _unsafeCleanup);
        }
    }

    private async Task OpenAsync(CancellationToken token)
    {
        EnsureSafeToOpen();
        token.ThrowIfCancellationRequested();
        var session = _pinnedSource is { } id
            ? await _captureService.StartEndpointAsync(id, token).ConfigureAwait(false)
            : await _captureService.StartDefaultEndpointAsync(token).ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested();
            if (_pinnedSource != null && !string.Equals(session.EndpointId, _pinnedSource, StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("The capture source does not match the requested endpoint.");
            }

            if (_pinnedSource == null && _resolveDefault is not null &&
                !string.Equals(session.EndpointId, await _resolveDefault(token).ConfigureAwait(false),
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("The multimedia default changed during capture startup.");
            }

            if (session.Format != AudioFormat.NormalizedLoopback || session.Completion.IsCompleted)
            {
                throw session.CompletionError ?? new IOException("Invalid or inactive loopback stream.");
            }

            lock (_disposeGate)
            {
                token.ThrowIfCancellationRequested();
                EnsureSafeToOpen();
                InstallCaptureSession(session);
            }
            SetState(AudioRoutingState.Running);
        }
        catch (Exception error)
        {
            try { await session.DisposeAsync().ConfigureAwait(false); }
            catch (Exception cleanup)
            {
                _unsafeCleanup = cleanup;
                throw new AggregateException(error, cleanup);
            }
            throw;
        }
    }

    public Task ReplaceCaptureAsync(CancellationToken cancellationToken = default) =>
        ReplaceAsync(null, null, cancellationToken);

    public Task CheckDefaultAsync(long generation, string? activeDefault, CancellationToken cancellationToken)
    {
        if (_pinnedSource != null || generation != CaptureGeneration || State != AudioRoutingState.Running ||
            string.Equals(CaptureEndpointId, activeDefault, StringComparison.OrdinalIgnoreCase))
        {
            return Task.CompletedTask;
        }

        return ReplaceAsync(generation, null, cancellationToken);
    }

    private async Task ReplaceAsync(long? generation, Exception? cause, CancellationToken cancellationToken)
    {
        using var request = LinkRequest(cancellationToken);
        var token = request.Token;
        await _operationGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested();
            if (generation.HasValue && (generation != CaptureGeneration || State != AudioRoutingState.Running))
            {
                return;
            }
            EnsureSafeToOpen();
            if (State != AudioRoutingState.Running)
            {
                throw new InvalidOperationException($"Cannot replace capture from {State}.");
            }

            SetState(AudioRoutingState.Recovering);
            try
            {
                if (Stopwatch.GetElapsedTime(_startedAt) >= TimeSpan.FromSeconds(10) || generation is null)
                {
                    _failures = 0;
                }
                await StopCaptureCoreAsync().ConfigureAwait(false);
                var saved = await RecycleOutputsForRecoveryAsync().ConfigureAwait(false);
                if (_captureCleanupError is { } cleanup)
                {
                    _captureCleanupError = null;
                    throw new InvalidOperationException("Capture shutdown failed.", cleanup);
                }

                // Count short-lived replacements against the same budget as failed opens.
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    if (_failures >= 3)
                    {
                        throw new InvalidOperationException("Capture recovery exhausted three attempts.", cause);
                    }
                    if (_failures > 0)
                    {
                        await Task.Delay(250 << (_failures - 1), token).ConfigureAwait(false);
                    }
                    _failures++;
                    try
                    {
                        await OpenAsync(token).ConfigureAwait(false);
                        break;
                    }
                    catch (Exception error) when (!token.IsCancellationRequested && _unsafeCleanup is null)
                    {
                        cause = error;
                    }
                }
                await RestoreOutputsAsync(saved, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                SetState(AudioRoutingState.Stopped);
                throw;
            }
            catch (Exception error)
            {
                SetState(AudioRoutingState.Faulted);
                RaiseFaulted(error);
                throw;
            }
        }
        finally
        {
            _operationGate.Release();
        }
    }

    private void InstallCaptureSession(IAudioLoopbackCaptureSession session)
    {
        var generation = Interlocked.Increment(ref _sessionGeneration);
        _captureSession = session;
        _pumpCancellation = new CancellationTokenSource();
        _startedAt = Stopwatch.GetTimestamp();
        var token = _pumpCancellation.Token;
        _completionObserver = Task.Run(() => ObserveCompletionAsync(session, generation, token), CancellationToken.None);
        _pumpTask = Task.Run(() => PumpAsync(session, generation, token), CancellationToken.None);
    }

    private Task<IAudioOutputWorker> OpenOutputAsync(string id, AudioFormat format,
        AudioOutputSettings settings, CancellationToken token) =>
        _pinnedSource is { } captureId
            ? _outputFactory.StartForCaptureAsync(captureId, id, format, settings, token)
            : _outputFactory.StartAsync(id, format, settings, token);

    public async Task<AudioOutputStatus> AddOutputAsync(
        string endpointId,
        AudioOutputSettings? settings = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(endpointId);
        await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            if (State != AudioRoutingState.Running || _captureSession is null)
            {
                throw new InvalidOperationException("Start the audio engine before adding an output.");
            }

            if (string.Equals(endpointId, CaptureEndpointId, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Cannot route audio into the loopback source.");
            }

            lock (_outputGate)
            {
                if (_outputs.ContainsKey(endpointId))
                {
                    throw new InvalidOperationException($"Endpoint '{endpointId}' is already routed.");
                }
            }

            IAudioOutputWorker worker;
            try
            {
                worker = await OpenOutputAsync(
                    endpointId,
                    _captureSession.Format,
                    settings ?? new AudioOutputSettings(),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                RaiseOutputFailed(endpointId, exception);
                throw;
            }

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                lock (_outputGate)
                {
                    _reportedOutputFailures.Remove(endpointId);
                    _outputs.Add(endpointId, worker);
                }
            }
            catch
            {
                await worker.DisposeAsync().ConfigureAwait(false);
                throw;
            }

            return ToStatus(worker);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    public async Task<bool> RemoveOutputAsync(
        string endpointId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(endpointId);
        await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            IAudioOutputWorker? worker;
            lock (_outputGate)
            {
                if (!_outputs.Remove(endpointId, out worker))
                {
                    return false;
                }
            }

            await worker.DisposeAsync().ConfigureAwait(false);
            return true;
        }
        finally
        {
            _operationGate.Release();
        }
    }

    public bool UpdateOutputSettings(string endpointId, AudioOutputSettings settings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(endpointId);
        ArgumentNullException.ThrowIfNull(settings);
        lock (_outputGate)
        {
            if (!_outputs.TryGetValue(endpointId, out var worker))
            {
                return false;
            }

            worker.UpdateSettings(settings);
            return true;
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CancelLifetime();
        // Once stop is accepted, it must finish cleanup even if the caller's token is cancelled.
        await _operationGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await StopCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            lock (_disposeGate)
            {
                if (_disposed == 0 && _lifetime.IsCancellationRequested)
                {
                    _lifetime.Dispose();
                    _lifetime = new CancellationTokenSource();
                }
            }
            _operationGate.Release();
        }
    }

    public ValueTask DisposeAsync()
    {
        Interlocked.Exchange(ref _disposed, 1);
        CancelLifetime();
        lock (_disposeGate)
        {
            _disposeTask ??= DisposeCoreAsync();
            return new ValueTask(_disposeTask);
        }
    }

    private async Task DisposeCoreAsync()
    {
        await _operationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            lock (_disposeGate) { _lifetime.Dispose(); }
            _operationGate.Release();
        }
    }

    private async Task StopCoreAsync()
    {
        if (State == AudioRoutingState.Stopped && _captureSession is null)
        {
            return;
        }

        SetState(AudioRoutingState.Stopping);
        await StopCaptureCoreAsync().ConfigureAwait(false);

        IAudioOutputWorker[] workers;
        lock (_outputGate)
        {
            workers = _outputs.Values.ToArray();
            _outputs.Clear();
            _reportedOutputFailures.Clear();
        }

        var errors = new List<Exception>();
        foreach (var worker in workers)
        {
            try
            {
                await worker.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                errors.Add(exception);
            }
        }

        if (_captureCleanupError is not null)
        {
            errors.Add(_captureCleanupError);
            _captureCleanupError = null;
        }

        if (errors.Count > 0)
        {
            var error = new AggregateException("One or more audio routing resources failed to stop.", errors);
            SetState(AudioRoutingState.Faulted);
            RaiseFaulted(error);
            throw error;
        }

        SetState(AudioRoutingState.Stopped);
    }

    private Exception? _captureCleanupError;

    private async Task StopCaptureCoreAsync()
    {
        Interlocked.Increment(ref _sessionGeneration);
        try { _pumpCancellation?.Cancel(); }
        catch (Exception error) { _captureCleanupError = error; }
        if (_completionObserver is not null)
        {
            await _completionObserver.ConfigureAwait(false);
            _completionObserver = null;
        }
        if (_pumpTask is not null)
        {
            try
            {
                await _pumpTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                _captureCleanupError = exception;
            }
        }

        Volatile.Write(ref _inputPeak, 0f);
        var oldSession = _captureSession;
        _captureSession = null;
        _pumpTask = null;
        _pumpCancellation?.Dispose();
        _pumpCancellation = null;
        if (oldSession is not null)
        {
            try
            {
                await oldSession.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                _unsafeCleanup = exception;
                _captureCleanupError = _captureCleanupError is null
                    ? exception
                    : new AggregateException(_captureCleanupError, exception);
            }
        }
    }

    private async Task PumpAsync(IAudioLoopbackCaptureSession capture, long generation, CancellationToken cancellationToken)
    {
        var sampleBuffer = new float[checked(capture.Format.SampleRate * capture.Format.ChannelCount / 100)];
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var samplesRead = await capture.ReadAsync(sampleBuffer, cancellationToken).ConfigureAwait(false);
                if (samplesRead == 0)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }

                    throw capture.CompletionError ?? new InvalidOperationException(
                        "The system loopback capture stopped while audio routing was active.");
                }

                if (capture.Completion.IsCompleted || generation != Volatile.Read(ref _sessionGeneration))
                {
                    return;
                }

                if (samplesRead % capture.Format.ChannelCount != 0)
                {
                    throw new InvalidDataException("Capture returned an incomplete interleaved audio frame.");
                }

                var peak = 0f;
                for (var index = 0; index < samplesRead; index++)
                {
                    var sample = sampleBuffer[index];
                    if (float.IsFinite(sample))
                    {
                        peak = Math.Max(peak, Math.Abs(sample));
                    }
                }

                Volatile.Write(ref _inputPeak, Math.Clamp(peak, 0f, 1f));

                lock (_outputGate)
                {
                    if (capture.Completion.IsCompleted || generation != Volatile.Read(ref _sessionGeneration))
                    {
                        return;
                    }

                    foreach (var worker in _outputs.Values)
                    {
                        if (worker.State == AudioOutputWorkerState.Running)
                        {
                            worker.TryWriteSamples(sampleBuffer.AsSpan(0, samplesRead));
                        }
                        else if (_reportedOutputFailures.Add(worker.EndpointId))
                        {
                            var error = worker.Failure ?? new InvalidOperationException(
                                $"Output worker '{worker.EndpointId}' stopped unexpectedly.");
                            _ = Task.Run(() => RetireFailedOutputAsync(worker, error), CancellationToken.None);
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The engine's normal stop path cancels this pump.
        }
        catch (Exception exception)
        {
            if (generation == Volatile.Read(ref _sessionGeneration))
            {
                QueueCaptureRecovery(generation, exception);
            }
        }
    }

    private async Task ObserveCompletionAsync(IAudioLoopbackCaptureSession capture, long generation,
        CancellationToken token)
    {
        try
        {
            await capture.Completion.WaitAsync(token).ConfigureAwait(false);
            QueueCaptureRecovery(generation, capture.CompletionError ?? new IOException("Capture ended unexpectedly."));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { QueueCaptureRecovery(generation, error); }
    }

    private void QueueCaptureRecovery(long generation, Exception error)
    {
        // Never wait for lifecycle operations on the pump that those operations join.
        if (generation == CaptureGeneration)
        {
            _ = Task.Run(async () =>
            {
                try { await ReplaceAsync(generation, error, CancellationToken.None).ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                catch (ObjectDisposedException) { }
                catch (Exception failure) { Trace.TraceError("Capture recovery failed: {0}", failure); }
            }, CancellationToken.None);
        }
    }

    private async Task<(string EndpointId, AudioOutputSettings Settings)[]> RecycleOutputsForRecoveryAsync()
    {
        IAudioOutputWorker[] workers;
        lock (_outputGate)
        {
            workers = _outputs.Values.ToArray();
            _outputs.Clear();
            _reportedOutputFailures.Clear();
        }

        var saved = workers.Select(worker => (worker.EndpointId, worker.Settings)).ToArray();
        List<Exception>? errors = null;
        foreach (var worker in workers)
        {
            try { await worker.DisposeAsync().ConfigureAwait(false); }
            catch (Exception exception) { (errors ??= []).Add(exception); }
        }

        if (errors is not null)
        {
            RaiseFaulted(new AggregateException("Some outputs failed to dispose during capture recovery.", errors));
        }

        return saved;
    }

    private async Task RestoreOutputsAsync(
        (string EndpointId, AudioOutputSettings Settings)[] outputs,
        CancellationToken cancellationToken)
    {
        if (State != AudioRoutingState.Running)
        {
            return;
        }

        foreach (var output in outputs)
        {
            if (string.Equals(output.EndpointId, CaptureEndpointId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (cancellationToken.IsCancellationRequested || Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            try
            {
                var worker = await OpenOutputAsync(
                    output.EndpointId, _captureSession!.Format, output.Settings, cancellationToken).ConfigureAwait(false);
                lock (_outputGate)
                {
                    if (State == AudioRoutingState.Running && Volatile.Read(ref _disposed) == 0)
                    {
                        _outputs[output.EndpointId] = worker;
                        continue;
                    }
                }

                await worker.DisposeAsync().ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                RaiseOutputFailed(output.EndpointId, exception);
            }
        }
    }

    private void CancelLifetime()
    {
        lock (_disposeGate)
        {
            Interlocked.Increment(ref _sessionGeneration);
            if (!_lifetime.IsCancellationRequested)
            {
                try { _lifetime.Cancel(); }
                catch (AggregateException error) { Trace.TraceError("Cancellation failed: {0}", error); }
            }
        }
    }

    private void SetState(AudioRoutingState state)
    {
        if (Interlocked.Exchange(ref _state, (int)state) != (int)state)
        {
            if (_logger is { } logger)
            {
                LogStateChanged(logger, state);
            }
            var args = new AudioRoutingStateChangedEventArgs(state);
            var subscribers = StateChanged;
            if (subscribers is null)
            {
                return;
            }

            foreach (EventHandler<AudioRoutingStateChangedEventArgs> subscriber in subscribers.GetInvocationList())
            {
                try
                {
                    subscriber(this, args);
                }
                catch (Exception exception)
                {
                    if (_logger is { } subscriberLogger)
                    {
                        LogStateSubscriberFailed(subscriberLogger, exception);
                    }
                    Trace.TraceError("Audio routing state subscriber failed: {0}", exception);
                }
            }
        }
    }

    private async Task RetireFailedOutputAsync(IAudioOutputWorker worker, Exception error)
    {
        RaiseOutputFailed(worker.EndpointId, error);
        await _operationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var shouldDispose = false;
            lock (_outputGate)
            {
                if (_outputs.TryGetValue(worker.EndpointId, out var current) && ReferenceEquals(current, worker))
                {
                    _outputs.Remove(worker.EndpointId);
                    shouldDispose = true;
                }
            }

            if (shouldDispose)
            {
                await worker.DisposeAsync().ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            RaiseOutputFailed(worker.EndpointId, new AggregateException(error, exception));
        }
        finally
        {
            _operationGate.Release();
        }
    }

    private void RaiseFaulted(Exception exception)
    {
        if (_logger is { } logger)
        {
            LogRoutingFaulted(logger, exception);
        }
        var args = new AudioRoutingFaultedEventArgs(exception);
        var subscribers = Faulted;
        if (subscribers is null)
        {
            return;
        }

        foreach (EventHandler<AudioRoutingFaultedEventArgs> subscriber in subscribers.GetInvocationList())
        {
            try
            {
                subscriber(this, args);
            }
            catch (Exception handlerException)
            {
                Trace.TraceError("Audio routing fault subscriber failed: {0}", handlerException);
            }
        }
    }

    private void RaiseOutputFailed(string endpointId, Exception exception)
    {
        if (_logger is { } logger)
        {
            LogOutputFailed(logger, exception, endpointId);
        }
        var args = new AudioOutputFailedEventArgs(endpointId, exception);
        var subscribers = OutputFailed;
        if (subscribers is null)
        {
            return;
        }

        foreach (EventHandler<AudioOutputFailedEventArgs> subscriber in subscribers.GetInvocationList())
        {
            try
            {
                subscriber(this, args);
            }
            catch (Exception handlerException)
            {
                Trace.TraceError("Audio output failure subscriber failed: {0}", handlerException);
            }
        }
    }

    private static AudioOutputStatus ToStatus(IAudioOutputWorker worker) => new(
        worker.EndpointId,
        worker.EndpointName,
        worker.State,
        worker.Settings,
        worker.Failure,
        worker.Metrics);

    [LoggerMessage(100, LogLevel.Information, "Audio routing state changed to {RoutingState}")]
    private static partial void LogStateChanged(ILogger logger, AudioRoutingState routingState);

    [LoggerMessage(101, LogLevel.Error, "Audio routing engine faulted")]
    private static partial void LogRoutingFaulted(ILogger logger, Exception exception);

    [LoggerMessage(102, LogLevel.Error, "Audio output {EndpointId} failed")]
    private static partial void LogOutputFailed(ILogger logger, Exception exception, string endpointId);

    [LoggerMessage(103, LogLevel.Error, "Audio routing state subscriber failed")]
    private static partial void LogStateSubscriberFailed(ILogger logger, Exception exception);
}
