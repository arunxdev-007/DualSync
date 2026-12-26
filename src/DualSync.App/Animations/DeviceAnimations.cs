using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace DualSync.App.Animations;

/// <summary>
/// Provides staggered card entrances, self-drawing checkmark animations,
/// Bluetooth discovery ring pulses, and smooth numeric transitions.
/// </summary>
public static class DeviceAnimations
{
    public static readonly DependencyProperty StaggerIndexProperty =
        DependencyProperty.RegisterAttached(
            "StaggerIndex",
            typeof(int),
            typeof(DeviceAnimations),
            new PropertyMetadata(-1));

    public static readonly DependencyProperty AnimateOnLoadProperty =
        DependencyProperty.RegisterAttached(
            "AnimateOnLoad",
            typeof(bool),
            typeof(DeviceAnimations),
            new PropertyMetadata(false, OnAnimateOnLoadChanged));

    public static readonly DependencyProperty AnimatedNumberProperty =
        DependencyProperty.RegisterAttached(
            "AnimatedNumber",
            typeof(double),
            typeof(DeviceAnimations),
            new PropertyMetadata(double.NaN, OnAnimatedNumberChanged));

    public static readonly DependencyProperty AnimatedNumberFormatProperty =
        DependencyProperty.RegisterAttached(
            "AnimatedNumberFormat",
            typeof(string),
            typeof(DeviceAnimations),
            new PropertyMetadata("0"));

    private static readonly DependencyProperty DisplayedNumberProperty =
        DependencyProperty.RegisterAttached(
            "DisplayedNumber",
            typeof(double),
            typeof(DeviceAnimations),
            new PropertyMetadata(0.0, OnDisplayedNumberChanged));

    public static int GetStaggerIndex(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (int)element.GetValue(StaggerIndexProperty);
    }

    public static void SetStaggerIndex(DependencyObject element, int value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(StaggerIndexProperty, value);
    }

    public static bool GetAnimateOnLoad(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (bool)element.GetValue(AnimateOnLoadProperty);
    }

    public static void SetAnimateOnLoad(DependencyObject element, bool value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(AnimateOnLoadProperty, value);
    }

    public static double GetAnimatedNumber(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (double)element.GetValue(AnimatedNumberProperty);
    }

    public static void SetAnimatedNumber(DependencyObject element, double value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(AnimatedNumberProperty, value);
    }

    public static string GetAnimatedNumberFormat(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (string)element.GetValue(AnimatedNumberFormatProperty);
    }

    public static void SetAnimatedNumberFormat(DependencyObject element, string value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(AnimatedNumberFormatProperty, value);
    }

    public static void AnimateCardEntrance(FrameworkElement element, int index = 0, double baseDelayMs = 0)
    {
        ArgumentNullException.ThrowIfNull(element);
        var translate = EnsureTranslateTransform(element);

        if (!MotionSettings.CanAnimate)
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            translate.BeginAnimation(TranslateTransform.YProperty, null);
            element.Opacity = 1.0;
            translate.Y = 0.0;
            return;
        }

        var clampedIndex = Math.Clamp(index, 0, 5);
        var delay = TimeSpan.FromMilliseconds(baseDelayMs + clampedIndex * 12);
        var duration = TimeSpan.FromMilliseconds(MotionSettings.Navigate);
        var ease = new QuarticEase { EasingMode = EasingMode.EaseOut };

        // Keep the resting values correct if navigation replaces a running entrance.
        element.Opacity = 1.0;
        translate.Y = 0.0;
        DoubleAnimationUsingKeyFrames Entrance(double from, double to)
        {
            var animation = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, TimeSpan.Zero));
            animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, delay));
            animation.KeyFrames.Add(new EasingDoubleKeyFrame(to, delay + duration, ease));
            return animation;
        }
        var fade = Entrance(0, 1);
        var slide = Entrance(6, 0);

        element.BeginAnimation(UIElement.OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
        translate.BeginAnimation(TranslateTransform.YProperty, slide, HandoffBehavior.SnapshotAndReplace);
    }

    public static void AnimateStaggeredChildren(System.Windows.Controls.Panel panel, double baseDelayMs = 40)
    {
        ArgumentNullException.ThrowIfNull(panel);
        var index = 0;
        foreach (UIElement child in panel.Children)
        {
            if (child is FrameworkElement element && element.Visibility == Visibility.Visible)
            {
                AnimateCardEntrance(element, index++, baseDelayMs);
            }
        }
    }

    public static void AnimateCheckmarkDraw(Shape path, bool isChecked)
    {
        ArgumentNullException.ThrowIfNull(path);
        const double pathLength = 22.0;

        if (path.StrokeDashArray.Count == 0)
        {
            path.StrokeDashArray = [pathLength, pathLength];
        }

        if (!MotionSettings.CanAnimate)
        {
            path.BeginAnimation(Shape.StrokeDashOffsetProperty, null);
            path.StrokeDashOffset = isChecked ? 0.0 : pathLength;
            path.Opacity = isChecked ? 1.0 : 0.0;
            return;
        }

        var duration = TimeSpan.FromMilliseconds(isChecked ? MotionSettings.Switch : MotionSettings.Hover);
        var dashAnim = new DoubleAnimation(isChecked ? 0.0 : pathLength, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var opacityAnim = new DoubleAnimation(isChecked ? 1.0 : 0.0, TimeSpan.FromMilliseconds(isChecked ? 140 : 100));
        path.BeginAnimation(Shape.StrokeDashOffsetProperty, dashAnim, HandoffBehavior.SnapshotAndReplace);
        path.BeginAnimation(UIElement.OpacityProperty, opacityAnim, HandoffBehavior.SnapshotAndReplace);
    }

    public static void PlayConfirmationPulse(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (!MotionSettings.CanAnimate)
        {
            return;
        }

        element.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        var scale = EnsureScaleTransform(element);
        var pulse = new DoubleAnimationUsingKeyFrames();
        pulse.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        pulse.KeyFrames.Add(new EasingDoubleKeyFrame(1.03, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110)),
            new CubicEase { EasingMode = EasingMode.EaseOut }));
        pulse.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(320)),
            new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.25 }));

        scale.BeginAnimation(ScaleTransform.ScaleXProperty, pulse, HandoffBehavior.SnapshotAndReplace);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse, HandoffBehavior.SnapshotAndReplace);
    }

    public static void PlayDiscoveryRing(FrameworkElement ringElement, int delayMs = 0)
    {
        ArgumentNullException.ThrowIfNull(ringElement);
        if (!MotionSettings.CanAnimate)
        {
            ringElement.Opacity = 0.0;
            return;
        }

        ringElement.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        var scale = EnsureScaleTransform(ringElement);

        var expand = new DoubleAnimation(0.9, 1.6, TimeSpan.FromMilliseconds(460))
        {
            BeginTime = TimeSpan.FromMilliseconds(delayMs),
            EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
        };
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.BeginTime = TimeSpan.FromMilliseconds(delayMs);
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0.7, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(160))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(460))));

        scale.BeginAnimation(ScaleTransform.ScaleXProperty, expand, HandoffBehavior.SnapshotAndReplace);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, expand, HandoffBehavior.SnapshotAndReplace);
        ringElement.BeginAnimation(UIElement.OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }

    private static void OnAnimateOnLoadChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
        {
            return;
        }

        if (e.NewValue is true)
        {
            element.Loaded += OnElementLoaded;
        }
        else
        {
            element.Loaded -= OnElementLoaded;
        }
    }

    private static void OnElementLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element)
        {
            var index = GetStaggerIndex(element);
            if (index < 0 && System.Windows.Controls.ItemsControl.ContainerFromElement(null, element)
                is FrameworkElement container &&
                System.Windows.Controls.ItemsControl.ItemsControlFromItemContainer(container) is { } items)
            {
                index = items.ItemContainerGenerator.IndexFromContainer(container);
            }
            AnimateCardEntrance(element, Math.Max(0, index));
        }
    }

    private static void OnAnimatedNumberChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock textBlock || e.NewValue is not double newValue || double.IsNaN(newValue))
        {
            return;
        }

        var oldValue = (double)textBlock.GetValue(DisplayedNumberProperty);
        if (!MotionSettings.CanAnimate || Math.Abs(newValue - oldValue) < 0.01)
        {
            textBlock.BeginAnimation(DisplayedNumberProperty, null);
            textBlock.SetValue(DisplayedNumberProperty, newValue);
            UpdateFormattedText(textBlock, newValue);
            return;
        }

        // Keep fast small drags crisp, animate larger jumps (presets / resets) smoothly.
        var durationMs = Math.Abs(newValue - oldValue) >= 20 ? 220 : 90;
        var anim = new DoubleAnimation(oldValue, newValue, TimeSpan.FromMilliseconds(durationMs))
        {
            EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
        };
        textBlock.BeginAnimation(DisplayedNumberProperty, anim, HandoffBehavior.SnapshotAndReplace);
    }

    private static void OnDisplayedNumberChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TextBlock textBlock && e.NewValue is double val)
        {
            UpdateFormattedText(textBlock, val);
        }
    }

    private static void UpdateFormattedText(TextBlock textBlock, double value)
    {
        var format = GetAnimatedNumberFormat(textBlock);
        textBlock.Text = value.ToString(format, CultureInfo.CurrentCulture);
    }

    internal static TranslateTransform EnsureTranslateTransform(FrameworkElement element)
    {
        if (element.RenderTransform is TranslateTransform existing)
        {
            return existing;
        }

        if (element.RenderTransform is TransformGroup group)
        {
            foreach (var child in group.Children)
            {
                if (child is TranslateTransform grouped)
                {
                    return grouped;
                }
            }

            var added = new TranslateTransform();
            group.Children.Add(added);
            return added;
        }

        var translate = new TranslateTransform();
        if (element.RenderTransform is null || element.RenderTransform == Transform.Identity)
        {
            element.RenderTransform = translate;
        }
        else
        {
            var newGroup = new TransformGroup();
            newGroup.Children.Add(element.RenderTransform);
            newGroup.Children.Add(translate);
            element.RenderTransform = newGroup;
        }

        return translate;
    }

    internal static ScaleTransform EnsureScaleTransform(FrameworkElement element)
    {
        if (element.RenderTransform is ScaleTransform existing)
        {
            return existing;
        }

        if (element.RenderTransform is TransformGroup group)
        {
            foreach (var child in group.Children)
            {
                if (child is ScaleTransform grouped)
                {
                    return grouped;
                }
            }

            var added = new ScaleTransform(1.0, 1.0);
            group.Children.Insert(0, added);
            return added;
        }

        var scale = new ScaleTransform(1.0, 1.0);
        if (element.RenderTransform is null || element.RenderTransform == Transform.Identity)
        {
            element.RenderTransform = scale;
        }
        else
        {
            var newGroup = new TransformGroup();
            newGroup.Children.Add(scale);
            newGroup.Children.Add(element.RenderTransform);
            element.RenderTransform = newGroup;
        }

        return scale;
    }
}
