using DualSync.Platform.Windows;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DualSync.App.Animations;
using DualSync.App.ViewModels;

namespace DualSync.App.Views;

public partial class SettingsView : System.Windows.Controls.UserControl, IDisposable
{
    public SettingsView()
    {
        InitializeComponent();
#if STORE_BUILD
        UpdateButton.Visibility = Visibility.Collapsed;
#endif
        Loaded += (_, _) =>
        {
            ThemeManager.ThemeChanged += OnThemeChanged;
            HighlightSelectedTheme();
        };
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
        ThemeSwatches.SizeChanged += (_, _) => UpdateMarker(false);
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) Dispatcher.InvokeAsync(() => UpdateMarker(false));
        };
    }

    public ScrollViewer Scroller => PageScroller;

    public FrameworkElement Header => HeaderBlock;

    private readonly CancellationTokenSource _shutdown = new();
    private ReleaseUpdate? _update;
#if !STORE_BUILD
    private bool _started;
#endif
    private bool _busy;
    internal event Action<Version>? UpdateAvailable;
    internal event Action? UpdateStarted;

    internal async void StartChecks()
    {
#if STORE_BUILD
        Status("Updates are managed by Microsoft Store.");
        await Task.CompletedTask;
        return;
#else
        if (_started) return;
        _started = true;
        using var timer = new PeriodicTimer(TimeSpan.FromHours(24));
        try
        {
            var token = _shutdown.Token;
            do { await CheckAsync(); }
            while (await timer.WaitForNextTickAsync(token));
        }
        catch (OperationCanceledException) { }
#endif
    }

    public void Dispose()
    {
        _shutdown.Cancel();
        _shutdown.Dispose();
        GC.SuppressFinalize(this);
    }

    private void Status(string message)
    {
        UpdateHelp.Text = message;
        UpdateHelp.Visibility = Visibility.Visible;
    }

    private async Task CheckAsync()
    {
        if (_busy || _shutdown.IsCancellationRequested) return;
        _busy = true;
        UpdateButton.IsEnabled = false;
        Status("Checking GitHub for updates…");
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            var current = Version.Parse(typeof(SettingsView).Assembly
                .GetCustomAttributes(typeof(System.Reflection.AssemblyFileVersionAttribute), false)
                .Cast<System.Reflection.AssemblyFileVersionAttribute>().Single().Version);
            var found = await ReleaseUpdate.CheckAsync(current, timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
            if (found != null && _update?.Version != found.Version) UpdateAvailable?.Invoke(found.Version);
            _update = found;
            UpdateButton.Content = found == null ? "Check for updates" : "Install update";
            Status(found == null ? "No newer compatible update found. Checks daily." :
                $"DualSync {found.Version} available · {found.Size / 1000000} MB. Installation restarts DualSync.");
        }
        catch (Exception) { Status("Couldn’t check GitHub. Try again later."); }
        finally { _busy = false; UpdateButton.IsEnabled = true; }
    }

    private async void OnViewUpdates(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (_update is not { } release) { await CheckAsync(); return; }
        var warning = release.FileName.Contains("unsigned") ?
            "This preview has no Windows publisher signature. Windows may block it. Keep security protections enabled.\n\n" : "";
        if (System.Windows.MessageBox.Show(Window.GetWindow(this),
            warning + $"Download and install DualSync {release.Version}? Routing will stop and DualSync will restart.",
            "Update DualSync", MessageBoxButton.OKCancel, MessageBoxImage.Information, MessageBoxResult.Cancel)
            != MessageBoxResult.OK) return;
        _busy = true;
        UpdateButton.IsEnabled = false;
        Status("Downloading and verifying the installer…");
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
            timeout.CancelAfter(TimeSpan.FromMinutes(10));
            var path = await release.DownloadAsync(timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
            using var setup = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path,
                "/SILENT /NORESTART /DUALSYNCUPDATE=1") { UseShellExecute = true });
            if (setup == null) throw new InvalidOperationException();
            UpdateStarted?.Invoke();
        }
        catch (Exception)
        {
            Status("Update cancelled, blocked or unverifiable. Please retry later.");
            _busy = false;
            UpdateButton.IsEnabled = true;
        }
    }

    private void OnThemeClicked(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: string tag } swatch &&
            Enum.TryParse<DualSyncAccentTheme>(tag, out var theme))
        {
            if (DataContext is MainWindowViewModel vm)
            {
                vm.AccentTheme = theme;
            }
            else
            {
                ThemeManager.ApplyTheme(theme, animate: true, persist: true);
            }
        }
    }

    private void OnThemeChanged(object? sender, EventArgs args) => HighlightSelectedTheme(true);

    private void UpdateMarker(bool animate)
    {
        var swatch = ThemeSwatches.Children.OfType<System.Windows.Controls.Button>().FirstOrDefault(
            item => Equals(item.Tag, ThemeManager.CurrentTheme.ToString()));
        if (swatch is null || !swatch.IsArrangeValid || swatch.ActualWidth <= 0) return;
        var origin = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(swatch);
        var x = origin.X + (swatch.ActualWidth - AccentMarker.Width) / 2;
        var y = origin.Y + swatch.ActualHeight + 3;
        var ease = new QuarticEase { EasingMode = EasingMode.EaseOut };
        void Glide(DependencyProperty axis, double from, double to)
        {
            MarkerPosition.SetValue(axis, to);
            MarkerPosition.BeginAnimation(axis, animate && !MotionSettings.IsReducedMotion
                ? new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(MotionSettings.Accent))
                    { EasingFunction = ease, FillBehavior = FillBehavior.Stop }
                : null);
        }
        Glide(TranslateTransform.XProperty, MarkerPosition.X, x);
        Glide(TranslateTransform.YProperty, MarkerPosition.Y, y);
        AccentMarker.Opacity = 1;
    }

    private void HighlightSelectedTheme(bool animate = false)
    {
        var activeName = ThemeManager.CurrentTheme.ToString();
        foreach (var child in ThemeSwatches.Children.OfType<System.Windows.Controls.Button>())
        {
            var isSelected = string.Equals(child.Tag as string, activeName, StringComparison.Ordinal);
            child.BorderThickness = new Thickness(1.5);
            child.SetResourceReference(
                System.Windows.Controls.Control.BorderBrushProperty,
                isSelected ? "AccentPrimaryLightBrush" : "LineBrush");
            child.SetResourceReference(
                System.Windows.Controls.Control.BackgroundProperty,
                isSelected ? "AccentSoftFillBrush" : "PanelBrush");
        }
        UpdateMarker(animate);
    }
}
