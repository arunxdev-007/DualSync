using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DualSync.App.Animations;
using DualSync.App.Views;

internal static class Program
{
    // Detached WPF roots let us exercise scale factors without changing the user's display.
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Contains("--motion", StringComparer.Ordinal))
        {
            var testApp = new Application();
            foreach (var resource in new[] { "Colors", "Typography", "Motion", "Controls" })
            {
                testApp.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri($"pack://application:,,,/DualSync.App;component/Themes/{resource}.xaml")
                });
            }
            MotionCheck.Run(testApp);
            return;
        }
        var app = new DualSync.App.App();
        app.InitializeComponent();
        // WPF sends Application resource invalidations only to registered windows.
        var live = new DashboardView();
        var host = new Window { Content = live, ShowInTaskbar = false };
        var liveAction = (Button)live.FindName("RoutingActionButton");
        foreach (var scale in new[] { 1.0, 1.25, 1.5, 1.75, 2.0 })
        {
            var width = Math.Clamp(1600 / scale, 800, 1220);
            var area = new Size(width - (width < 1030 ? 174 : 214) - 62, Math.Min(660, 1080 / scale - 120));
            foreach (var palette in ThemeManager.Palettes)
            {
                ThemeManager.ApplyTheme(palette.Id, animate: false, persist: false);
                if (liveAction.Background is not SolidColorBrush active || active.Color != palette.PrimaryLight)
                    throw new InvalidOperationException($"Live accent failed for {palette.Id}: {liveAction.Background}");
                UserControl[] pages = [new DashboardView(), new DevicesView(), new SynchronizationView(),
                new ProfilesView(), new DiagnosticsView(), new SettingsView()];
                var roots = pages.Select(page => new Border { Child = page }).ToArray();
                foreach (var root in roots)
                {
                    VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
                    root.DataContext = new
                    {
                        ToggleRoutingText = "Start routing",
                        HasNoOutputs = true,
                        InputPeak = 0.45f,
                        CaptureFormatText = "48 kHz stereo float",
                        RoutingStateText = "Audio is stopped",
                        PrimaryDeviceName = "Headphones (OnePlus Nord Buds 3r)",
                        PendingOutputCount = 1
                    };
                }
                var action = (Button)pages[0].FindName("RoutingActionButton");
                foreach (var root in roots)
                {
                    root.Measure(area);
                    root.Arrange(new Rect(area));
                    root.UpdateLayout();
                    var bitmap = new RenderTargetBitmap((int)Math.Ceiling(area.Width * scale),
                        (int)Math.Ceiling(area.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                    bitmap.Render(root);
                    if (Math.Abs(VisualTreeHelper.GetDpi(root.Child).DpiScaleX - scale) > 0.001)
                        throw new InvalidOperationException("Unexpected page DPI");
                    foreach (var control in Descendants(root).OfType<System.Windows.Controls.Primitives.ButtonBase>())
                    {
                        if (control.Visibility != Visibility.Visible || control.ActualHeight == 0) continue;
                        var x = control.TranslatePoint(default, root).X;
                        if (x < -1 || x + control.ActualWidth > area.Width + 1 || control.ActualWidth < 1)
                            throw new InvalidOperationException($"{root.Child.GetType().Name} {control.Content} outside {area.Width} at {x}");
                    }
                }
                if (action.ActualWidth < 140 || action.Background is not SolidColorBrush brush ||
                    brush.Color != palette.PrimaryLight)
                    throw new InvalidOperationException($"Action failed for {palette.Id}");
                Console.WriteLine($"{scale:P0} {palette.Id} {brush.Color} - six views rendered");
            }
        }
        host.Close();
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
}
