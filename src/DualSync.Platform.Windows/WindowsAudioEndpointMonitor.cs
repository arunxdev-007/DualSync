using System.Diagnostics;
using DualSync.Core;
using DualSync.Devices;
using NAudio.CoreAudioApi;
using Microsoft.Extensions.Logging;

namespace DualSync.Platform.Windows;

/// <summary>
/// Converts Core Audio callbacks into queued notifications so consumers do not run on the
/// Windows audio notification callback thread.
/// </summary>
public sealed partial class WindowsAudioEndpointMonitor : IAudioEndpointMonitor
{
    private readonly MMDeviceEnumerator _enumerator;
    private readonly MMDeviceNotificationClient _notificationClient;
    private readonly AudioEndpointChangeDispatcher _dispatcher;
    private readonly ILogger<WindowsAudioEndpointMonitor>? _logger;
    private EventHandler<AudioEndpointChange>? _endpointChanged;
    private readonly object _disposeGate = new();
    private Task? _disposeTask;
    private int _disposed;

    public WindowsAudioEndpointMonitor(ILogger<WindowsAudioEndpointMonitor>? logger = null)
    {
        _logger = logger;
        _enumerator = new MMDeviceEnumerator();
        _dispatcher = new AudioEndpointChangeDispatcher();
        _dispatcher.EndpointChanged += OnDispatchedChange;
        try
        {
            _notificationClient = _enumerator.CreateNotificationClient(useSynchronizationContext: false);
            _notificationClient.DeviceAdded += OnDeviceAdded;
            _notificationClient.DeviceRemoved += OnDeviceRemoved;
            _notificationClient.DeviceStateChanged += OnDeviceStateChanged;
            _notificationClient.DefaultDeviceChanged += OnDefaultDeviceChanged;
            _notificationClient.PropertyValueChanged += OnPropertyValueChanged;
        }
        catch
        {
            _enumerator.Dispose();
            _dispatcher.DisposeAsync().AsTask().GetAwaiter().GetResult();
            throw;
        }
    }

    public event EventHandler<AudioEndpointChange>? EndpointChanged
    {
        add => _endpointChanged += value;
        remove => _endpointChanged -= value;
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
        _notificationClient.DeviceAdded -= OnDeviceAdded;
        _notificationClient.DeviceRemoved -= OnDeviceRemoved;
        _notificationClient.DeviceStateChanged -= OnDeviceStateChanged;
        _notificationClient.DefaultDeviceChanged -= OnDefaultDeviceChanged;
        _notificationClient.PropertyValueChanged -= OnPropertyValueChanged;
        _notificationClient.Dispose();
        _enumerator.Dispose();
        await _dispatcher.DisposeAsync().ConfigureAwait(false);
        _dispatcher.EndpointChanged -= OnDispatchedChange;
    }

    private void OnDeviceAdded(object? sender, DeviceNotificationEventArgs args) =>
        QueueChange(new AudioEndpointChange(AudioEndpointChangeKind.Added, args.DeviceId));

    private void OnDeviceRemoved(object? sender, DeviceNotificationEventArgs args) =>
        QueueChange(new AudioEndpointChange(AudioEndpointChangeKind.Removed, args.DeviceId));

    private void OnDeviceStateChanged(object? sender, DeviceStateChangedEventArgs args) =>
        QueueChange(new AudioEndpointChange(
            AudioEndpointChangeKind.StateChanged,
            args.DeviceId,
            MapState(args.NewState)));

    private void OnDefaultDeviceChanged(object? sender, DefaultDeviceChangedEventArgs args) =>
        QueueChange(new AudioEndpointChange(
            AudioEndpointChangeKind.DefaultChanged,
            args.DeviceId,
            Flow: MapFlow(args.Flow)));

    private void OnPropertyValueChanged(object? sender, DevicePropertyChangedEventArgs args) =>
        QueueChange(new AudioEndpointChange(AudioEndpointChangeKind.PropertiesChanged, args.DeviceId));

    private void QueueChange(AudioEndpointChange change)
    {
        if (Volatile.Read(ref _disposed) == 0)
        {
            _dispatcher.TryPublish(change);
        }
    }

    private void OnDispatchedChange(object? sender, AudioEndpointChange change)
    {
        _ = sender;
        var subscribers = _endpointChanged;
        if (subscribers is null)
        {
            return;
        }

        foreach (EventHandler<AudioEndpointChange> subscriber in subscribers.GetInvocationList())
        {
            try
            {
                subscriber(this, change);
            }
            catch (Exception exception)
            {
                    if (_logger is { } logger)
                    {
                        LogNotificationSubscriberFailed(logger, exception);
                    }
                Trace.TraceError("Audio endpoint notification subscriber failed: {0}", exception);
            }
        }
    }

    private static AudioEndpointState MapState(DeviceState state) => state switch
    {
        DeviceState.Active => AudioEndpointState.Active,
        DeviceState.Disabled => AudioEndpointState.Disabled,
        DeviceState.NotPresent => AudioEndpointState.NotPresent,
        DeviceState.Unplugged => AudioEndpointState.Unplugged,
        _ => AudioEndpointState.Unknown
    };

    private static AudioEndpointFlow MapFlow(DataFlow flow) => flow switch
    {
        DataFlow.Render => AudioEndpointFlow.Render,
        DataFlow.Capture => AudioEndpointFlow.Capture,
        DataFlow.All => AudioEndpointFlow.All,
        _ => AudioEndpointFlow.Unknown
    };

    [LoggerMessage(202, LogLevel.Error, "Audio endpoint notification subscriber failed")]
    private static partial void LogNotificationSubscriberFailed(
        ILogger logger,
        Exception exception);
}
