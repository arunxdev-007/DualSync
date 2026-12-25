using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DualSync.App.Animations;
using DualSync.App.ViewModels;

namespace DualSync.App.Views;

public partial class SettingsView : System.Windows.Controls.UserControl
{
    public SettingsView()
    {
        InitializeComponent();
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

    private void OnThemeClicked(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: string tag } swatch &&
            Enum.TryParse<DualSyncAccentTheme>(tag, out var theme))
        {
            if (swatch.Content is StackPanel panel && panel.Children[0] is FrameworkElement dot)
            {
                var scale = DeviceAnimations.EnsureScaleTransform(dot);
                dot.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
                if (!MotionSettings.IsReducedMotion)
                {
                    var pop = new System.Windows.Media.Animation.DoubleAnimation(0.58, 1, TimeSpan.FromMilliseconds(330))
                    {
                        EasingFunction = new System.Windows.Media.Animation.BackEase
                        {
                            EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut, Amplitude = 0.42
                        }
                    };
                    scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, pop);
                    scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, pop);
                }
            }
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
                ? new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(310))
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
