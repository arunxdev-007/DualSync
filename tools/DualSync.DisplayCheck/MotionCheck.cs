using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using DualSync.App.Animations;
using DualSync.App.Controls;
using DualSync.App.ViewModels;
using DualSync.App.Views;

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
            Title = "DualSync motion check", Content = panel, Width = 840, Height = 580,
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
            foreach (var section in pages.Keys.Skip(1).Append(MainSection.Overview))
            {
                transitions.TransitionTo(section);
                await Task.Delay(500);
                Verify(section);
            }
            for (int i = 0; i < 18; i++)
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
}
