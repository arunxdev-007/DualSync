using System.Collections.ObjectModel;
using System.Windows.Threading;
using DualSync.App.Animations;
using DualSync.App.Controls;
using DualSync.Audio;
using DualSync.Core;

namespace DualSync.App.ViewModels;

public sealed record AppNotification(
    string Title,
    string? Message,
    ToastSeverity Severity,
    string? Details = null);

public enum MainSection
{
    Overview,
    Devices,
    Synchronization,
    Profiles,
    Diagnostics,
    Settings
}

public sealed class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly DualSyncApplicationServices _services;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _statusTimer;
    private MainSection _currentSection;
    private string _primaryDeviceName = "No default output";
    private string _errorText = string.Empty;
    private string _lastUpdatedText = "Waiting for devices";
    private float _inputPeak;
    private bool _primaryIsBluetooth;
    private bool _hasInitializedDevices;
    private AudioRoutingState _lastNotifiedRoutingState = AudioRoutingState.Stopped;
    private IReadOnlyList<string> _recentLogEntries = Array.Empty<string>();
    private DateTime _lastLogRefreshUtc;
    private string _profileName = string.Empty;
    private AudioRoutingProfile? _selectedProfile;
    private ApplicationSettings _applicationSettings = new();
    private readonly object _settingsSaveGate = new();
    private Task _settingsSaveTask = Task.CompletedTask;

    public MainWindowViewModel(DualSyncApplicationServices services, Dispatcher dispatcher)
    {
        _services = services;
        _dispatcher = dispatcher;
        Devices = [];
        Outputs = [];
        Profiles = [];
        NavigateCommand = new RelayCommand(parameter =>
        {
            if (parameter is MainSection section)
            {
                CurrentSection = section;
            }
        });
        RefreshDevicesCommand = new AsyncRelayCommand(() => RefreshDevicesAsync());
        ApplySelectionCommand = new AsyncRelayCommand(ApplySelectionAsync);
        ToggleRoutingCommand = new AsyncRelayCommand(ToggleRoutingAsync, () =>
            _services.RoutingEngine.State is AudioRoutingState.Stopped or AudioRoutingState.Running or AudioRoutingState.Recovering or AudioRoutingState.Faulted);
        CreateProfileCommand = new AsyncRelayCommand(CreateProfileAsync);
        SaveProfileCommand = new AsyncRelayCommand(SaveProfileAsync, () => SelectedProfile is not null);
        LoadProfileCommand = new AsyncRelayCommand(LoadProfileAsync, () => SelectedProfile is not null);
        DeleteProfileCommand = new AsyncRelayCommand(DeleteProfileAsync, () => SelectedProfile is not null);
        ExportDiagnosticsCommand = new RelayCommand(_ => ExportDiagnosticsRequested?.Invoke(this, EventArgs.Empty));
        ClearErrorCommand = new RelayCommand(_ => ErrorText = string.Empty);
        RefreshDevicesCommand.ExecutionFailed += OnCommandFailed;
        ApplySelectionCommand.ExecutionFailed += OnCommandFailed;
        ToggleRoutingCommand.ExecutionFailed += OnCommandFailed;
        CreateProfileCommand.ExecutionFailed += OnCommandFailed;
        SaveProfileCommand.ExecutionFailed += OnCommandFailed;
        LoadProfileCommand.ExecutionFailed += OnCommandFailed;
        DeleteProfileCommand.ExecutionFailed += OnCommandFailed;

        _services.AudioDevices.EndpointChanged += OnEndpointChanged;
        _services.RoutingEngine.StateChanged += OnRoutingStateChanged;
        _services.RoutingEngine.OutputFailed += OnOutputFailed;
        _statusTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background,
            OnStatusTimerTick, dispatcher);
        _statusTimer.Start();
    }

    public ObservableCollection<EndpointItemViewModel> Devices { get; }

    public ObservableCollection<OutputRouteViewModel> Outputs { get; }

    public ObservableCollection<AudioRoutingProfile> Profiles { get; }

    public bool HasOutputs => Outputs.Count > 0;

    public bool HasNoOutputs => Outputs.Count == 0;

    public string OutputSummary => _services.DeviceSelection.SelectedEndpointIds.Count == 0
        ? "No additional outputs selected"
        : IsRouting ? "Waiting for an available output" : "Output selection saved for this session";

    public string OutputHint => _services.DeviceSelection.SelectedEndpointIds.Count == 0
        ? "Choose an active device to start a second playback path."
        : IsRouting ? "Check that your selected device is connected and is not the primary output."
                    : "Start routing to play audio on the selected devices.";

    public int OutputCount => Outputs.Count;

    public bool HasDevices => Devices.Count > 0;

    public RelayCommand NavigateCommand { get; }

    public RelayCommand ClearErrorCommand { get; }

    public AsyncRelayCommand RefreshDevicesCommand { get; }

    public AsyncRelayCommand ApplySelectionCommand { get; }

    public AsyncRelayCommand ToggleRoutingCommand { get; }

    public AsyncRelayCommand CreateProfileCommand { get; }

    public AsyncRelayCommand SaveProfileCommand { get; }

    public AsyncRelayCommand LoadProfileCommand { get; }

    public AsyncRelayCommand DeleteProfileCommand { get; }

    public RelayCommand ExportDiagnosticsCommand { get; }

    public event EventHandler? ExportDiagnosticsRequested;

    public event EventHandler<AppNotification>? NotificationRaised;

    public event EventHandler? TopologyUpdated;

    public float CurrentInputPeak => _services.RoutingEngine.InputPeak;

    public bool PrimaryIsBluetooth
    {
        get => _primaryIsBluetooth;
        private set => SetProperty(ref _primaryIsBluetooth, value);
    }

    public int SelectedEndpointCount => _services.DeviceSelection.SelectedEndpointIds.Count;

    public bool HasSelectedEndpoints => SelectedEndpointCount > 0;

    public int PendingOutputCount => Devices.Count(device => device.IsSelectable && device.IsSelected);

    public bool IsRecovering => RoutingState == AudioRoutingState.Recovering;

    public bool IsStarting => RoutingState == AudioRoutingState.Starting;

    public bool IsStopping => RoutingState == AudioRoutingState.Stopping;

    public bool IsFaulted => RoutingState == AudioRoutingState.Faulted;

    public bool IsStopped => RoutingState == AudioRoutingState.Stopped;

    public bool IsBusy => RoutingState is AudioRoutingState.Starting or AudioRoutingState.Stopping or AudioRoutingState.Recovering;

    public long DroppedLogRecords => _services.LogProvider.DroppedRecords;

    public bool ReduceMotion
    {
        get => MotionSettings.UserReducedMotion;
        set
        {
            if (MotionSettings.UserReducedMotion == value)
            {
                return;
            }

            MotionSettings.UserReducedMotion = value;
            ThemeManager.SavePreferences();
            OnPropertyChanged(nameof(ReduceMotion));
        }
    }

    public DualSyncAccentTheme AccentTheme
    {
        get => ThemeManager.CurrentTheme;
        set
        {
            if (ThemeManager.CurrentTheme == value)
            {
                return;
            }

            ThemeManager.ApplyTheme(value, animate: true, persist: true);
            OnPropertyChanged(nameof(AccentTheme));
        }
    }

    public IReadOnlyList<DiagramOutputNode> BuildDiagramOutputs()
    {
        var list = new List<DiagramOutputNode>();
        var deviceMap = Devices.ToDictionary(d => d.Id, StringComparer.OrdinalIgnoreCase);

        if (Outputs.Count > 0)
        {
            foreach (var output in Outputs)
            {
                var isBt = output.IsBluetooth ||
                           (deviceMap.TryGetValue(output.EndpointId, out var d) && d.IsBluetooth);
                list.Add(new DiagramOutputNode(
                    output.EndpointId,
                    output.EndpointName,
                    output.State,
                    IsSelectedPreview: false,
                    output.IsMuted,
                    output.VolumePercent / 100.0,
                    output.DelayMilliseconds,
                    isBt));
            }
        }
        else
        {
            foreach (var id in _services.DeviceSelection.SelectedEndpointIds)
            {
                if (deviceMap.TryGetValue(id, out var device))
                {
                    var settings = _services.RoutingCoordinator.GetOutputSettings(id);
                    list.Add(new DiagramOutputNode(
                        device.Id,
                        device.Name,
                        AudioOutputWorkerState.Stopped,
                        IsSelectedPreview: true,
                        settings.IsMuted,
                        settings.Volume,
                        settings.DelayOffset.TotalMilliseconds,
                        device.IsBluetooth));
                }
            }
        }

        return list;
    }

    public string ProfileName
    {
        get => _profileName;
        set => SetProperty(ref _profileName, value);
    }

    public AudioRoutingProfile? SelectedProfile
    {
        get => _selectedProfile;
        set
        {
            if (SetProperty(ref _selectedProfile, value))
            {
                if (value is not null)
                {
                    ProfileName = value.Name;
                }

                SaveProfileCommand.NotifyCanExecuteChanged();
                LoadProfileCommand.NotifyCanExecuteChanged();
                DeleteProfileCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool MinimizeToTray
    {
        get => _applicationSettings.MinimizeToTray;
        set => UpdateSettings(_applicationSettings with { MinimizeToTray = value }, nameof(MinimizeToTray));
    }

    public bool StartMinimized
    {
        get => _applicationSettings.StartMinimized;
        set => UpdateSettings(_applicationSettings with { StartMinimized = value }, nameof(StartMinimized));
    }

    public bool NotificationsEnabled
    {
        get => _applicationSettings.NotificationsEnabled;
        set => UpdateSettings(_applicationSettings with { NotificationsEnabled = value }, nameof(NotificationsEnabled));
    }

    public bool StartWithWindows
    {
        get => _applicationSettings.StartWithWindows;
        set
        {
            if (value == _applicationSettings.StartWithWindows)
            {
                return;
            }

            try
            {
                _services.StartupRegistration.SetEnabled(value);
                UpdateSettings(_applicationSettings with { StartWithWindows = value }, nameof(StartWithWindows));
            }
            catch (Exception exception)
            {
                ErrorText = $"Could not update Windows startup behavior: {exception.Message}";
                OnPropertyChanged(nameof(StartWithWindows));
            }
        }
    }

    public string ApplicationVersion => _services.GetType().Assembly.GetName().Version?.ToString(3) ?? "0.1.0";

    public MainSection CurrentSection
    {
        get => _currentSection;
        set
        {
            if (SetProperty(ref _currentSection, value))
            {
                OnPropertyChanged(nameof(SectionTitle));
            }
        }
    }

    public string SectionTitle => CurrentSection switch
    {
        MainSection.Overview => "Overview",
        MainSection.Devices => "Devices",
        MainSection.Synchronization => "Synchronization",
        MainSection.Profiles => "Profiles",
        MainSection.Diagnostics => "Diagnostics",
        MainSection.Settings => "Settings",
        _ => "DualSync"
    };

    public AudioRoutingState RoutingState => _services.RoutingEngine.State;

    public string RoutingStateText => RoutingState switch
    {
        AudioRoutingState.Running => "Routing audio",
        AudioRoutingState.Recovering => "Reconnecting audio",
        AudioRoutingState.Starting => "Starting audio",
        AudioRoutingState.Stopping => "Stopping audio",
        AudioRoutingState.Faulted => "Audio needs attention",
        _ => "Audio is stopped"
    };

    public string ToggleRoutingText => RoutingState switch
    {
        AudioRoutingState.Running => "Stop routing",
        AudioRoutingState.Recovering => "Stop routing",
        AudioRoutingState.Starting => "Connecting…",
        AudioRoutingState.Stopping => "Stopping…",
        AudioRoutingState.Faulted => "Restart routing",
        _ => "Start routing"
    };

    public bool IsRouting => RoutingState == AudioRoutingState.Running;

    public string PrimaryDeviceName
    {
        get => _primaryDeviceName;
        private set => SetProperty(ref _primaryDeviceName, value);
    }

    public string CaptureFormatText => _services.RoutingEngine.CaptureFormat is { } format
        ? $"{format.SampleRate / 1_000.0:0.#} kHz  ·  {format.ChannelCount} ch  ·  {format.Encoding}"
        : "48 kHz · Stereo · Float";

    public float InputPeak
    {
        get => _inputPeak;
        private set => SetProperty(ref _inputPeak, Math.Clamp(value, 0f, 1f));
    }

    public string ErrorText
    {
        get => _errorText;
        private set
        {
            if (SetProperty(ref _errorText, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorText);

    public string LastUpdatedText
    {
        get => _lastUpdatedText;
        private set => SetProperty(ref _lastUpdatedText, value);
    }

    public IReadOnlyList<string> RecentLogEntries
    {
        get => _recentLogEntries;
        private set => SetProperty(ref _recentLogEntries, value);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await _services.SettingsStore.InitializeAsync(cancellationToken);
        var settings = await _services.SettingsStore.GetApplicationSettingsAsync(cancellationToken);
        try
        {
            settings = settings with { StartWithWindows = _services.StartupRegistration.IsEnabled };
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or System.Security.SecurityException)
        {
            await OnUiAsync(() => ErrorText = $"Could not read Windows startup behavior: {exception.Message}");
        }
        var profiles = await _services.SettingsStore.GetProfilesAsync(cancellationToken);
        await OnUiAsync(() =>
        {
            _applicationSettings = settings;
            OnPropertyChanged(nameof(MinimizeToTray));
            OnPropertyChanged(nameof(StartMinimized));
            OnPropertyChanged(nameof(NotificationsEnabled));
            OnPropertyChanged(nameof(StartWithWindows));
            Profiles.Clear();
            foreach (var profile in profiles)
            {
                Profiles.Add(profile);
            }

            SelectedProfile = profiles.FirstOrDefault(profile => profile.Id == settings.DefaultProfileId);
        });
        await RefreshDevicesAsync(cancellationToken);
        var defaultProfile = profiles.FirstOrDefault(profile => profile.Id == settings.DefaultProfileId);
        if (defaultProfile is not null)
        {
            foreach (var output in defaultProfile.Outputs)
            {
                _services.RoutingCoordinator.SetOutputSettings(output.EndpointId, output.Settings);
            }

            var availableIds = defaultProfile.Outputs
                .Where(output => Devices.Any(device =>
                    string.Equals(device.Id, output.EndpointId, StringComparison.OrdinalIgnoreCase) &&
                    device.IsSelectable))
                .Select(output => output.EndpointId)
                .ToArray();
            if (_services.DeviceSelection.TrySetSelection(availableIds, out var error))
            {
                await RefreshDevicesAsync(resetSelection: true, cancellationToken);
                if (availableIds.Length != defaultProfile.Outputs.Count)
                {
                    ErrorText = "Some outputs in the default profile are unavailable or now serve as the Windows default.";
                }
            }
            else
            {
                ErrorText = error ?? "The default profile could not be applied.";
            }
        }

        RefreshRoutingState();
    }

    public Task RefreshDevicesAsync(CancellationToken cancellationToken = default) =>
        RefreshDevicesAsync(resetSelection: false, cancellationToken);

    private async Task RefreshDevicesAsync(bool resetSelection, CancellationToken cancellationToken = default)
    {
        var endpoints = await _services.AudioDevices.EnumerateRenderEndpointsAsync(cancellationToken)
            .ConfigureAwait(false);
        await OnUiAsync(() =>
        {
            var selected = _services.DeviceSelection.SelectedEndpointIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var existing = Devices.ToDictionary(device => device.Id, StringComparer.OrdinalIgnoreCase);
            var refreshed = new List<EndpointItemViewModel>(endpoints.Count);
            foreach (var endpoint in endpoints)
            {
                if (existing.Remove(endpoint.Id, out var item))
                {
                    // A device notification can arrive between ticking a box and pressing Apply.
                    var keepDraft = !resetSelection && item.IsSelectable && endpoint.CanSelectAsAdditionalOutput;
                    item.Update(endpoint, keepDraft ? item.IsSelected : selected.Contains(endpoint.Id));
                    refreshed.Add(item);
                }
                else
                {
                    var added = new EndpointItemViewModel(endpoint, selected.Contains(endpoint.Id))
                    {
                        IsNewlyDiscovered = _hasInitializedDevices && endpoint.State == AudioEndpointState.Active
                    };
                    refreshed.Add(added);
                }
            }

            _hasInitializedDevices = true;
            foreach (var removed in existing.Values)
            {
                removed.PropertyChanged -= OnDeviceSelectionEdited;
                Devices.Remove(removed);
            }

            var ordered = refreshed.OrderByDescending(item => item.IsSelectable)
                .ThenByDescending(item => item.IsDefault).ThenBy(item => item.Name)
                .ThenBy(item => item.Id, StringComparer.OrdinalIgnoreCase).ToArray();
            for (var target = 0; target < ordered.Length; target++)
            {
                var item = ordered[target];
                var index = Devices.IndexOf(item);
                if (index < 0)
                {
                    item.PropertyChanged += OnDeviceSelectionEdited;
                    Devices.Insert(target, item);
                }
                else if (index != target)
                {
                    Devices.Move(index, target);
                }
            }

            OnPropertyChanged(nameof(PendingOutputCount));
            OnPropertyChanged(nameof(HasDevices));
            OnPropertyChanged(nameof(SelectedEndpointCount));
            OnPropertyChanged(nameof(HasSelectedEndpoints));
            var defaultEndpoint = endpoints.FirstOrDefault(endpoint => endpoint.IsDefault);
            PrimaryDeviceName = defaultEndpoint?.Name ?? "No default output";
            PrimaryIsBluetooth = defaultEndpoint?.Transport == AudioEndpointTransport.Bluetooth;
            LastUpdatedText = $"Updated {DateTime.Now:t}";
            TopologyUpdated?.Invoke(this, EventArgs.Empty);
        });
    }

    public async Task ApplySelectionAsync()
    {
        var requestedIds = Devices.Where(device => device.IsSelectable && device.IsSelected).Select(device => device.Id).ToArray();
        if (!_services.DeviceSelection.TrySetSelection(requestedIds, out var error))
        {
            ErrorText = error ?? "The device selection could not be applied.";
            RaiseNotification("Selection not applied", ErrorText, ToastSeverity.Warning);
            return;
        }

        ErrorText = string.Empty;
        await RefreshDevicesAsync(resetSelection: true);
        RefreshRoutingState();
        CurrentSection = MainSection.Overview;
        RaiseNotification(
            requestedIds.Length == 0 ? "Outputs cleared" : "Selection updated",
            requestedIds.Length == 0
                ? "No additional outputs are currently selected."
                : $"{requestedIds.Length} additional {(requestedIds.Length == 1 ? "output" : "outputs")} ready.",
            ToastSeverity.Success);
    }

    private void OnDeviceSelectionEdited(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(EndpointItemViewModel.IsSelected) or nameof(EndpointItemViewModel.IsSelectable))
        {
            OnPropertyChanged(nameof(PendingOutputCount));
        }
    }

    public async Task CreateProfileAsync()
    {
        var profile = BuildCurrentProfile(Guid.NewGuid(), ProfileName);
        await _services.SettingsStore.SaveProfileAsync(profile);
        await RefreshProfilesAsync(profile.Id);
        ErrorText = string.Empty;
        RaiseNotification("Profile created", $"Saved \"{profile.Name}\".", ToastSeverity.Success);
    }

    public async Task SaveProfileAsync()
    {
        if (SelectedProfile is null)
        {
            return;
        }

        var profile = BuildCurrentProfile(SelectedProfile.Id, ProfileName);
        await _services.SettingsStore.SaveProfileAsync(profile);
        await RefreshProfilesAsync(profile.Id);
        ErrorText = string.Empty;
        RaiseNotification("Profile updated", $"Saved changes to \"{profile.Name}\".", ToastSeverity.Success);
    }

    public async Task LoadProfileAsync()
    {
        var profile = SelectedProfile;
        if (profile is null)
        {
            return;
        }

        var endpointIds = profile.Outputs.Select(output => output.EndpointId).ToArray();
        if (!_services.DeviceSelection.TrySetSelection(endpointIds, out var error))
        {
            ErrorText = error ?? "The profile could not be applied.";
            RaiseNotification("Could not load profile", ErrorText, ToastSeverity.Warning);
            return;
        }

        foreach (var output in profile.Outputs)
        {
            _services.RoutingCoordinator.SetOutputSettings(output.EndpointId, output.Settings);
        }

        _applicationSettings = _applicationSettings with { DefaultProfileId = profile.Id };
        QueueSettingsSave();
        await RefreshDevicesAsync(resetSelection: true);
        RefreshRoutingState();
        ErrorText = string.Empty;
        RaiseNotification("Profile loaded", $"Applied \"{profile.Name}\" ({profile.Outputs.Count} outputs).", ToastSeverity.Success);
    }

    public async Task DeleteProfileAsync()
    {
        var profile = SelectedProfile;
        if (profile is null)
        {
            return;
        }

        await _services.SettingsStore.DeleteProfileAsync(profile.Id);
        if (_applicationSettings.DefaultProfileId == profile.Id)
        {
            _applicationSettings = _applicationSettings with { DefaultProfileId = null };
            QueueSettingsSave();
        }

        await RefreshProfilesAsync(null);
        ErrorText = string.Empty;
        RaiseNotification("Profile deleted", $"Removed \"{profile.Name}\".", ToastSeverity.Info);
    }

    public async Task RefreshProfilesAsync(Guid? selectedId)
    {
        var profiles = await _services.SettingsStore.GetProfilesAsync();
        await OnUiAsync(() =>
        {
            Profiles.Clear();
            foreach (var profile in profiles)
            {
                Profiles.Add(profile);
            }

            SelectedProfile = selectedId is { } id
                ? profiles.FirstOrDefault(profile => profile.Id == id)
                : null;
        });
    }

    public async Task FlushAsync()
    {
        Task saveTask;
        lock (_settingsSaveGate)
        {
            saveTask = _settingsSaveTask;
        }

        await saveTask;
    }

    public async Task ToggleRoutingAsync()
    {
        if (_services.RoutingEngine.State is AudioRoutingState.Running or AudioRoutingState.Recovering)
        {
            await _services.RoutingCoordinator.StopAsync();
        }
        else
        {
            if (_services.DeviceSelection.SelectedEndpointIds.Count == 0)
            {
                ErrorText = "Choose at least one additional output before starting audio routing.";
                CurrentSection = MainSection.Devices;
                return;
            }

            ErrorText = string.Empty;
            if (_services.RoutingEngine.State == AudioRoutingState.Faulted)
            {
                await _services.RoutingCoordinator.StopAsync();
            }

            await _services.RoutingCoordinator.StartAsync();
        }

        RefreshRoutingState();
    }

    public void Dispose()
    {
        foreach (var device in Devices)
        {
            device.PropertyChanged -= OnDeviceSelectionEdited;
        }
        _statusTimer.Stop();
        _services.AudioDevices.EndpointChanged -= OnEndpointChanged;
        _services.RoutingEngine.StateChanged -= OnRoutingStateChanged;
        _services.RoutingEngine.OutputFailed -= OnOutputFailed;
    }

    private async Task OnUiAsync(Action action)
    {
        if (_dispatcher.CheckAccess())
        {
            action();
            return;
        }

        await _dispatcher.InvokeAsync(action, DispatcherPriority.DataBind);
    }

    private void RaiseNotification(string title, string? message, ToastSeverity severity, string? details = null) =>
        NotificationRaised?.Invoke(this, new AppNotification(title, message, severity, details));

    private void RefreshRoutingState()
    {
        var currentState = RoutingState;
        if (currentState != _lastNotifiedRoutingState)
        {
            var previous = _lastNotifiedRoutingState;
            _lastNotifiedRoutingState = currentState;
            if (previous == AudioRoutingState.Recovering && currentState == AudioRoutingState.Running)
            {
                RaiseNotification("Capture restored", "Listening to Windows audio again.", ToastSeverity.Success);
            }
            else if (previous != AudioRoutingState.Running && currentState == AudioRoutingState.Running)
            {
                RaiseNotification("Capture active", "Listening to your Windows default output.", ToastSeverity.Success);
            }
            else if (currentState == AudioRoutingState.Recovering)
            {
                RaiseNotification("Reconnecting audio", "Primary endpoint changed or interrupted.", ToastSeverity.Warning);
            }
            else if (previous == AudioRoutingState.Running && currentState == AudioRoutingState.Stopped)
            {
                RaiseNotification("Routing stopped", "Additional outputs are paused.", ToastSeverity.Info);
            }
        }

        OnPropertyChanged(nameof(RoutingState));
        OnPropertyChanged(nameof(RoutingStateText));
        OnPropertyChanged(nameof(ToggleRoutingText));
        OnPropertyChanged(nameof(IsRouting));
        OnPropertyChanged(nameof(IsRecovering));
        OnPropertyChanged(nameof(IsStarting));
        OnPropertyChanged(nameof(IsStopping));
        OnPropertyChanged(nameof(IsFaulted));
        OnPropertyChanged(nameof(IsStopped));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CaptureFormatText));
        OnPropertyChanged(nameof(DroppedLogRecords));
        ToggleRoutingCommand.NotifyCanExecuteChanged();

        var deviceLookup = Devices.ToDictionary(d => d.Id, StringComparer.OrdinalIgnoreCase);
        var statuses = _services.RoutingEngine.Outputs;
        var liveIds = statuses.Select(status => status.EndpointId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var byId = Outputs.ToDictionary(output => output.EndpointId, StringComparer.OrdinalIgnoreCase);
        foreach (var status in statuses)
        {
            var isBt = deviceLookup.TryGetValue(status.EndpointId, out var dev) && dev.IsBluetooth;
            if (byId.Remove(status.EndpointId, out var existing))
            {
                existing.Update(status, isBt);
            }
            else
            {
                Outputs.Add(new OutputRouteViewModel(status, _services.RoutingCoordinator, isBt));
            }
        }

        foreach (var staleOutput in Outputs.Where(output => !liveIds.Contains(output.EndpointId)).ToArray())
        {
            Outputs.Remove(staleOutput);
        }

        OnPropertyChanged(nameof(HasOutputs));
        OnPropertyChanged(nameof(HasNoOutputs));
        OnPropertyChanged(nameof(OutputSummary));
        OnPropertyChanged(nameof(OutputHint));
        OnPropertyChanged(nameof(OutputCount));
        OnPropertyChanged(nameof(SelectedEndpointCount));
        OnPropertyChanged(nameof(HasSelectedEndpoints));
        TopologyUpdated?.Invoke(this, EventArgs.Empty);
    }

    // Device notifications and recovery are event-driven and independent of UI polling.
    internal void SetDashboardActive(bool active)
    {
        _statusTimer.IsEnabled = active;
    }

    private void OnStatusTimerTick(object? sender, EventArgs args)
    {
        InputPeak = _services.RoutingEngine.InputPeak;
        RefreshRoutingState();
        if (CurrentSection == MainSection.Diagnostics &&
            DateTime.UtcNow - _lastLogRefreshUtc >= TimeSpan.FromSeconds(1))
        {
            _lastLogRefreshUtc = DateTime.UtcNow;
            var recent = _services.LogProvider.RecentEntries.TakeLast(12).ToArray();
            if (!RecentLogEntries.SequenceEqual(recent))
            {
                RecentLogEntries = recent;
            }
        }
    }

    private void OnEndpointChanged(object? sender, AudioEndpointChange args)
    {
        _ = _dispatcher.InvokeAsync(async () =>
        {
            try
            {
                await RefreshDevicesAsync();
                RefreshRoutingState();
            }
            catch (Exception exception)
            {
                ErrorText = exception.Message;
            }
        });
    }

    private void OnRoutingStateChanged(object? sender, AudioRoutingStateChangedEventArgs args) =>
        _dispatcher.BeginInvoke(RefreshRoutingState, DispatcherPriority.DataBind);

    private void OnOutputFailed(object? sender, AudioOutputFailedEventArgs args) =>
        _dispatcher.BeginInvoke(() =>
        {
            ErrorText = $"{args.EndpointId}: {args.Error.Message}";
            RaiseNotification("Output interrupted", "Attempting to reconnect when available.", ToastSeverity.Error,
                $"{args.EndpointId}\n{args.Error}");
            RefreshRoutingState();
        }, DispatcherPriority.DataBind);

    private void OnCommandFailed(Exception exception) =>
        _dispatcher.BeginInvoke(() =>
        {
            ErrorText = exception.Message;
            RaiseNotification("Action failed", exception.Message, ToastSeverity.Error, exception.ToString());
        }, DispatcherPriority.DataBind);

    private AudioRoutingProfile BuildCurrentProfile(Guid profileId, string name)
    {
        if (profileId == Guid.Empty)
        {
            throw new ArgumentException("Profile ID cannot be empty.", nameof(profileId));
        }

        var cleanName = name?.Trim();
        if (string.IsNullOrWhiteSpace(cleanName))
        {
            throw new ArgumentException("Enter a name for this profile.", nameof(name));
        }

        var outputSettings = _services.DeviceSelection.SelectedEndpointIds
            .Select(endpointId => new AudioRoutingProfileOutput(
                endpointId,
                _services.RoutingCoordinator.GetOutputSettings(endpointId)))
            .ToArray();
        return new AudioRoutingProfile(
            profileId,
            cleanName,
            Array.AsReadOnly(outputSettings),
            DateTimeOffset.UtcNow);
    }

    private void UpdateSettings(ApplicationSettings settings, string propertyName)
    {
        if (settings == _applicationSettings)
        {
            return;
        }

        _applicationSettings = settings;
        OnPropertyChanged(propertyName);
        QueueSettingsSave();
    }

    private void QueueSettingsSave()
    {
        var snapshot = _applicationSettings;
        lock (_settingsSaveGate)
        {
            _settingsSaveTask = SaveSettingsAfterAsync(_settingsSaveTask, snapshot);
        }
    }

    private async Task SaveSettingsAfterAsync(Task priorSave, ApplicationSettings settings)
    {
        try
        {
            await priorSave;
        }
        catch
        {
            // A later save is allowed to recover from a previous transient storage error.
        }

        try
        {
            await _services.SettingsStore.SaveApplicationSettingsAsync(settings);
        }
        catch (Exception exception)
        {
            await OnUiAsync(() => ErrorText = $"Could not save settings: {exception.Message}");
        }
    }
}
