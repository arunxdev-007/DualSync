using System.Diagnostics;
using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using DualSync.Audio;
using DualSync.Core;
using DualSync.Devices;

namespace DualSync.App;

/// <summary>
/// Keeps the running output workers aligned with the user's selected endpoint IDs and current
/// endpoint snapshot. Device arrival/state/default notifications trigger an immediate refresh;
/// a slower periodic refresh retries endpoints whose driver was temporarily unavailable.
/// </summary>
public sealed partial class AudioRoutingCoordinator : IAsyncDisposable
{
    private static readonly TimeSpan ReconcileInterval = TimeSpan.FromSeconds(5);
    private readonly AudioDeviceService _audioDevices;
    private readonly AudioDeviceSelectionService _selection;
    private readonly AudioRoutingEngine _engine;
    private readonly ILogger<AudioRoutingCoordinator>? _logger;
    private readonly ConcurrentDictionary<string, AudioOutputSettings> _outputSettings =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private readonly SemaphoreSlim _reconcileGate = new(1, 1);
    private CancellationTokenSource? _monitorCancellation;
    private Task? _monitorTask;
    private int _active;

    public AudioRoutingCoordinator(
        AudioDeviceService audioDevices,
        AudioDeviceSelectionService selection,
        AudioRoutingEngine engine,
        ILogger<AudioRoutingCoordinator>? logger = null)
    {
        _audioDevices = audioDevices ?? throw new ArgumentNullException(nameof(audioDevices));
        _selection = selection ?? throw new ArgumentNullException(nameof(selection));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _logger = logger;
    }

    private volatile AudioOutputSettings _speakerSettings = new();

    public AudioOutputSettings GetOutputSettings(string endpointId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(endpointId);
        if (string.Equals(endpointId, _route?.Speakers, StringComparison.OrdinalIgnoreCase)) return _speakerSettings;
        return _outputSettings.TryGetValue(endpointId, out var settings)
            ? settings
            : new AudioOutputSettings();
    }

    public void SetOutputSettings(string endpointId, AudioOutputSettings settings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(endpointId);
        ArgumentNullException.ThrowIfNull(settings);
        if (string.Equals(endpointId, _route?.Speakers, StringComparison.OrdinalIgnoreCase))
        {
            _speakerSettings = settings;
        }
        else
        {
            _outputSettings[endpointId] = settings;
        }
        _engine.UpdateOutputSettings(endpointId, settings);
    }

    private sealed record VirtualRoute(string Source, string Speakers);
    private volatile VirtualRoute? _route;
    public string? VirtualSourceId => _route?.Source;

    public Task StartAsync(CancellationToken cancellationToken = default) =>
        StartCoreAsync(null, 0, cancellationToken);

    public Task StartVirtualAsync(string sourceId, string speakerId, int delayMs, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(speakerId);
        if (string.Equals(sourceId, speakerId, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The virtual input cannot also be an output.", nameof(sourceId));
        }
        return StartCoreAsync(new VirtualRoute(sourceId, speakerId), delayMs, cancellationToken);
    }

    private async Task StartCoreAsync(VirtualRoute? route, int delayMs, CancellationToken cancellationToken)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Volatile.Read(ref _active) != 0)
            {
                return;
            }

            _route = route;
            if (route == null)
            {
                await _engine.StartAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var endpoints = await _audioDevices.EnumerateRenderEndpointsAsync(cancellationToken).ConfigureAwait(false);
                if (!endpoints.Any(e => e.IsDefault && e.State == AudioEndpointState.Active &&
                    string.Equals(e.Id, route.Speakers, StringComparison.OrdinalIgnoreCase)) ||
                    !endpoints.Any(e => !e.IsDefault && e.State == AudioEndpointState.Active &&
                    string.Equals(e.Id, route.Source, StringComparison.OrdinalIgnoreCase)) ||
                    _selection.SelectedEndpointIds.Contains(route.Source, StringComparer.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("Refresh devices and select physical outputs only.");
                }

                _speakerSettings = new AudioOutputSettings(delayOffset: TimeSpan.FromMilliseconds(delayMs));
                await _engine.StartFromEndpointAsync(route.Source, cancellationToken).ConfigureAwait(false);
            }
            _monitorCancellation = new CancellationTokenSource();
            Interlocked.Exchange(ref _active, 1);
            _selection.SelectionChanged += OnSelectionChanged;
            _audioDevices.EndpointChanged += OnEndpointChanged;
            _monitorTask = Task.Run(
                () => MonitorEndpointsAsync(_monitorCancellation.Token),
                CancellationToken.None);
            if (route == null)
            {
                await ReconcileSafelyAsync(_monitorCancellation.Token).ConfigureAwait(false);
                return;
            }
            await ReconcileAsync(_monitorCancellation.Token).ConfigureAwait(false);
            if (route != null && (!_engine.Outputs.Any(o => string.Equals(o.EndpointId, route.Speakers,
                StringComparison.OrdinalIgnoreCase)) || _engine.Outputs.Count < 2))
            {
                throw new InvalidOperationException("Both speakers and a selected output must be connected.");
            }
        }
        catch
        {
            if (Interlocked.Exchange(ref _active, 0) != 0)
            {
                Unsubscribe();
                _monitorCancellation?.Cancel();
                if (_monitorTask is not null)
                {
                    await _monitorTask.ConfigureAwait(false);
                }

                _monitorCancellation?.Dispose();
                _monitorCancellation = null;
                _monitorTask = null;
            }

            _route = null;
            await _engine.StopAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Interlocked.Exchange(ref _active, 0) == 0)
            {
                await _engine.StopAsync(CancellationToken.None).ConfigureAwait(false);
                return;
            }

            Unsubscribe();
            _monitorCancellation?.Cancel();
            var stopping = _engine.StopAsync(CancellationToken.None);
            if (_monitorTask is not null)
            {
                await _monitorTask.ConfigureAwait(false);
            }

            await _reconcileGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            _reconcileGate.Release();
            try
            {
                await stopping.ConfigureAwait(false);
            }
            finally
            {
                _monitorCancellation?.Dispose();
                _monitorCancellation = null;
                _monitorTask = null;
            }
        }
        finally
        {
            _route = null;
            _lifecycleGate.Release();
        }
    }

    public ValueTask DisposeAsync() => new(StopAsync(CancellationToken.None));

    private async Task MonitorEndpointsAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(ReconcileInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                await ReconcileSafelyAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal stop.
        }
    }

    private async Task ReconcileSafelyAsync(CancellationToken cancellationToken)
    {
        try
        {
            await ReconcileAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal stop.
        }
        catch (Exception exception)
        {
            if (_logger is { } logger)
            {
                LogReconcileFailure(logger, exception);
            }
            Trace.TraceError("Audio endpoint reconciliation failed: {0}", exception);
        }
    }

    private async Task ReconcileAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _active) == 0)
        {
            return;
        }

        await _reconcileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Volatile.Read(ref _active) == 0 || _engine.State != AudioRoutingState.Running)
            {
                return;
            }

            var generation = _engine.CaptureGeneration;
            var endpoints = await _audioDevices.EnumerateRenderEndpointsAsync(cancellationToken)
                .ConfigureAwait(false);
            var current = endpoints.SingleOrDefault(item => item.IsDefault && item.State == AudioEndpointState.Active);
            var route = _route;
            if (route == null && !string.Equals(current?.Id, _engine.CaptureEndpointId, StringComparison.OrdinalIgnoreCase))
            {
                await _engine.CheckDefaultAsync(generation, current?.Id, cancellationToken).ConfigureAwait(false);
                endpoints = await _audioDevices.EnumerateRenderEndpointsAsync(cancellationToken).ConfigureAwait(false);
            }

            var requestedIds = _selection.SelectedEndpointIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (route != null)
            {
                requestedIds.Remove(route.Source);
                requestedIds.Add(route.Speakers);
            }
            var endpointMap = endpoints.ToDictionary(endpoint => endpoint.Id, StringComparer.OrdinalIgnoreCase);
            var outputIds = _engine.Outputs.Select(output => output.EndpointId).ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var outputId in outputIds)
            {
                if (!requestedIds.Contains(outputId) ||
                    !endpointMap.TryGetValue(outputId, out var endpoint) ||
                    endpoint.State != AudioEndpointState.Active ||
                    (route == null && endpoint.IsDefault))
                {
                    await _engine.RemoveOutputAsync(outputId, cancellationToken).ConfigureAwait(false);
                }
            }

            foreach (var endpointId in requestedIds)
            {
                if (outputIds.Contains(endpointId) ||
                    !endpointMap.TryGetValue(endpointId, out var endpoint) ||
                    endpoint.State != AudioEndpointState.Active ||
                    (route == null && endpoint.IsDefault))
                {
                    continue;
                }

                try
                {
                    await _engine.AddOutputAsync(
                            endpointId,
                            GetOutputSettings(endpointId),
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    if (_logger is { } logger)
                    {
                        LogSelectedEndpointStartFailed(logger, exception, endpointId);
                    }
                    Trace.TraceWarning(
                        "Selected endpoint {0} could not be started and will be retried: {1}",
                        endpointId,
                        exception.Message);
                }
            }
        }
        finally
        {
            _reconcileGate.Release();
        }
    }

    private void OnSelectionChanged(object? sender, AudioDeviceSelectionChangedEventArgs args) => QueueReconcile();

    private void OnEndpointChanged(object? sender, AudioEndpointChange args) => QueueReconcile();

    private void QueueReconcile()
    {
        CancellationToken cancellationToken;
        try
        {
            cancellationToken = _monitorCancellation?.Token ?? CancellationToken.None;
        }
        catch (ObjectDisposedException)
        {
            // A selection or endpoint callback can already be in flight while StopAsync
            // disposes the monitor token source.
            return;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        _ = Task.Run(() => ReconcileSafelyAsync(cancellationToken), CancellationToken.None);
    }

    private void Unsubscribe()
    {
        _selection.SelectionChanged -= OnSelectionChanged;
        _audioDevices.EndpointChanged -= OnEndpointChanged;
    }

    [LoggerMessage(300, LogLevel.Error, "Audio endpoint reconciliation failed")]
    private static partial void LogReconcileFailure(ILogger logger, Exception exception);

    [LoggerMessage(301, LogLevel.Warning,
        "Selected endpoint {EndpointId} could not be started and will be retried")]
    private static partial void LogSelectedEndpointStartFailed(
        ILogger logger,
        Exception exception,
        string endpointId);
}
