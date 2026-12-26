using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using DualSync.App.Animations;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace DualSync.App.Controls;

/// <summary>
/// Smooth mirror-symmetric real-time waveform visualizer driven exclusively by actual
/// engine InputPeak samples. Decays naturally to a serene flat baseline during silence
/// and unsubscribes from CompositionTarget.Rendering when idle or minimized.
/// </summary>
public sealed class AudioVisualizer : FrameworkElement
{
    private const int BarCount = 44;

    public static readonly DependencyProperty IsRoutingActiveProperty =
        DependencyProperty.Register(
            nameof(IsRoutingActive),
            typeof(bool),
            typeof(AudioVisualizer),
            new FrameworkPropertyMetadata(false, OnRoutingActiveChanged));

    public static readonly DependencyProperty FallbackPeakProperty =
        DependencyProperty.Register(
            nameof(FallbackPeak),
            typeof(double),
            typeof(AudioVisualizer),
            new FrameworkPropertyMetadata(0.0, OnPeakChanged));

    private readonly double[] _history = new double[BarCount];
    private readonly double[] _peakDots = new double[BarCount];
    private Func<float>? _peakProvider;
    private bool _renderingHooked;
    private long _lastTicks;
    private double _sampleAccumulator;
    private double _smoothedPeak;
    private Brush? _barBrush;
    private Brush? _idleBarBrush;
    private Brush? _peakDotBrush;
    private Pen? _baselinePen;

    public AudioVisualizer()
    {
        MinHeight = 46;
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

    public bool IsRoutingActive
    {
        get => (bool)GetValue(IsRoutingActiveProperty);
        set => SetValue(IsRoutingActiveProperty, value);
    }

    public double FallbackPeak
    {
        get => (double)GetValue(FallbackPeakProperty);
        set => SetValue(FallbackPeakProperty, value);
    }

    public void AttachPeakProvider(Func<float>? provider)
    {
        _peakProvider = provider;
        EnsureRenderLoop();
    }

    private void RebuildBrushes()
    {
        var palette = ThemeManager.CurrentPalette;
        var brush = new LinearGradientBrush(
            palette.PrimaryLight,
            palette.SecondaryLight,
            new Point(0, 0.5),
            new Point(1, 0.5));
        brush.Freeze();
        _barBrush = brush;

        var idle = new SolidColorBrush(Color.FromRgb(0xDE, 0xE1, 0xE6));
        idle.Freeze();
        _idleBarBrush = idle;

        var dot = new SolidColorBrush(Color.FromArgb(0x99, 0xF4, 0xF6, 0xFB));
        dot.Freeze();
        _peakDotBrush = dot;

        var lineBrush = new SolidColorBrush(Color.FromArgb(0x20, palette.PrimaryLight.R, palette.PrimaryLight.G, palette.PrimaryLight.B));
        lineBrush.Freeze();
        _baselinePen = new Pen(lineBrush, 1.0);
        _baselinePen.Freeze();
    }

    private static void OnRoutingActiveChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AudioVisualizer visualizer)
        {
            visualizer.EnsureRenderLoop();
            visualizer.InvalidateVisual();
        }
    }

    private static void OnPeakChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AudioVisualizer visualizer)
        {
            visualizer.EnsureRenderLoop();
        }
    }

    private void EnsureRenderLoop()
    {
        if (_renderingHooked || !IsLoaded || !IsVisible || !MotionSettings.IsWindowActive)
        {
            return;
        }

        if (!IsRoutingActive && !HasResidualEnergy())
        {
            return;
        }

        _lastTicks = Stopwatch.GetTimestamp();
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

    private bool HasResidualEnergy()
    {
        if (_smoothedPeak > 0.002) return true;
        for (var i = 0; i < BarCount; i++)
        {
            if (_history[i] > 0.002 || _peakDots[i] > 0.002)
            {
                return true;
            }
        }

        return false;
    }

    private void OnRenderFrame(object? sender, EventArgs e)
    {
        if (!IsVisible || !MotionSettings.IsWindowActive)
        {
            StopRenderLoop();
            return;
        }

        var now = Stopwatch.GetTimestamp();
        var dt = Math.Clamp((now - _lastTicks) / (double)Stopwatch.Frequency, 0.001, 0.08);
        // Keep the measured level readable without continuous motion.
        if (MotionSettings.IsReducedMotion && now - _lastTicks < System.Diagnostics.Stopwatch.Frequency / 5) return;
        _lastTicks = now;

        var raw = IsRoutingActive
            ? Math.Clamp(_peakProvider?.Invoke() ?? (float)FallbackPeak, 0f, 1f)
            : 0.0;

        if (IsRoutingActive && raw < 0.002 && !HasResidualEnergy()) return;

        // Smooth envelope — fast attack, natural decay during silence.
        if (raw >= _smoothedPeak)
        {
            _smoothedPeak += (raw - _smoothedPeak) * Math.Min(1.0, dt * 30.0);
        }
        else
        {
            _smoothedPeak *= Math.Exp(-dt * 8.0);
        }

        if (_smoothedPeak < 0.002)
        {
            _smoothedPeak = 0.0;
        }

        if (MotionSettings.IsReducedMotion)
        {
            Array.Fill(_history, _smoothedPeak);
            if (!IsRoutingActive && _smoothedPeak == 0) StopRenderLoop();
            Array.Clear(_peakDots);
            InvalidateVisual();
            return;
        }

        // Shift real peak history across the symmetric ribbon every ~32 ms.
        _sampleAccumulator += dt;
        const double stepInterval = 0.032;
        if (_sampleAccumulator >= stepInterval)
        {
            _sampleAccumulator -= stepInterval;
            var center = BarCount / 2;
            for (var i = 0; i < center - 1; i++)
            {
                _history[i] = _history[i + 1] * 0.94;
                _peakDots[i] = Math.Max(_history[i], _peakDots[i + 1] * 0.96);
            }

            for (var i = BarCount - 1; i > center; i--)
            {
                _history[i] = _history[i - 1] * 0.94;
                _peakDots[i] = Math.Max(_history[i], _peakDots[i - 1] * 0.96);
            }

            // Use perceptual gamma so quiet real audio still reads clearly without inventing silence motion.
            var perceptual = _smoothedPeak > 0.003 ? Math.Pow(_smoothedPeak, 0.68) : 0.0;
            _history[center - 1] = perceptual;
            _history[center] = perceptual;
            _peakDots[center - 1] = Math.Max(perceptual, _peakDots[center - 1] * 0.94);
            _peakDots[center] = Math.Max(perceptual, _peakDots[center] * 0.94);
        }

        // Continuous decay for crisp smoothness between shifts.
        var barDecay = Math.Exp(-dt * 2.4);
        for (var i = 0; i < BarCount; i++)
        {
            if (_smoothedPeak == 0.0)
            {
                _history[i] *= barDecay;
                _peakDots[i] *= barDecay * 0.99;
            }
            if (_history[i] < 0.002) _history[i] = 0.0;
            if (_peakDots[i] < 0.002) _peakDots[i] = 0.0;
        }

        InvalidateVisual();

        if (!IsRoutingActive && !HasResidualEnergy())
        {
            StopRenderLoop();
        }
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var dc = drawingContext;
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 10 || h <= 6)
        {
            return;
        }

        if (_barBrush is null || _idleBarBrush is null || _peakDotBrush is null || _baselinePen is null)
        {
            RebuildBrushes();
        }

        var midY = h * 0.5;
        dc.DrawLine(_baselinePen, new Point(0, midY), new Point(w, midY));

        var gap = Math.Max(2.5, w / (BarCount * 2.8));
        var barWidth = Math.Max(2.0, (w - gap * (BarCount - 1)) / BarCount);
        var maxHalfHeight = (h * 0.5) - 4.0;

        for (var i = 0; i < BarCount; i++)
        {
            // Subtle edge taper so the waveform feels like a balanced studio capsule.
            var norm = (i / (double)(BarCount - 1)) * 2.0 - 1.0;
            var window = 0.35 + 0.65 * Math.Cos(norm * Math.PI * 0.5);
            var amp = _history[i] * window;
            var x = i * (barWidth + gap);

            if (amp <= 0.003)
            {
                var idleRect = new Rect(x, midY - 1.5, barWidth, 3.0);
                dc.DrawRoundedRectangle(_idleBarBrush, null, idleRect, 1.5, 1.5);
                continue;
            }

            var halfH = Math.Max(2.0, amp * maxHalfHeight);
            var rect = new Rect(x, midY - halfH, barWidth, halfH * 2.0);
            var radius = Math.Min(barWidth * 0.5, 2.5);
            dc.DrawRoundedRectangle(_barBrush, null, rect, radius, radius);

            var peakAmp = _peakDots[i] * window;
            if (peakAmp > amp + 0.06)
            {
                var py = midY - (peakAmp * maxHalfHeight) - 2.0;
                dc.DrawEllipse(_peakDotBrush, null, new Point(x + barWidth * 0.5, py), 1.3, 1.3);
            }
        }
    }
}
