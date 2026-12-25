using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DualSync.App.Animations;

namespace DualSync.App.Controls;

/// <summary>
/// Apple-inspired animated toggle switch with a 220 ms spring slide and subtle thumb stretch.
/// Inherits from ToggleButton so standard TwoWay IsChecked bindings and keyboard input work naturally.
/// </summary>
public sealed class ToggleSwitch : ToggleButton
{
    private Border? _track;
    private Border? _thumb;
    private Border? _activeFill;
    private TranslateTransform? _thumbTranslate;
    private ScaleTransform? _thumbScale;

    static ToggleSwitch()
    {
        DefaultStyleKeyProperty.OverrideMetadata(
            typeof(ToggleSwitch),
            new FrameworkPropertyMetadata(typeof(ToggleSwitch)));
    }

    public ToggleSwitch()
    {
        Cursor = System.Windows.Input.Cursors.Hand;
        Focusable = true;
        ButtonAnimations.SetEnableTactilePress(this, true);
        Loaded += (_, _) => ApplyVisualState(animate: false);
        Checked += (_, _) => ApplyVisualState(animate: true);
        Unchecked += (_, _) => ApplyVisualState(animate: true);

    }

    protected override void OnClick()
    {
        base.OnClick();
        if (MotionSettings.IsReducedMotion || Parent is not DockPanel row) return;
        if (row.Children.OfType<StackPanel>().FirstOrDefault() is not { } label) return;
        var slide = DeviceAnimations.EnsureTranslateTransform(label);
        slide.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(IsChecked == true ? -3 : 3, 0, TimeSpan.FromMilliseconds(245))
            {
                EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            });
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _track = GetTemplateChild("PART_Track") as Border;
        _activeFill = GetTemplateChild("PART_ActiveFill") as Border;
        _thumb = GetTemplateChild("PART_Thumb") as Border;

        if (_thumb is not null)
        {
            _thumb.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
            _thumbTranslate = new TranslateTransform();
            _thumbScale = new ScaleTransform(1.0, 1.0);
            var group = new TransformGroup();
            group.Children.Add(_thumbScale);
            group.Children.Add(_thumbTranslate);
            _thumb.RenderTransform = group;
        }

        ApplyVisualState(animate: false);
    }

    private void ApplyVisualState(bool animate)
    {
        if (_thumbTranslate is null || _thumbScale is null || _activeFill is null)
        {
            return;
        }

        var isOn = IsChecked == true;
        var targetX = isOn ? 20.0 : 0.0;
        var targetOpacity = isOn ? 1.0 : 0.0;

        if (!animate || MotionSettings.IsReducedMotion)
        {
            _thumbTranslate.BeginAnimation(TranslateTransform.XProperty, null);
            _thumbScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _activeFill.BeginAnimation(OpacityProperty, null);
            _thumbTranslate.X = targetX;
            _thumbScale.ScaleX = 1.0;
            _activeFill.Opacity = targetOpacity;
            return;
        }

        var duration = TimeSpan.FromMilliseconds(220);
        var spring = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.25 };

        _thumbTranslate.BeginAnimation(
            TranslateTransform.XProperty,
            new DoubleAnimation(targetX, duration) { EasingFunction = spring },
            HandoffBehavior.SnapshotAndReplace);

        _activeFill.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(targetOpacity, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            },
            HandoffBehavior.SnapshotAndReplace);

        // Subtle Apple Control Center squash-and-stretch during the slide.
        var stretch = new DoubleAnimationUsingKeyFrames();
        stretch.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        stretch.KeyFrames.Add(new EasingDoubleKeyFrame(1.18, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(75)),
            new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        stretch.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(220)),
            new CubicEase { EasingMode = EasingMode.EaseOut }));
        _thumbScale.BeginAnimation(ScaleTransform.ScaleXProperty, stretch, HandoffBehavior.SnapshotAndReplace);

        if (_track is not null)
        {
            _track.InvalidateVisual();
        }
    }
}
