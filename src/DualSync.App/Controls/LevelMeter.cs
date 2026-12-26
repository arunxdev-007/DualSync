using System.Windows;
using System.Windows.Media;
using DualSync.App.Animations;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace DualSync.App.Controls;

/// <summary>
/// Real-time audio level meter with natural exponential decay and floating peak-hold tick.
/// Shows zero activity when input is silent or muted.
/// </summary>
public sealed class LevelMeter : FrameworkElement
{
    public static readonly DependencyProperty LevelProperty =
        DependencyProperty.Register(
            nameof(Level),
            typeof(double),
            typeof(LevelMeter),
            new FrameworkPropertyMetadata(0.0, OnLevelChanged));

    public static readonly DependencyProperty IsMutedProperty =
        DependencyProperty.Register(
            nameof(IsMuted),
            typeof(bool),
            typeof(LevelMeter),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsActiveProperty =
        DependencyProperty.Register(
            nameof(IsActive),
            typeof(bool),
            typeof(LevelMeter),
            new FrameworkPropertyMetadata(false, OnActiveChanged));

    public static readonly DependencyProperty BarHeightProperty =
        DependencyProperty.Register(
            nameof(BarHeight),
            typeof(double),
            typeof(LevelMeter),
            new FrameworkPropertyMetadata(6.0, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    private double _smoothedLevel;
    private double _peakHold;
    private double _peakHoldAge;
    private bool _renderingHooked;
    private long _lastTicks;
    private Func<double>? _levelProvider;
    private LinearGradientBrush? _fillBrush;
    private Brush? _trackBrush;
    private Pen? _peakPen;

    public LevelMeter()
    {
        Height = 6;
        MinWidth = 40;
        Loaded += (_, _) =>
        {
            MotionSettings.Changed += OnPolicyChanged;
            ThemeManager.ThemeChanged += OnThemeChanged;
            RebuildBrushes();
            EnsureRenderLoop();
        };
        Unloaded += (_, _) =>
        {
            MotionSettings.Changed -= OnPolicyChanged;
            ThemeManager.ThemeChanged -= OnThemeChanged;
            StopRenderLoop();
        };
        IsVisibleChanged += (_, _) => OnPolicyChanged(this, EventArgs.Empty);
    }

    private void OnPolicyChanged(object? sender, EventArgs e)
    {
        if (MotionSettings.IsWindowActive && IsVisible) EnsureRenderLoop();
        else StopRenderLoop();
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        RebuildBrushes();
        InvalidateVisual();
    }

    public double Level
    {
        get => (double)GetValue(LevelProperty);
        set => SetValue(LevelProperty, value);
    }

    public bool IsMuted
    {
        get => (bool)GetValue(IsMutedProperty);
        set => SetValue(IsMutedProperty, value);
    }

    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    public double BarHeight
    {
        get => (double)GetValue(BarHeightProperty);
        set => SetValue(BarHeightProperty, value);
    }

    public void AttachLevelProvider(Func<double>? provider)
    {
        _levelProvider = provider;
        EnsureRenderLoop();
    }

    private void RebuildBrushes()
    {
        var palette = ThemeManager.CurrentPalette;
        var gradient = new LinearGradientBrush(
            palette.Primary,
            palette.SecondaryLight,
            new Point(0, 0.5),
            new Point(1, 0.5));
        gradient.Freeze();
        _fillBrush = gradient;

        var track = new SolidColorBrush(Color.FromRgb(0xDE, 0xE1, 0xE6));
        track.Freeze();
        _trackBrush = track;

        var peakBrush = new SolidColorBrush(Color.FromRgb(0x44, 0x49, 0x53));
        peakBrush.Freeze();
        _peakPen = new Pen(peakBrush, 1.5);
        _peakPen.Freeze();
    }

    private static void OnLevelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is LevelMeter meter)
        {
            meter.EnsureRenderLoop();
        }
    }

    private static void OnActiveChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is LevelMeter meter)
        {
            meter.EnsureRenderLoop();
            meter.InvalidateVisual();
        }
    }

    private void EnsureRenderLoop()
    {
        if (_renderingHooked || !IsLoaded || !IsVisible || !MotionSettings.IsWindowActive)
        {
            return;
        }

        if (!IsActive && _smoothedLevel < 0.002 && _peakHold < 0.002 && Level < 0.002)
        {
            return;
        }

        _lastTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += OnRenderFrame;
        _renderingHooked = true;
    }

    private void StopRenderLoop()
    {
        if (!_renderingHooked)
        {
            return;
        }

        CompositionTarget.Rendering -= OnRenderFrame;
        _renderingHooked = false;
    }

    private void OnRenderFrame(object? sender, EventArgs e)
    {
        if (!IsVisible || !MotionSettings.IsWindowActive)
        {
            StopRenderLoop();
            return;
        }

        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        var dt = Math.Clamp((now - _lastTicks) / (double)System.Diagnostics.Stopwatch.Frequency, 0.001, 0.08);
        // Keep the measured level readable without continuous motion.
        if (MotionSettings.IsReducedMotion && now - _lastTicks < System.Diagnostics.Stopwatch.Frequency / 5) return;
        _lastTicks = now;

        var raw = IsMuted || !IsActive
            ? 0.0
            : Math.Clamp(_levelProvider?.Invoke() ?? Level, 0.0, 1.0);

        // Fast attack, natural exponential decay during silence.
        if (raw < 0.002 && _smoothedLevel == 0 && _peakHold == 0)
        {
            if (!IsActive) StopRenderLoop();
            return;
        }
        if (raw >= _smoothedLevel)
        {
            var attack = Math.Min(1.0, dt * 28.0);
            _smoothedLevel += (raw - _smoothedLevel) * attack;
        }
        else
        {
            var decay = Math.Exp(-dt * 6.5);
            _smoothedLevel *= decay;
        }

        if (_smoothedLevel >= _peakHold)
        {
            _peakHold = _smoothedLevel;
            _peakHoldAge = 0.0;
        }
        else
        {
            _peakHoldAge += dt;
            if (_peakHoldAge > 0.45)
            {
                _peakHold *= Math.Exp(-dt * 2.8);
            }
        }

        if (_smoothedLevel < 0.002) _smoothedLevel = 0.0;
        if (_peakHold < 0.002) _peakHold = 0.0;

        InvalidateVisual();

        if (!IsActive && _smoothedLevel == 0.0 && _peakHold == 0.0)
        {
            StopRenderLoop();
        }
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var dc = drawingContext;
        var w = ActualWidth;
        var h = Math.Min(ActualHeight > 0 ? ActualHeight : BarHeight, BarHeight);
        if (w <= 2 || h <= 1)
        {
            return;
        }

        if (_trackBrush is null || _fillBrush is null || _peakPen is null)
        {
            RebuildBrushes();
        }

        var y = (ActualHeight - h) * 0.5;
        var radius = h * 0.5;
        var trackRect = new Rect(0, y, w, h);
        dc.DrawRoundedRectangle(_trackBrush, null, trackRect, radius, radius);

        if (_smoothedLevel > 0.003)
        {
            var fillWidth = Math.Max(h, w * _smoothedLevel);
            var fillRect = new Rect(0, y, Math.Min(w, fillWidth), h);
            if (IsMuted)
            {
                var mutedBrush = new SolidColorBrush(Color.FromArgb(0x45, 0x94, 0xA3, 0xB8));
                dc.DrawRoundedRectangle(mutedBrush, null, fillRect, radius, radius);
            }
            else
            {
                dc.DrawRoundedRectangle(_fillBrush, null, fillRect, radius, radius);
            }
        }

        if (_peakHold > 0.02 && !IsMuted)
        {
            var px = Math.Clamp(w * _peakHold, 1.0, w - 1.0);
            dc.DrawLine(_peakPen, new Point(px, y - 1), new Point(px, y + h + 1));
        }
    }
}
