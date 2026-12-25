using System.Windows;
using System.Windows.Input;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DualSync.App.Animations;

/// <summary>
/// Pointer and keyboard feedback. Input is never delayed by the visual response.
/// </summary>
public static class ButtonAnimations
{
    public static readonly DependencyProperty EnableTactilePressProperty =
        DependencyProperty.RegisterAttached(
            "EnableTactilePress",
            typeof(bool),
            typeof(ButtonAnimations),
            new PropertyMetadata(false, OnEnableTactilePressChanged));

    public static readonly DependencyProperty PressScaleProperty =
        DependencyProperty.RegisterAttached(
            "PressScale",
            typeof(double),
            typeof(ButtonAnimations),
            new PropertyMetadata(0.965));

    public static bool GetEnableTactilePress(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (bool)element.GetValue(EnableTactilePressProperty);
    }

    public static void SetEnableTactilePress(DependencyObject element, bool value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(EnableTactilePressProperty, value);
    }

    public static double GetPressScale(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (double)element.GetValue(PressScaleProperty);
    }

    public static void SetPressScale(DependencyObject element, double value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(PressScaleProperty, value);
    }

    private static void OnEnableTactilePressChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
        {
            return;
        }

        if (e.NewValue is true)
        {
            element.PreviewMouseLeftButtonDown += OnPointerDown;
            element.PreviewMouseLeftButtonUp += OnPointerUp;
            element.MouseEnter += OnHover;
            element.MouseLeave += OnHover;
            element.LostMouseCapture += OnRelease;
            element.LostKeyboardFocus += OnRelease;
            element.PreviewKeyDown += OnKeyDown;
            element.PreviewKeyUp += OnKeyUp;
            element.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnClick), true);
        }
        else
        {
            element.PreviewMouseLeftButtonDown -= OnPointerDown;
            element.PreviewMouseLeftButtonUp -= OnPointerUp;
            element.MouseEnter -= OnHover;
            element.MouseLeave -= OnHover;
            element.LostMouseCapture -= OnRelease;
            element.LostKeyboardFocus -= OnRelease;
            element.PreviewKeyDown -= OnKeyDown;
            element.PreviewKeyUp -= OnKeyUp;
            element.RemoveHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnClick));
        }
    }

    private static void AnimateScale(FrameworkElement element, double target, double ms, IEasingFunction ease)
    {
        element.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        var scale = DeviceAnimations.EnsureScaleTransform(element);
        var current = scale.ScaleX;
        scale.ScaleX = scale.ScaleY = MotionSettings.IsReducedMotion ? 1 : target;
        var motion = MotionSettings.IsReducedMotion ? null : new DoubleAnimation(current, target, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = ease, FillBehavior = FillBehavior.Stop
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, motion);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, motion);
    }

    private static void Press(FrameworkElement item)
    {
        if (item.IsEnabled)
            AnimateScale(item, GetPressScale(item), 82, new CubicEase { EasingMode = EasingMode.EaseOut });
    }

    private static void OnKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!e.IsRepeat && e.Key is Key.Space or Key.Enter) Press((FrameworkElement)sender);
    }

    private static void OnKeyUp(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key is Key.Space or Key.Enter) OnRelease(sender, e);
    }

    private static void OnPointerDown(object sender, MouseButtonEventArgs e) => Press((FrameworkElement)sender);

    private static void OnPointerUp(object sender, MouseButtonEventArgs e) => OnRelease(sender, e);

    private static void OnRelease(object sender, EventArgs e)
    {
        AnimateScale((FrameworkElement)sender, 1, 255,
            new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.32 });
    }

    private static void OnHover(object sender, System.Windows.Input.MouseEventArgs e)
    {
        var item = (FrameworkElement)sender;
        if (!item.IsMouseOver) OnRelease(sender, e);
        var translate = DeviceAnimations.EnsureTranslateTransform(item);
        if (MotionSettings.IsReducedMotion)
        {
            translate.BeginAnimation(TranslateTransform.YProperty, null);
            translate.Y = 0;
            return;
        }
        var from = translate.Y;
        translate.Y = item.IsMouseOver ? -1 : 0;
        translate.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(from, translate.Y, TimeSpan.FromMilliseconds(155))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            });
    }

    private static void OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement item || MotionSettings.IsReducedMotion || !item.IsVisible) return;
        var layer = AdornerLayer.GetAdornerLayer(item);
        if (layer is null) return;
        var origin = item.IsMouseOver ? Mouse.GetPosition(item) :
            new System.Windows.Point(item.ActualWidth / 2, item.ActualHeight / 2);
        var light = new ClickLight(item, origin);
        layer.Add(light);
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(360))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        fade.Completed += (_, _) => layer.Remove(light);
        light.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    // A brief highlight radiates from the point of contact. It never intercepts input.
    private sealed class ClickLight : Adorner
    {
        private readonly RadialGradientBrush _brush;

        public ClickLight(FrameworkElement target, System.Windows.Point origin) : base(target)
        {
            IsHitTestVisible = false;
            var color = target is System.Windows.Controls.Button { Background: SolidColorBrush fill } &&
                fill.Color == ThemeManager.CurrentPalette.PrimaryLight ? Colors.White : ThemeManager.CurrentPalette.PrimaryLight;
            _brush = new RadialGradientBrush(System.Windows.Media.Color.FromArgb(84, color.R, color.G, color.B),
                System.Windows.Media.Color.FromArgb(0, color.R, color.G, color.B))
            {
                MappingMode = BrushMappingMode.Absolute, Center = origin, GradientOrigin = origin
            };
            var spread = new DoubleAnimation(5, Math.Max(68, target.ActualWidth * 0.88), TimeSpan.FromMilliseconds(335))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            _brush.BeginAnimation(RadialGradientBrush.RadiusXProperty, spread);
            _brush.BeginAnimation(RadialGradientBrush.RadiusYProperty, spread);
        }

        protected override void OnRender(DrawingContext drawingContext) =>
            drawingContext.DrawRoundedRectangle(_brush, null, new Rect(AdornedElement.RenderSize), 7, 7);
    }
}
