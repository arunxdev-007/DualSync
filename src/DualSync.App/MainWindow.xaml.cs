using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using DualSync.App.Animations;
using DualSync.App.Controls;
using DualSync.App.ViewModels;

namespace DualSync.App;

public partial class MainWindow : System.Windows.Window, IDisposable
{
    private readonly DualSyncApplicationServices _services;
    private readonly MainWindowViewModel _viewModel;
    private readonly SystemTrayController _tray;
    private readonly PageTransitions _pageTransitions = new();
    private readonly Dictionary<MainSection, System.Windows.Controls.Button> _navButtons = [];
    private bool _allowClose;
    private bool _closing;
    private bool _exitRequested;
    private bool _hiding;
    private bool _restorePending;
    private bool _disposed;

    public MainWindow()
    {
        InitializeComponent();
        SettingsPage.UpdateStarted += () => OnTrayExitRequested(this, EventArgs.Empty);
        SettingsPage.UpdateAvailable += version =>
            ToastHost.Show($"DualSync {version} available", "Open Settings to install the update.", ToastSeverity.Success);
        Loaded += (_, _) => SettingsPage.StartChecks();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "DualSync.ico");
        if (File.Exists(iconPath))
        {
            Icon = new BitmapImage(new Uri(iconPath, UriKind.Absolute));
        }

        _services = ((App)System.Windows.Application.Current).Services;
        _viewModel = new MainWindowViewModel(_services, Dispatcher);
        _tray = new SystemTrayController();
        DataContext = _viewModel;

        SidebarMixMeter.AttachLevelProvider(() => _viewModel.CurrentInputPeak);

        _navButtons[MainSection.Overview] = NavOverview;
        _navButtons[MainSection.Devices] = NavDevices;
        _navButtons[MainSection.Synchronization] = NavSynchronization;
        _navButtons[MainSection.Profiles] = NavProfiles;
        _navButtons[MainSection.Diagnostics] = NavDiagnostics;
        _navButtons[MainSection.Settings] = NavSettings;

        _pageTransitions.RegisterPage(MainSection.Overview, OverviewPage, OverviewPage.Scroller, OverviewPage.Header);
        _pageTransitions.RegisterPage(MainSection.Devices, DevicesPage, DevicesPage.Scroller, DevicesPage.Header);
        _pageTransitions.RegisterPage(MainSection.Synchronization, SyncPage, SyncPage.Scroller, SyncPage.Header);
        _pageTransitions.RegisterPage(MainSection.Profiles, ProfilesPage, ProfilesPage.Scroller, ProfilesPage.Header);
        _pageTransitions.RegisterPage(MainSection.Diagnostics, DiagnosticsPage, DiagnosticsPage.Scroller, DiagnosticsPage.Header);
        _pageTransitions.RegisterPage(MainSection.Settings, SettingsPage, SettingsPage.Scroller, SettingsPage.Header);
        _pageTransitions.ShowInitial(_viewModel.CurrentSection);

        _tray.RestoreRequested += OnTrayRestoreRequested;
        _tray.ToggleRoutingRequested += OnTrayToggleRoutingRequested;
        _tray.ExitRequested += OnTrayExitRequested;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.ExportDiagnosticsRequested += OnExportDiagnosticsRequested;
        _viewModel.NotificationRaised += OnNotificationRaised;
        _services.RoutingEngine.OutputFailed += OnOutputFailed;
        _services.RoutingEngine.Faulted += OnRoutingFaulted;

        Loaded += OnLoaded;
        Closing += OnClosing;
        SizeChanged += OnShellSizeChanged;
        IsVisibleChanged += OnShellVisibilityChanged;
        MotionSettings.Changed += OnMotionChanged;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        MotionSettings.Changed -= OnMotionChanged;
        SizeChanged -= OnShellSizeChanged;
        IsVisibleChanged -= OnShellVisibilityChanged;

        _viewModel.Dispose();
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.ExportDiagnosticsRequested -= OnExportDiagnosticsRequested;
        _viewModel.NotificationRaised -= OnNotificationRaised;
        _services.RoutingEngine.OutputFailed -= OnOutputFailed;
        _services.RoutingEngine.Faulted -= OnRoutingFaulted;
        _tray.RestoreRequested -= OnTrayRestoreRequested;
        _tray.ToggleRoutingRequested -= OnTrayToggleRoutingRequested;
        _tray.ExitRequested -= OnTrayExitRequested;
        _tray.Dispose();
        GC.SuppressFinalize(this);
    }

    private void OnShellSizeChanged(object sender, SizeChangedEventArgs args)
    {
        var compact = args.NewSize.Width < 980;
        Rail.Width = new GridLength(compact ? 70 : 188);
        BrandName.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        Brand.Margin = new Thickness(compact ? 17 : 23, 0, 0, 0);
        Dispatcher.InvokeAsync(() => UpdateNavSelection(_viewModel.CurrentSection, false),
            System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void OnShellVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args) =>
        UpdateDashboardActivity();

    private void UpdateDashboardActivity()
    {
        if (_disposed) return;
        var visible = IsVisible && WindowState != WindowState.Minimized;
        MotionSettings.IsWindowActive = visible;
        _viewModel.SetDashboardActive(visible);
    }

    private void OnMotionChanged(object? sender, EventArgs args)
    {
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (_disposed) return;
            PlayStatusDotPulse();
            if (MotionSettings.IsReducedMotion || !MotionSettings.IsWindowActive)
            {
                _pageTransitions.ShowInitial(_viewModel.CurrentSection);
                UpdateNavSelection(_viewModel.CurrentSection, animate: false);
            }
        });
    }

    private async void OnLoaded(object sender, RoutedEventArgs args)
    {
        UpdateNavSelection(_viewModel.CurrentSection, animate: false);
        PlayStatusDotPulse();

        OverviewPage.PlayEntrance();

        try
        {
            await _viewModel.InitializeAsync();
            SyncTrayVisibility();
            if (_viewModel.StartMinimized)
            {
                if (_viewModel.MinimizeToTray)
                {
                    MotionSettings.IsWindowActive = false;
                    Hide();
                }
                else
                {
                    WindowState = WindowState.Minimized;
                }
            }
        }
        catch (Exception exception)
        {
            ToastHost.Show("Device discovery issue", exception.Message, ToastSeverity.Warning, exception.ToString());
        }
    }

    private void MinimizeWindow(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void MaximizeWindow(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    private void CloseWindow(object sender, RoutedEventArgs e) => Close();

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        var maximized = WindowState == WindowState.Maximized;
        MaximizeControl.Content = maximized ? "\uE923" : "\uE922";
        ShellGrid.Margin = new Thickness(maximized ? 7 : 0);
        UpdateDashboardActivity();
    }

    private void OnWindowKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.D1: _viewModel.CurrentSection = MainSection.Overview; e.Handled = true; break;
                case Key.D2: _viewModel.CurrentSection = MainSection.Devices; e.Handled = true; break;
                case Key.D3: _viewModel.CurrentSection = MainSection.Synchronization; e.Handled = true; break;
                case Key.D4: _viewModel.CurrentSection = MainSection.Profiles; e.Handled = true; break;
                case Key.D5: _viewModel.CurrentSection = MainSection.Diagnostics; e.Handled = true; break;
                case Key.D6: _viewModel.CurrentSection = MainSection.Settings; e.Handled = true; break;
                case Key.R:
                    SpinRefreshIcon();
                    _viewModel.RefreshDevicesCommand.Execute(null);
                    e.Handled = true;
                    break;
            }
        }
        else if (e.Key == Key.Escape)
        {
            if (_viewModel.CurrentSection == MainSection.Overview && OverviewPage.GoBack()) e.Handled = true;
            else ToastHost.DismissAll();
        }
    }

    private async void OnClosing(object? sender, CancelEventArgs args)
    {
        if (_allowClose)
        {
            return;
        }

        if (_viewModel.MinimizeToTray && !_exitRequested && !_closing)
        {
            args.Cancel = true;
            if (_hiding) return;
            _hiding = true;
            SyncTrayVisibility();
            await Task.Yield();
            if (!_exitRequested && !_restorePending) await AnimateHideToTrayAsync();
            _hiding = false;
            if (_exitRequested) Close();
            else if (_restorePending) RestoreFromTray();
            return;
        }

        args.Cancel = true;
        if (_closing)
        {
            return;
        }
        _closing = true;
        SettingsPage.Dispose();
        IsEnabled = false;

        // Leave WPF's Closing event first; run graceful fade in parallel with cleanup so audio shutdown is never delayed.
        await Task.Yield();
        try
        {
            var fadeTask = AnimateWindowFadeOutAsync();
            var flushTask = _viewModel.FlushAsync();
            await Task.WhenAll(fadeTask, flushTask);
            await _services.DisposeAsync();
            Dispose();
            _allowClose = true;
            Close();
        }
        catch (Exception exception)
        {
            WindowRoot.Opacity = 1.0;
            System.Windows.MessageBox.Show(this, exception.Message, "DualSync shutdown", MessageBoxButton.OK,
                MessageBoxImage.Error);
            _closing = false;
            IsEnabled = true;
        }
    }

    private Task AnimateHideToTrayAsync()
    {
        if (MotionSettings.IsReducedMotion)
        {
            MotionSettings.IsWindowActive = false;
            Hide();
            return Task.CompletedTask;
        }

        var tcs = new TaskCompletionSource();
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            MotionSettings.IsWindowActive = false;
            Hide();
            WindowRoot.BeginAnimation(OpacityProperty, null);
            WindowRoot.Opacity = 1.0;
            WindowScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            WindowScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            WindowScale.ScaleX = 1.0;
            WindowScale.ScaleY = 1.0;
            tcs.TrySetResult();
        };
        WindowRoot.BeginAnimation(OpacityProperty, fade);
        WindowScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, 0.989, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
        WindowScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, 0.989, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
        return tcs.Task;
    }

    private Task AnimateWindowFadeOutAsync()
    {
        if (MotionSettings.IsReducedMotion)
        {
            return Task.CompletedTask;
        }

        var tcs = new TaskCompletionSource();
        var fade = new DoubleAnimation(WindowRoot.Opacity, 0.0, TimeSpan.FromMilliseconds(160))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        fade.Completed += (_, _) => tcs.TrySetResult();
        WindowRoot.BeginAnimation(OpacityProperty, fade);
        return tcs.Task;
    }

    private void PlayRestoreEntrance()
    {
        if (MotionSettings.IsReducedMotion)
        {
            return;
        }

        var ease = new QuarticEase { EasingMode = EasingMode.EaseOut };
        WindowRoot.Opacity = 0.0;
        WindowScale.ScaleX = 0.989;
        WindowScale.ScaleY = 0.989;
        WindowRoot.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(MotionSettings.Accent)) { EasingFunction = ease });
        WindowScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.989, 1.0, TimeSpan.FromMilliseconds(MotionSettings.Accent)) { EasingFunction = ease });
        WindowScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.989, 1.0, TimeSpan.FromMilliseconds(MotionSettings.Accent)) { EasingFunction = ease });
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(MainWindowViewModel.CurrentSection))
        {
            if (_viewModel.CurrentSection != MainSection.Overview) OverviewPage.LeaveOverview();
            _pageTransitions.TransitionTo(_viewModel.CurrentSection);
            UpdateNavSelection(_viewModel.CurrentSection, animate: MotionSettings.IsWindowActive);
            if (MotionSettings.IsWindowActive && _viewModel.CurrentSection == MainSection.Devices)
                DevicesPage.TriggerDiscoveryPulse();
        }

        if (args.PropertyName is nameof(MainWindowViewModel.MinimizeToTray)
            or nameof(MainWindowViewModel.NotificationsEnabled))
        {
            SyncTrayVisibility();
        }

        if (args.PropertyName is nameof(MainWindowViewModel.RoutingState)
            or nameof(MainWindowViewModel.IsRouting))
        {
            _tray.UpdateRouting(_viewModel.RoutingState);
            PlayStatusDotPulse();
        }
    }

    private void UpdateNavSelection(MainSection section, bool animate)
    {
        foreach (var (key, btn) in _navButtons)
        {
            var isActive = key == section;
            btn.Background = isActive ? (System.Windows.Media.Brush)FindResource("AccentSoftFillBrush") : System.Windows.Media.Brushes.Transparent;
            btn.Foreground = isActive ? System.Windows.Media.Brushes.White : (System.Windows.Media.Brush)FindResource("NavigationTextBrush");
        }

        if (_navButtons.TryGetValue(section, out var activeBtn))
        {
            PageTransitions.MoveNavigationIndicator(NavActivePill, activeBtn, NavContainer, animate);
        }
    }

    private bool _showingRecovery;

    private void PlayStatusDotPulse()
    {
        var recovering = MotionSettings.CanAnimate && _viewModel.IsRecovering;
        if (recovering == _showingRecovery) return;
        _showingRecovery = recovering;
        StatusDot.BeginAnimation(OpacityProperty, recovering
            ? new DoubleAnimation(1, 0.38, TimeSpan.FromMilliseconds(380))
            {
                AutoReverse = true, FillBehavior = FillBehavior.Stop,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            } : null);
    }

    private void OnRefreshButtonClicked(object sender, RoutedEventArgs e)
    {
        SpinRefreshIcon();
        if (_viewModel.CurrentSection == MainSection.Devices)
        {
            DevicesPage.TriggerDiscoveryPulse();
        }
    }

    private void SpinRefreshIcon()
    {
        if (MotionSettings.IsReducedMotion)
        {
            return;
        }

        RefreshRotate.BeginAnimation(
            RotateTransform.AngleProperty,
            new DoubleAnimation(0.0, 360.0, TimeSpan.FromMilliseconds(520))
            {
                EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
            });
    }

    private void OnStatusCapsuleClicked(object sender, MouseButtonEventArgs e)
    {
        _viewModel.CurrentSection = MainSection.Diagnostics;
    }

    private void OnNotificationRaised(object? sender, AppNotification notification)
    {
        ToastHost.Show(notification.Title, notification.Message, notification.Severity, notification.Details);
    }

    private void SyncTrayVisibility()
    {
        _tray.IsVisible = _viewModel.MinimizeToTray || _viewModel.NotificationsEnabled;
        _tray.UpdateRouting(_viewModel.RoutingState);
    }

    private void OnTrayRestoreRequested(object? sender, EventArgs args) =>
        Dispatcher.BeginInvoke(RestoreFromTray);

    internal void RestoreFromTray()
    {
        if (_closing || _exitRequested) return;
        _restorePending = _hiding;
        if (_hiding) return;
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        MotionSettings.IsWindowActive = true;
        PlayRestoreEntrance();
        Activate();
    }

    private void OnTrayToggleRoutingRequested(object? sender, EventArgs args) =>
        Dispatcher.BeginInvoke(() => _viewModel.ToggleRoutingCommand.Execute(null));

    private void OnTrayExitRequested(object? sender, EventArgs args) => Dispatcher.BeginInvoke(() =>
    {
        _exitRequested = true;
        if (!_hiding) Close();
    });

    private void OnOutputFailed(object? sender, DualSync.Audio.AudioOutputFailedEventArgs args) =>
        Dispatcher.BeginInvoke(() =>
        {
            if (_viewModel.NotificationsEnabled)
            {
                _tray.ShowFailure($"{args.EndpointId}: {args.Error.Message}");
            }
        });

    private void OnRoutingFaulted(object? sender, DualSync.Audio.AudioRoutingFaultedEventArgs args) =>
        Dispatcher.BeginInvoke(() =>
        {
            ToastHost.Show("Audio engine fault", args.Error.Message, ToastSeverity.Error, args.Error.ToString());
            if (_viewModel.NotificationsEnabled)
            {
                _tray.ShowFailure(args.Error.Message);
            }
        });

    private async void OnExportDiagnosticsRequested(object? sender, EventArgs args)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            AddExtension = true,
            DefaultExt = ".txt",
            FileName = $"DualSync-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
            Filter = "Text files (*.txt)|*.txt"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var report = new System.Text.StringBuilder()
                .AppendLine("DualSync diagnostics")
                .AppendLine(CultureInfo.InvariantCulture, $"Created: {DateTimeOffset.Now:O}")
                .AppendLine(CultureInfo.InvariantCulture, $"Version: {_viewModel.ApplicationVersion}")
                .AppendLine(CultureInfo.InvariantCulture, $"Routing state: {_viewModel.RoutingStateText}")
                .AppendLine(CultureInfo.InvariantCulture, $"Primary endpoint: {_viewModel.PrimaryDeviceName}")
                .AppendLine(CultureInfo.InvariantCulture, $"Capture format: {_viewModel.CaptureFormatText}")
                .AppendLine(CultureInfo.InvariantCulture, $"Dropped log records: {_services.LogProvider.DroppedRecords}")
                .AppendLine()
                .AppendLine("Outputs:");
            foreach (var output in _services.RoutingEngine.Outputs)
            {
                report.AppendLine(CultureInfo.InvariantCulture,
                    $"- {output.EndpointName} ({output.EndpointId}): {output.State}; " +
                    $"buffered={output.Metrics.BufferedFrames}; dropped={output.Metrics.DroppedFrames}; " +
                    $"underrun={output.Metrics.UnderrunFrames}; volume={output.Settings.Volume:P0}; " +
                    $"muted={output.Settings.IsMuted}; delay={output.Settings.DelayOffset.TotalMilliseconds:0} ms");
                if (output.Failure is not null)
                {
                    report.AppendLine(CultureInfo.InvariantCulture, $"  failure={output.Failure}");
                }
            }

            report.AppendLine().AppendLine("Recent logs:");
            foreach (var entry in _services.LogProvider.RecentEntries)
            {
                report.AppendLine(entry);
            }

            await File.WriteAllTextAsync(dialog.FileName, report.ToString());
            ToastHost.Show("Diagnostics exported", Path.GetFileName(dialog.FileName), ToastSeverity.Success);
        }
        catch (Exception exception)
        {
            ToastHost.Show("Export failed", exception.Message, ToastSeverity.Error, exception.ToString());
        }
    }
}
