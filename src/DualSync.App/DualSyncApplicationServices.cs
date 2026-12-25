using DualSync.Audio;
using DualSync.Devices;
using DualSync.Infrastructure;
using DualSync.Platform.Windows;
using Microsoft.Extensions.Logging;

namespace DualSync.App;

/// <summary>Composition root for the Windows device and system-audio capture services.</summary>
public sealed class DualSyncApplicationServices : IAsyncDisposable
{
    private readonly AudioDeviceService _audioDevices;
    private readonly object _disposeGate = new();
    private Task? _disposeTask;

    private DualSyncApplicationServices(
        AudioDeviceService audioDevices,
        AudioDeviceSelectionService deviceSelection,
        IAudioLoopbackCaptureService loopbackCapture,
        IAudioOutputWorkerFactory outputWorkerFactory,
        IDualSyncSettingsStore settingsStore,
        ILoggerFactory loggerFactory,
        JsonLinesFileLoggerProvider logProvider)
    {
        _audioDevices = audioDevices;
        DeviceSelection = deviceSelection;
        LoopbackCapture = loopbackCapture;
        OutputWorkerFactory = outputWorkerFactory;
        SettingsStore = settingsStore;
        LoggerFactory = loggerFactory;
        LogProvider = logProvider;
        StartupRegistration = new WindowsStartupRegistration();
        RoutingEngine = new AudioRoutingEngine(
            loopbackCapture,
            outputWorkerFactory,
            loggerFactory.CreateLogger<AudioRoutingEngine>(),
            async token => (await audioDevices.EnumerateRenderEndpointsAsync(token).ConfigureAwait(false))
                .SingleOrDefault(endpoint => endpoint.IsDefault &&
                    endpoint.State == DualSync.Core.AudioEndpointState.Active)?.Id);
        RoutingCoordinator = new AudioRoutingCoordinator(
            audioDevices,
            deviceSelection,
            RoutingEngine,
            loggerFactory.CreateLogger<AudioRoutingCoordinator>());
    }

    public AudioDeviceService AudioDevices => _audioDevices;

    public AudioDeviceSelectionService DeviceSelection { get; }

    public IAudioLoopbackCaptureService LoopbackCapture { get; }

    public IAudioOutputWorkerFactory OutputWorkerFactory { get; }

    public IDualSyncSettingsStore SettingsStore { get; }

    public WindowsStartupRegistration StartupRegistration { get; }

    public ILoggerFactory LoggerFactory { get; }

    public JsonLinesFileLoggerProvider LogProvider { get; }

    public AudioRoutingEngine RoutingEngine { get; }

    public AudioRoutingCoordinator RoutingCoordinator { get; }

    public static DualSyncApplicationServices Create()
    {
        var logProvider = new JsonLinesFileLoggerProvider();
        var loggerFactory = Microsoft.Extensions.Logging.LoggerFactory.Create(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Information);
            builder.AddProvider(logProvider);
        });
        var endpointSource = new WindowsAudioEndpointSource();
        var endpointMonitor = new WindowsAudioEndpointMonitor(
            loggerFactory.CreateLogger<WindowsAudioEndpointMonitor>());
        var loopbackCapture = new WindowsLoopbackCaptureService();
        var outputWorkerFactory = new WindowsAudioOutputWorkerFactory(
            endpointSource,
            loggerFactory.CreateLogger<WindowsAudioOutputWorkerFactory>());
        return new DualSyncApplicationServices(
            new AudioDeviceService(endpointSource, endpointMonitor),
            new AudioDeviceSelectionService(endpointSource),
            loopbackCapture,
            outputWorkerFactory,
            new SqliteDualSyncSettingsStore(),
            loggerFactory,
            logProvider);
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
        try
        {
            await RoutingCoordinator.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            errors.Add(exception);
        }

        try
        {
            await RoutingEngine.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            errors.Add(exception);
        }

        try
        {
            await _audioDevices.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            errors.Add(exception);
        }

        try
        {
            try { LoggerFactory.Dispose(); }
            finally { LogProvider.Dispose(); }
        }
        catch (Exception exception)
        {
            errors.Add(exception);
        }

        if (errors.Count > 0)
        {
            throw new AggregateException("One or more DualSync services failed during shutdown.", errors);
        }
    }
}
