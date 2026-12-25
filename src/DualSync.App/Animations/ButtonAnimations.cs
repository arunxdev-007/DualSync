using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DualSync.App.Animations;

/// <summary>
/// Attached behaviors providing tactile 80 ms press compression and subtle spring release
/// across buttons, toggles, and interactive cards.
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
            element.MouseLeave += OnPointerLeave;
            element.LostMouseCapture += OnPointerLeave;
        }
        else
        {
            element.PreviewMouseLeftButtonDown -= OnPointerDown;
            element.PreviewMouseLeftButtonUp -= OnPointerUp;
            element.MouseLeave -= OnPointerLeave;
            element.LostMouseCapture -= OnPointerLeave;
        }
    }

    private static ScaleTransform EnsureScaleTransform(FrameworkElement element)
    {
        element.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        if (element.RenderTransform is ScaleTransform existing)
        {
            return existing;
        }

        if (element.RenderTransform is TransformGroup group)
        {
            foreach (var child in group.Children)
            {
                if (child is ScaleTransform groupedScale)
                {
                    return groupedScale;
                }
            }

            var added = new ScaleTransform(1.0, 1.0);
            group.Children.Insert(0, added);
            return added;
        }

        var transform = new ScaleTransform(1.0, 1.0);
        if (element.RenderTransform is null || element.RenderTransform == Transform.Identity)
        {
            element.RenderTransform = transform;
        }
        else
        {
            var newGroup = new TransformGroup();
            newGroup.Children.Add(transform);
            newGroup.Children.Add(element.RenderTransform);
            element.RenderTransform = newGroup;
        }

        return transform;
    }

    private static void AnimateScale(FrameworkElement element, double target, double ms, IEasingFunction easing)
    {
        var scale = EnsureScaleTransform(element);
        if (MotionSettings.IsReducedMotion)
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            scale.ScaleX = target;
            scale.ScaleY = target;
            return;
        }

        var animation = new DoubleAnimation(target, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = easing
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation, HandoffBehavior.SnapshotAndReplace);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private static void OnPointerDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement element && element.IsEnabled)
        {
            AnimateScale(element, GetPressScale(element), 80, new QuadraticEase { EasingMode = EasingMode.EaseOut });
        }
    }

    private static void OnPointerUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement element)
        {
            AnimateScale(element, 1.0, 220, new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.28 });
        }
    }

    private static void OnPointerLeave(object sender, EventArgs e)
    {
        if (sender is FrameworkElement element)
        {
            AnimateScale(element, 1.0, 160, new CubicEase { EasingMode = EasingMode.EaseOut });
        }
    }
}
