using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DualSync.App.Animations;

namespace DualSync.App.Controls;

/// <summary>
/// Fluid Apple-inspired slider with glowing active fill, thumb hover expansion,
/// floating value bubble while hovering/dragging, and animated double-click reset.
/// </summary>
public sealed class AnimatedSlider : Slider
{
    public static readonly DependencyProperty DefaultResetValueProperty =
        DependencyProperty.Register(
            nameof(DefaultResetValue),
            typeof(double),
            typeof(AnimatedSlider),
            new PropertyMetadata(double.NaN));

    public static readonly DependencyProperty ValueSuffixProperty =
        DependencyProperty.Register(
            nameof(ValueSuffix),
            typeof(string),
            typeof(AnimatedSlider),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty ValueFormatProperty =
        DependencyProperty.Register(
            nameof(ValueFormat),
            typeof(string),
            typeof(AnimatedSlider),
            new PropertyMetadata("0"));

    private Border? _thumbVisual;
    private Border? _valueBubble;
    private TextBlock? _valueBubbleText;
    private Track? _track;
    private bool _isDragging;

    static AnimatedSlider()
    {
        DefaultStyleKeyProperty.OverrideMetadata(
            typeof(AnimatedSlider),
            new FrameworkPropertyMetadata(typeof(AnimatedSlider)));
    }

    public AnimatedSlider()
    {
        IsMoveToPointEnabled = true;
        Cursor = System.Windows.Input.Cursors.Hand;
        MouseEnter += (_, _) => UpdateInteractionVisuals(hover: true);
        MouseLeave += (_, _) => UpdateInteractionVisuals(hover: false);
        MouseDoubleClick += OnSliderDoubleClick;
    }

    public double DefaultResetValue
    {
        get => (double)GetValue(DefaultResetValueProperty);
        set => SetValue(DefaultResetValueProperty, value);
    }

    public string ValueSuffix
    {
        get => (string)GetValue(ValueSuffixProperty);
        set => SetValue(ValueSuffixProperty, value);
    }

    public string ValueFormat
    {
        get => (string)GetValue(ValueFormatProperty);
        set => SetValue(ValueFormatProperty, value);
    }

    public void SpringToValue(double targetValue)
    {
        var clamped = Math.Clamp(targetValue, Minimum, Maximum);
        // Commit the audio setting once. Only the thumb travels back to the new position.
        var old = Value;
        SetCurrentValue(ValueProperty, clamped);
        if (_track?.Thumb is not { } thumb || Maximum <= Minimum || !MotionSettings.CanAnimate) return;
        var offset = DeviceAnimations.EnsureTranslateTransform(thumb);
        var distance = Math.Max(0, _track.ActualWidth - thumb.ActualWidth);
        var delta = distance * (old - Value) / (Maximum - Minimum) * (IsDirectionReversed ? -1 : 1);
        offset.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(offset.X + delta, 0, TimeSpan.FromMilliseconds(MotionSettings.Reset))
            {
                EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            });
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _track = GetTemplateChild("PART_Track") as Track;
        // The thumb owns a separate template namescope.
        var handle = _track?.Thumb;
        handle?.ApplyTemplate();
        _thumbVisual = handle?.Template?.FindName("PART_ThumbVisual", handle) as Border;
        _valueBubble = GetTemplateChild("PART_ValueBubble") as Border;
        _valueBubbleText = GetTemplateChild("PART_ValueBubbleText") as TextBlock;

        if (_thumbVisual is not null)
        {
            _thumbVisual.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
            if (_thumbVisual.RenderTransform is not ScaleTransform { IsFrozen: false })
            {
                _thumbVisual.RenderTransform = new ScaleTransform(1.0, 1.0);
            }
        }

        if (_track?.Thumb is { } thumb)
        {
            thumb.DragStarted += (_, _) =>
            {
                DeviceAnimations.EnsureTranslateTransform(thumb).BeginAnimation(TranslateTransform.XProperty, null);
                _isDragging = true;
                UpdateInteractionVisuals(hover: true);
            };
            thumb.DragCompleted += (_, _) =>
            {
                _isDragging = false;
                UpdateInteractionVisuals(hover: IsMouseOver);
            };
        }

        UpdateBubbleText();
    }

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        UpdateBubbleText();
    }

    private void OnSliderDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (!double.IsNaN(DefaultResetValue) && IsEnabled)
        {
            SpringToValue(DefaultResetValue);
            e.Handled = true;
        }
    }

    private void UpdateBubbleText()
    {
        if (_valueBubbleText is not null)
        {
            _valueBubbleText.Text = Value.ToString(ValueFormat, CultureInfo.CurrentCulture) + ValueSuffix;
        }
    }

    private void UpdateInteractionVisuals(bool hover)
    {
        var active = (hover || _isDragging) && IsEnabled;
        var scaleTarget = _isDragging ? 1.24 : active ? 1.16 : 1.0;

        if (_thumbVisual?.RenderTransform is ScaleTransform scale)
        {
            if (MotionSettings.IsReducedMotion)
            {
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                scale.ScaleX = scaleTarget;
                scale.ScaleY = scaleTarget;
            }
            else
            {
                var anim = new DoubleAnimation(scaleTarget, TimeSpan.FromMilliseconds(150))
                {
                    EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.25 }
                };
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, anim, HandoffBehavior.SnapshotAndReplace);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, anim, HandoffBehavior.SnapshotAndReplace);
            }
        }

        if (_valueBubble is not null)
        {
            var opacityTarget = _isDragging ? 1.0 : hover && IsEnabled ? 0.92 : 0.0;
            if (MotionSettings.IsReducedMotion)
            {
                _valueBubble.BeginAnimation(OpacityProperty, null);
                _valueBubble.Opacity = opacityTarget;
            }
            else
            {
                _valueBubble.BeginAnimation(
                    OpacityProperty,
                    new DoubleAnimation(opacityTarget, TimeSpan.FromMilliseconds(140))
                    {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    },
                    HandoffBehavior.SnapshotAndReplace);
            }
        }
    }
}
