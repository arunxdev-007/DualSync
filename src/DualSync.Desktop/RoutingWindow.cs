using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace DualSync.Desktop;

internal sealed class RoutingWindow : Window
{
    private static readonly IBrush Accent = Brush.Parse("#72D6EF");
    private static readonly IBrush Muted = Brush.Parse("#B2BEC7");
    private readonly StackPanel _outputs = new() { Spacing = 6 };
    private readonly TextBlock _primary = Label("Looking for devices…", 21, Brushes.White);
    private readonly TextBlock _status = Label("", 14, Muted);
    private readonly Button _refresh = new() { Content = "Refresh" };
    private readonly Button _toggle = new()
    {
        Content = "Start routing", Background = Accent, Foreground = Brushes.Black,
        FontWeight = FontWeight.SemiBold, Padding = new Thickness(23, 12), IsEnabled = false
    };
    private readonly DispatcherTimer _monitor = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly CancellationToken _lifetime;
    private NativeAudio? _audio;
    private string? _primaryId;
    private bool _closing;
    private bool _busy;
    private bool _canClose;

    private static TextBlock Label(string text, double size, IBrush color) => new()
    {
        Text = text, FontSize = size, Foreground = color,
        VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap
    };

    public RoutingWindow()
    {
        var lifetime = new CancellationTokenSource();
        _lifetime = lifetime.Token;
        Title = "DualSync";
        Width = 680;
        Height = 620;
        MinWidth = 440;
        MinHeight = 480;
        Background = Brush.Parse("#101519");
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var mark = Label("DualSync", 29, Brushes.White);
        mark.FontWeight = FontWeight.SemiBold;
        var source = new StackPanel { Spacing = 6 };
        source.Children.Add(Label("SYSTEM OUTPUT", 12, Accent));
        source.Children.Add(_primary);
        var content = new StackPanel { Spacing = 18 };
        content.Children.Add(new Border
        {
            Background = Brush.Parse("#19262D"), CornerRadius = new CornerRadius(9),
            Padding = new Thickness(20, 16), Child = source
        });
        content.Children.Add(Label("Play on these devices too", 18, Brushes.White));
        content.Children.Add(_outputs);
        var columns = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto"), Margin = new Thickness(26) };
        columns.Children.Add(Row(mark, _refresh));
        var scroll = new ScrollViewer { Content = content, Margin = new Thickness(0, 22) };
        Grid.SetRow(scroll, 1);
        columns.Children.Add(scroll);
        var note = Label(OperatingSystem.IsMacOS()
            ? "Start temporarily switches Mac audio to a Multi-Output Device. Stop or close to restore your output."
            : "Uses the system output monitor. Keep this window open or minimized while routing.", 13, Muted);
        note.Margin = new Thickness(0, 0, 0, 16);
        Grid.SetRow(note, 2);
        columns.Children.Add(note);
        var footer = Row(_status, _toggle);
        Grid.SetRow(footer, 3);
        columns.Children.Add(footer);
        Content = columns;
        AddFeedback(_toggle);
        AddFeedback(_refresh);
        Opened += (_, _) => Reveal(content, 8);

        Opened += async (_, _) => await RunAsync(RefreshAsync);
        _refresh.Click += async (_, _) => await RunAsync(RefreshAsync);
        _toggle.Click += async (_, _) => await RunAsync(ToggleAsync);
        _monitor.Tick += async (_, _) =>
        {
            if (_audio is { Exited: true } audio && !_busy)
                await RunAsync(async () =>
                {
                    var message = await audio.ErrorAsync();
                    await StopAsync();
                    _status.Text = message;
                });
        };
        Closing += (_, e) =>
        {
            if (_canClose) return;
            e.Cancel = true;
            _closing = true;
            lifetime.Cancel();
            if (!_busy) Dispatcher.UIThread.Post(async () => await RunAsync(StopAsync));
        };
        Closed += (_, _) => lifetime.Dispose();
    }

    private static bool MotionEnabled =>
        Environment.GetEnvironmentVariable("DUALSYNC_REDUCE_MOTION") != "1";

    private static DoubleTransition Ease(AvaloniaProperty property, int milliseconds) =>
        new() { Property = property, Duration = TimeSpan.FromMilliseconds(milliseconds), Easing = new CubicEaseOut() };

    private static void Reveal(Control item, double distance)
    {
        if (!MotionEnabled) return;
        var shift = new TranslateTransform(0, distance);
        item.RenderTransform = shift;
        item.Opacity = 0;
        item.Transitions = [Ease(OpacityProperty, 160)];
        shift.Transitions = [Ease(TranslateTransform.YProperty, 200)];
        Dispatcher.UIThread.Post(() =>
        {
            item.Opacity = 1;
            shift.Y = 0;
        }, DispatcherPriority.Background);
    }

    private static void AddFeedback(Button item)
    {
        if (!MotionEnabled) return;
        var scale = new ScaleTransform(1, 1)
        {
            Transitions = [Ease(ScaleTransform.ScaleXProperty, 100), Ease(ScaleTransform.ScaleYProperty, 100)]
        };
        item.RenderTransform = scale;
        item.PropertyChanged += (_, change) =>
        {
            if (change.Property == Button.IsPressedProperty || change.Property == IsPointerOverProperty ||
                change.Property == IsEnabledProperty)
                scale.ScaleX = scale.ScaleY = !item.IsEnabled ? 1 : item.IsPressed ? 0.98 : item.IsPointerOver ? 1.005 : 1;
        };
    }

    private static Grid Row(Control left, Control right)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(right, 1);
        right.Margin = new Thickness(16, 0, 0, 0);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    private async Task RunAsync(Func<Task> operation)
    {
        if (_busy || _canClose) return;
        _busy = true;
        UpdateButtons();
        try
        {
            await operation();
        }
        catch (Exception ex)
        {
            _status.Text = ex is OperationCanceledException ? "Timed out. Check the audio server." : ex.Message;
        }
        finally
        {
            if (_closing)
            {
                try { await StopAsync(); }
                catch (IOException ex) { Console.Error.WriteLine(ex.Message); }
                finally
                {
                    _canClose = true;
                    Dispatcher.UIThread.Post(Close);
                }
            }
            _busy = false;
            UpdateButtons();
        }
    }

    private async Task RefreshAsync()
    {
        var known = _outputs.Children.OfType<CheckBox>().Select(c => c.Tag).ToHashSet();
        var previous = Selected();
        _primary.Text = "Checking system output…";
        _primaryId = null;
        _outputs.Children.Clear();
        var devices = await NativeAudio.DiscoverAsync(_lifetime);
        _primaryId = devices.Primary.Id;
        _primary.Text = devices.Primary.Name;
        foreach (var device in devices.EnumerateRenderEndpoints().Where(d => d.CanSelectAsAdditionalOutput))
        {
            var item = new CheckBox
            {
                Content = Label(device.Name, 16, Brushes.White), Tag = device.Id,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(12), IsChecked = previous.Contains(device.Id, StringComparer.Ordinal)
            };
            AddFeedback(item);
            item.IsCheckedChanged += (_, _) =>
            {
                if (item.Content is TextBlock label)
                {
                    label.Foreground = item.IsChecked == true ? Accent : Brushes.White;
                    Reveal(label, 4);
                }
                UpdateButtons();
                UpdateCount();
            };
            _outputs.Children.Add(item);
            if (!known.Contains(item.Tag) && item.Content is TextBlock name) Reveal(name, 6);
        }
        if (_outputs.Children.Count == 0)
            _outputs.Children.Add(Label("Connect another output and click Refresh.", 15, Muted));
        UpdateCount();
        Reveal(_outputs, 9);
    }

    private string[] Selected() => _outputs.Children.OfType<CheckBox>()
        .Where(item => item.IsChecked == true).Select(item => (string)item.Tag!).ToArray();

    private void UpdateCount() => _status.Text = $"{Selected().Length} extra selected";

    private void UpdateButtons()
    {
        _refresh.IsEnabled = _outputs.IsEnabled = !_busy && _audio is null;
        _toggle.IsEnabled = !_busy && (_audio is not null || (_primaryId is not null && Selected().Length > 0));
        _toggle.Content = _audio is null ? "Start routing" : "Stop routing";
    }

    private async Task ToggleAsync()
    {
        if (_audio is not null)
        {
            await StopAsync();
            return;
        }
        _status.Text = "Connecting…";
        Reveal(_status, 4);
        _audio = await NativeAudio.StartAsync(_primaryId!, Selected(), _lifetime);
        _monitor.Start();
        Reveal(_status, 4);
        _status.Text = $"Routing to {Selected().Length + 1} devices";
    }

    private async Task StopAsync()
    {
        _monitor.Stop();
        if (_audio is not { } audio) return;
        _audio = null;
        await audio.DisposeAsync();
        _status.Text = "Routing stopped";
    }
}
