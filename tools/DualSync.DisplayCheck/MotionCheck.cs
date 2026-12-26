using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using DualSync.App.Animations;
using DualSync.App.Controls;
using DualSync.App.ViewModels;
using DualSync.App.Views;
using DualSync.Audio;
using System.Windows.Media.Imaging;

internal static class MotionCheck
{
    public static void Run(Application app)
    {
        var pages = new Dictionary<MainSection, UserControl>
        {
            [MainSection.Overview] = new DashboardView(),
            [MainSection.Devices] = new DevicesView(),
            [MainSection.Synchronization] = new SynchronizationView(),
            [MainSection.Profiles] = new ProfilesView(),
            [MainSection.Diagnostics] = new DiagnosticsView(),
            [MainSection.Settings] = new SettingsView()
        };
        var panel = new Grid();
        var transitions = new PageTransitions();
        foreach (var (section, page) in pages)
        {
            transitions.RegisterPage(section, page, page.FindName("PageScroller") as ScrollViewer,
                page.FindName("HeaderBlock") as FrameworkElement);
            panel.Children.Add(page);
        }
        var slider = new AnimatedSlider { Minimum = 0, Maximum = 100, Value = 80, VerticalAlignment = VerticalAlignment.Bottom };
        panel.Children.Add(slider);
        var host = new Window
        {
            Title = "DualSync motion check", Content = panel, Width = 950, Height = 740,
            ShowActivated = false, ShowInTaskbar = false, Opacity = 0
        };
        transitions.ShowInitial(MainSection.Overview);
        void Verify(MainSection selected)
        {
            foreach (var (key, page) in pages)
            {
                if (page.IsHitTestVisible != (key == selected) || page.IsEnabled != (key == selected) ||
                    (page.Visibility == Visibility.Visible) != (key == selected))
                    throw new InvalidOperationException($"Unexpected interactive page: {key} after {selected}");
            }
            if (pages[selected].Opacity < 0.999 || !pages[selected].RenderTransform.Value.IsIdentity)
                throw new InvalidOperationException($"Unsettled page: {selected}");
        }
        host.Loaded += async (_, _) =>
        {
            var edits = 0;
            slider.ValueChanged += (_, _) => ++edits;
            slider.SpringToValue(25);
            if (edits != 1 || slider.Value != 25) throw new InvalidOperationException("Reset did not commit exactly once.");
            var refresh = (Button)pages[MainSection.Overview].FindName("RoutingActionButton");
            refresh.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await VerifyMapAsync((DashboardView)pages[MainSection.Overview]);
            foreach (var section in pages.Keys.Skip(1).Append(MainSection.Overview))
            {
                transitions.TransitionTo(section);
                await Task.Delay(500);
                Verify(section);
            }
            for (int i = 0; i < 30; i++)
            {
                transitions.TransitionTo(pages.Keys.ElementAt(i % pages.Count));
                await Task.Delay(22);
            }
            await Task.Delay(500);
            Verify(MainSection.Settings);
            foreach (var palette in ThemeManager.Palettes)
            {
                ThemeManager.ApplyTheme(palette.Id, animate: true, persist: false);
                await Task.Delay(400);
                if (refresh.Background is not SolidColorBrush brush || brush.Color != palette.PrimaryLight)
                    throw new InvalidOperationException($"Accent transition failed for {palette.Id}. Expected {palette.PrimaryLight} but got {refresh.Background}. Resource {app.Resources["AccentPrimaryLightBrush"]}");
            }
            if (edits != 1) throw new InvalidOperationException("Visual motion changed the slider value.");
            Console.WriteLine($"All pages, rapid switching, click, slider reset and four accents passed. System reduced motion = {MotionSettings.SystemReducedMotion}");
            MotionSettings.UserReducedMotion = true;
            transitions.TransitionTo(MainSection.Devices);
            Verify(MainSection.Devices);
            Console.WriteLine("Reduced motion settled immediately.");
            host.Close();
        };
        app.Run(host);
    }

    private static async Task VerifyMapAsync(DashboardView dashboard)
    {
        dashboard.DataContext = new
        {
            PrimaryDeviceName = "Headphones (OnePlus Nord Buds 3r)",
            DashboardAction = "Start routing",
            DashboardActionIcon = StatusIcons.Play,
            HasNoOutputs = true,
            NoAvailableOutputs = false,
            PrimaryGlyph = StatusIcons.Headphones,
            Devices = new[] { new EndpointItemViewModel(new DualSync.Core.AudioEndpointDescriptor(
                "monitor", "Speakers (Realtek Audio)", null, DualSync.Core.AudioEndpointState.Active,
                DualSync.Core.AudioEndpointTransport.Unknown, false), true) }
        };
        var panel = (Border)dashboard.FindName("MapPanel");
        var map = (ConnectionDiagram)dashboard.FindName("TopologyDiagram");
        void Click(string name) => ((Button)dashboard.FindName(name)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        void Verify(bool open)
        {
            if (panel.Clip != null || panel.IsVisible != open || panel.IsHitTestVisible != open)
                throw new InvalidOperationException("Signal map failed to settle.");
        }

        void Snapshot(string name)
        {
            if (!Environment.GetCommandLineArgs().Contains("--preview")) return;
            var scale = VisualTreeHelper.GetDpi(panel).DpiScaleX;
            FrameworkElement target = name == "full" ? dashboard : dashboard.Header;
            var frame = new RenderTargetBitmap((int)(target.ActualWidth * scale), (int)(target.ActualHeight * scale),
                96 * scale, 96 * scale, PixelFormats.Pbgra32);
            frame.Render(target);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(frame));
            System.IO.Directory.CreateDirectory("artifacts");
            using var stream = System.IO.File.Create($"artifacts/map-{name}.png");
            encoder.Save(stream);
        }

        map.UpdateTopology(AudioRoutingState.Stopped, "Speakers (Realtek(R) Audio)", false, []);
        var intervals = new List<double>();
        var lastFrame = TimeSpan.Zero;
        void Sample(object? _, EventArgs args)
        {
            var stamp = ((RenderingEventArgs)args).RenderingTime;
            if (stamp <= lastFrame) return;
            if (lastFrame > TimeSpan.Zero) intervals.Add((stamp - lastFrame).TotalMilliseconds);
            lastFrame = stamp;
        }
        CompositionTarget.Rendering += Sample;
        Click("MapTrigger");
        await Task.Delay(1300);
        Verify(true);
        Snapshot("idle");

        float peak = 0.46f;
        map.AttachPeakProvider(() => peak);
        DiagramOutputNode[] outputs = [
            new("monitor", "Studio monitors", AudioOutputWorkerState.Running, false, false, 1, 20, false),
            new("usb", "USB interface", AudioOutputWorkerState.Running, false, true, 1, 0, false)
        ];
        map.UpdateTopology(AudioRoutingState.Running, "Headphones (OnePlus Nord Buds 3r)", true, outputs);
        await Task.Delay(1420);
        CompositionTarget.Rendering -= Sample;
        if (intervals.Count != 0)
        {
            intervals.Sort();
            Console.WriteLine($"Map composition callbacks (hidden host): {intervals.Count}, median {intervals[intervals.Count / 2]:F1} ms, p95 {intervals[(int)(intervals.Count * 0.95)]:F1} ms, over 16.7 ms {intervals.Count(x => x > 16.7)}.");
        }
        Snapshot("active");
        map.UpdateTopology(AudioRoutingState.Stopped, "Headphones (OnePlus Nord Buds 3r)", true,
            [outputs[0] with { Name = "Speakers (Realtek Audio)", State = AudioOutputWorkerState.Stopped, IsSelectedPreview = true, DelayMs = 0 }]);
        await Task.Delay(600);
        Snapshot("full");
        map.UpdateTopology(AudioRoutingState.Running, "Headphones (OnePlus Nord Buds 3r)", true, outputs);
        if (!MotionSettings.IsReducedMotion)
        {
            map.Advance(0.4);
            if (map.PulseCount == 0) throw new InvalidOperationException("Signal did not reach the map.");
            peak = 0;
            for (var step = 0; step < 120; step++) map.Advance(1d / 60);
            if (map.PulseCount != 0 || map.HasFrameSubscription)
                throw new InvalidOperationException("Map did not fall asleep in silence.");
        }
        var detail = (Grid)dashboard.FindName("Detail");
        var anchor = map.TargetFor("monitor") ?? throw new InvalidOperationException("Missing map target.");
        var changes = new List<string>();
        OutputRouteViewModel Output(string id) => new(
            new AudioOutputStatus(id, "Realtek speakers", AudioOutputWorkerState.Running, new(), null, default),
            (key, _) => changes.Add(key));
        var selected = Output("monitor");
        var other = Output("usb");
        dashboard.ShowOutput(selected, anchor);
        await Task.Delay(510);
        if (!detail.IsVisible || detail.DataContext != selected || detail.Opacity < .99)
            throw new InvalidOperationException("Wrong device detail.");
        var mixer = (OutputControls)dashboard.FindName("DetailControls");
        var volume = (AnimatedSlider)mixer.FindName("VolumeSlider");
        volume.SetCurrentValue(RangeBase.ValueProperty, 72d);
        await Task.Delay(55);
        if (selected.VolumePercent != 72 || !changes.SequenceEqual(["monitor"]))
            throw new InvalidOperationException("Volume write was not isolated.");
        Snapshot("detail");
        dashboard.GoBack();
        await Task.Delay(370);
        if (detail.IsVisible) throw new InvalidOperationException("Detail did not close.");
        dashboard.ShowOutput(selected, anchor);
        await Task.Delay(75);
        dashboard.GoBack();
        await Task.Delay(360);
        if (detail.IsVisible) throw new InvalidOperationException("Interrupted detail returned.");
        dashboard.ShowOutput(selected, anchor);
        dashboard.CheckOutput([other]);
        if (detail.IsVisible || detail.DataContext != null)
            throw new InvalidOperationException("Removed device is still interactive.");
        dashboard.ShowOutput(selected, anchor);
        MotionSettings.UserReducedMotion = true;
        if (detail.Opacity != 1) throw new InvalidOperationException("Reduced motion did not settle.");
        dashboard.GoBack();
        for (var i = 0; i < 50; i++)
        {
            dashboard.ShowOutput(selected, anchor);
            dashboard.GoBack();
        }
        if (detail.IsVisible || changes.Count != 1)
            throw new InvalidOperationException("Navigation changed audio settings.");
        MotionSettings.UserReducedMotion = false;
        Console.WriteLine("Detail identity, volume isolation, reversal, removal and 50 reduced motion cycles passed.");
        peak = 0;
        map.UpdateTopology(AudioRoutingState.Recovering, "Headphones", true,
            [outputs[0] with { State = AudioOutputWorkerState.Faulted }, outputs[1]]);
        await Task.Delay(560);
        Snapshot("recovery");
        Click("MapBack");
        await Task.Delay(90);
        Click("MapTrigger");
        await Task.Delay(105);
        Click("MapBack");
        await Task.Delay(520);
        Verify(false);
        MotionSettings.UserReducedMotion = true;
        Click("MapTrigger");
        Verify(true);
        Click("MapBack");
        Verify(false);
        MotionSettings.UserReducedMotion = false;
        map.AttachPeakProvider(null);
        Console.WriteLine("Signal map opened and closed, including interrupted and reduced-motion transitions.");
    }
}
