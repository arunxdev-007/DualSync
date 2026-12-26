using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using Button = System.Windows.Controls.Button;
using Size = System.Windows.Size;
using System.Windows.Media;
using DualSync.App.Animations;
using DualSync.Audio;
using Color = System.Windows.Media.Color;
using FlowDirection = System.Windows.FlowDirection;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace DualSync.App.Controls;

public enum DiagramNodeKind
{
    SystemAudio,
    Hub,
    PrimaryOutput,
    AdditionalOutput
}

public sealed record DiagramOutputNode(
    string EndpointId,
    string Name,
    AudioOutputWorkerState State,
    bool IsSelectedPreview,
    bool IsMuted,
    double Volume,
    double DelayMs,
    bool IsBluetooth);

public sealed class DiagramNodeClickedEventArgs(DiagramNodeKind kind, string? endpointId) : EventArgs
{
    public DiagramNodeKind Kind { get; } = kind;

    public string? EndpointId { get; } = endpointId;
}

/// <summary>Visualizes the route, using the input peak as an activity hint, never as a latency measurement.</summary>
public sealed class ConnectionDiagram : System.Windows.Controls.Panel
{
    private const double RevealDuration = 1.04;
    private const double Silence = 0.006;
    private readonly Dictionary<string, Button> _targets = new(StringComparer.Ordinal);
    private readonly Dictionary<(Point, Point), StreamGeometry> _cables = [];
    private readonly List<Wave> _waves = [];
    private readonly Dictionary<string, double> _arrivals = new(StringComparer.Ordinal);
    private readonly Dictionary<(string, double, double, Color, double), FormattedText> _labels = [];
    private static readonly Typeface Title = new(new System.Windows.Media.FontFamily("Segoe UI Variable Display, Segoe UI"),
        FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface Caption = new("Segoe UI Variable Text, Segoe UI");
    private static readonly Color White = Color.FromRgb(241, 243, 247);
    private static readonly Color Quiet = Color.FromRgb(163, 171, 186);
    private static readonly Color Red = Color.FromRgb(255, 129, 147);
    private static readonly Color Amber = Color.FromRgb(246, 192, 102);
    private static readonly DashStyle Dashes = new([2, 5], 0);
    private static readonly Geometry WindowsMark = Geometry.Parse("M 2,2 H 11 V 11 H 2 Z M 13,2 H 22 V 11 H 13 Z M 2,13 H 11 V 22 H 2 Z M 13,13 H 22 V 22 H 13 Z");
    private Func<float>? _peakProvider;
    private string _primaryName = "No default output";
    private bool _primaryIsBluetooth;
    private AudioRoutingState _routingState;
    private IReadOnlyList<DiagramOutputNode> _outputs = [];
    private readonly Dictionary<string, double> _nodeY = new(StringComparer.Ordinal);
    private double _shift = 1;
    private double _level, _time, _nextPulse, _entrance = RevealDuration, _focus;
    private string? _hoveredNodeId;
    private bool _renderingHooked;
    private long _lastTicks;

    public ConnectionDiagram()
    {
        ClipToBounds = true;
        Loaded += (_, _) =>
        {
            MotionSettings.Changed += OnPolicyChanged;
            ThemeManager.ThemeChanged += OnPolicyChanged;
            EnsureRenderLoop();
        };
        Unloaded += (_, _) =>
        {
            MotionSettings.Changed -= OnPolicyChanged;
            ThemeManager.ThemeChanged -= OnPolicyChanged;
            StopRenderLoop();
        };
        IsVisibleChanged += OnPolicyChangedForVisibility;
        RefreshTargets();
    }

    public event EventHandler<DiagramNodeClickedEventArgs>? NodeClicked;

    private void OnPolicyChangedForVisibility(object sender, DependencyPropertyChangedEventArgs e) =>
        OnPolicyChanged(sender, EventArgs.Empty);

    private void OnPolicyChanged(object? sender, EventArgs e)
    {
        if (!IsVisible || !MotionSettings.IsWindowActive || MotionSettings.IsReducedMotion)
        {
            StopRenderLoop();
            _entrance = RevealDuration;
            _waves.Clear();
            _arrivals.Clear();
            _shift = 1;
            Cursor = null;
            _level = 0;
            _focus = 0;
            _hoveredNodeId = null;
        }
        InvalidateVisual();
        EnsureRenderLoop();
    }

    public void AttachPeakProvider(Func<float>? provider) => _peakProvider = provider;

    public void UpdateTopology(AudioRoutingState routingState, string primaryName, bool primaryIsBluetooth,
        IReadOnlyList<DiagramOutputNode> outputs)
    {
        ArgumentNullException.ThrowIfNull(outputs);
        var changed = _routingState != routingState || _primaryName != primaryName;
        if (changed)
        {
            _level = 0;
            _waves.Clear();
            _nextPulse = _time;
        }
        if (changed || !_outputs.SequenceEqual(outputs) || primaryIsBluetooth != _primaryIsBluetooth)
        {
            if (_outputs.Count != outputs.Count && !MotionSettings.IsReducedMotion && IsVisible)
                _shift = 0;
            foreach (var output in outputs)
            {
                var previous = _outputs.FirstOrDefault(o => o.EndpointId == output.EndpointId);
                if (previous is null || previous.State != output.State)
                    _arrivals[output.EndpointId] = _time;
            }
            foreach (var old in _outputs)
                if (!outputs.Any(o => o.EndpointId == old.EndpointId))
                {
                    _arrivals.Remove(old.EndpointId);
                    _nodeY.Remove(old.EndpointId);
                }
            _routingState = routingState;
            _primaryName = primaryName;
            _primaryIsBluetooth = primaryIsBluetooth;
            _outputs = outputs;
            RefreshTargets();
            MinHeight = Math.Max(210, 72 * (outputs.Count + 1));
            InvalidateVisual();
        }
        // Status updates wake the renderer after long periods of silence.
        EnsureRenderLoop();
    }

    public void TriggerEntrance()
    {
        _shift = 1;
        _entrance = MotionSettings.IsReducedMotion ? RevealDuration : 0;
        _waves.Clear();
        _arrivals.Clear();
        _level = 0;
        _nextPulse = _time;
        InvalidateVisual();
        EnsureRenderLoop();
    }

    private double ReadLevel()
    {
        if (_routingState != AudioRoutingState.Running) return 0;
        var value = _peakProvider?.Invoke() ?? 0;
        return float.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
    }

    private bool Moving => _shift < 1 || _entrance < RevealDuration || _waves.Count > 0 || _level > Silence ||
        _arrivals.Count > 0 || (_hoveredNodeId is null ? _focus > 0 : _focus < 1) ||
        _routingState is AudioRoutingState.Starting or AudioRoutingState.Recovering;

    private void EnsureRenderLoop()
    {
        if (_renderingHooked || !IsLoaded || !IsVisible || !MotionSettings.IsWindowActive ||
            MotionSettings.IsReducedMotion || (!Moving && ReadLevel() <= Silence)) return;
        _lastTicks = Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += OnRenderFrame;
        _renderingHooked = true;
    }

    private void StopRenderLoop()
    {
        if (!_renderingHooked) return;
        CompositionTarget.Rendering -= OnRenderFrame;
        _renderingHooked = false;
    }

    private void OnRenderFrame(object? sender, EventArgs e)
    {
        var now = Stopwatch.GetTimestamp();
        var dt = Math.Min(0.08, (now - _lastTicks) / (double)Stopwatch.Frequency);
        if (dt < 1d / 165) return;
        _lastTicks = now;
        Advance(dt);
    }

    internal int PulseCount => _waves.Count;
    internal bool HasFrameSubscription => _renderingHooked;

    internal void Advance(double dt)
    {
        _time += dt;
        if (_shift < 1) InvalidateArrange();
        _shift = Math.Min(1, _shift + dt / 0.22);
        _entrance = Math.Min(RevealDuration, _entrance + dt * 1.65);
        _focus = Math.Clamp(_focus + (_hoveredNodeId is null ? -7 : 7) * dt, 0, 1);
        foreach (var entry in _arrivals)
            if (_time - entry.Value > 0.6) _arrivals.Remove(entry.Key);
        var peak = ReadLevel();
        _level += (peak - _level) * (1 - Math.Exp(-dt * (peak > _level ? 32 : 8)));
        if (peak > Silence && _time >= _nextPulse && _entrance > 0.48)
        {
            _waves.Add(new Wave(_time, Math.Sqrt(peak)));
            _nextPulse = _time + 0.38 - Math.Sqrt(peak) * 0.19;
        }
        while (_waves.Count > 0 && _time - _waves[0].Started > 1.24) _waves.RemoveAt(0);
        InvalidateVisual();
        if (!Moving)
        {
            _level = 0;
            StopRenderLoop();
        }
    }

    private static double Ease(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 300 || h < 130) return;
        var accent = ThemeManager.CurrentPalette.PrimaryLight;
        var running = _routingState == AudioRoutingState.Running;
        var busy = _routingState is AudioRoutingState.Starting or AudioRoutingState.Recovering;
        var tint = busy ? Amber : _routingState == AudioRoutingState.Faulted ? Red : accent;
        var input = new Point(w * 0.13, h * 0.46);
        var hub = new Point(w * 0.42, input.Y);
        var endX = w * 0.71;
        var r = Math.Clamp(w * 0.046, 32, 51);
        var total = Math.Max(_outputs.Count + 1, 2);
        var step = Math.Min(123, (h - 72) / (total - 1));
        var firstY = h * 0.5 - (total - 1) * step / 2;

        dc.DrawRectangle(System.Windows.Media.Brushes.Transparent, null, new Rect(RenderSize));
        dc.DrawEllipse(new RadialGradientBrush(WithAlpha(tint, (byte)(21 + 45 * _level)), WithAlpha(tint, 0)),
            null, hub, r * 4, r * 3);
        DrawCable(dc, new Point(input.X + 29, input.Y), new Point(hub.X - r, hub.Y),
            Ease((_entrance - 0.08) / 0.32), tint, running, true, false, 1);
        for (var i = 0; i < total; i++)
        {
            var output = i == 0 || _outputs.Count == 0 ? null : _outputs[i - 1];
            var add = i > 0 && output is null;
            var id = output?.EndpointId ?? (add ? "ADD" : "PRIMARY");
            var fault = output?.State == AudioOutputWorkerState.Faulted;
            var muted = output is { IsMuted: true } or { Volume: <= 0 };
            var active = running && (i == 0 || output?.State == AudioOutputWorkerState.Running) && !muted;
            var node = new Point(endX, OutputY(id, firstY + i * step));
            var hover = _hoveredNodeId == id;
            var start = 0.33 + Math.Min(i, 4) * 0.044;
            var age = _arrivals.TryGetValue(id, out var appeared) ? _time - appeared : 1;
            if (MotionSettings.IsReducedMotion) age = 1;
            var progress = Ease(Math.Min((_entrance - start) / 0.34, age / 0.31));
            var reveal = Ease(Math.Min((_entrance - start - 0.21) / 0.28, (age - 0.18) / 0.25));
            var color = fault ? Red : muted ? Quiet : accent;
            var dim = _hoveredNodeId is null or "SYS" or "HUB" || hover ? 1 : 1 - 0.53 * _focus;
            dc.PushOpacity(dim);
            DrawCable(dc, new Point(hub.X + r, hub.Y), new Point(node.X - 24, node.Y), progress,
                color, active, false, add || muted || fault, output?.Volume ?? 1);
            var fullName = i == 0 ? _primaryName : output?.Name ?? "Add output";
            var label = ShortenLabel(fullName);
            var state = i == 0 ? "Windows default" : add ? "Choose a device" : fault ? "Output error" :
                muted ? "Muted" : output!.IsSelectedPreview ? "Selected" : output.State.ToString();
            if (output is { DelayMs: > 0 }) state += $"   +{output.DelayMs:0} ms";
            var icon = add ? StatusIcons.Plus : muted ? StatusIcons.SpeakerMuted :
                (output?.IsBluetooth ?? _primaryIsBluetooth) || StatusIcons.LooksLikeHeadphones(fullName)
                    ? StatusIcons.Headphones : StatusIcons.Speaker;
            dc.PushOpacity(reveal);
            DrawSocket(dc, node, 24, icon, color, reveal, hover, active, add);
            var width = w - node.X - 44;
            Text(dc, label, 15, add ? accent : White, node.X + 40 + 8 * (1 - reveal), node.Y - 12, width);
            Text(dc, state, 12.5, fault ? Red : Quiet, node.X + 40 + 8 * (1 - reveal), node.Y + 12, width);
            dc.Pop();
            dc.Pop();

        }

        var source = Ease(_entrance / 0.24);
        dc.PushOpacity(source);
        DrawSocket(dc, input, 29, WindowsMark, accent, source, _hoveredNodeId == "SYS", running, false);
        Text(dc, "System audio", 15, White, input.X, input.Y + 54, w * 0.24, true);
        dc.Pop();


        var rise = Ease((_entrance - 0.225) / 0.3);
        dc.PushOpacity(rise);
        DrawHub(dc, hub, r, rise, tint, busy);
        Text(dc, "DualSync", 16, White, hub.X, hub.Y + r + 25, 160, true);
        var status = _routingState == AudioRoutingState.Running ? "Routing" :
            _routingState == AudioRoutingState.Stopped ? "Standby" : _routingState.ToString();
        Text(dc, status, 12.5, running || busy ? tint : Quiet, hub.X, hub.Y + r + 47, 160, true);
        dc.Pop();

    }


    private static Pen Stroke(Color color, double width) => new(new SolidColorBrush(color), width)
    {
        StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round
    };

    private void DrawCable(DrawingContext dc, Point a, Point b, double reveal, Color tint,
        bool active, bool input, bool dashed, double gain)
    {
        if (reveal <= 0) return;
        var offset = new System.Windows.Vector((b.X - a.X) * 0.51, 0);
        var c = a + offset;
        var d = b - offset;
        Point At(double t) => EvalBezier(a, c, d, b, t);
        // The first part of the same cubic, so the moving tip always meets the path.
        if (reveal < 1 || !_cables.TryGetValue((a, b), out var path))
        {
            path = new StreamGeometry();
            using (var ctx = path.Open())
            {
                ctx.BeginFigure(a, false, false);
                var p = a + (c - a) * reveal;
                ctx.BezierTo(p, p + (c + (d - c) * reveal - p) * reveal, At(reveal), true, true);
            }
            path.Freeze();
            if (reveal == 1 && _shift == 1)
            {
                if (_cables.Count >= 64) _cables.Clear();
                _cables[(a, b)] = path;
            }
        }
        var pen = Stroke(WithAlpha(active ? tint : Quiet, (byte)(active ? 158 : dashed ? 92 : 137)), active ? 1.8 : 1.35);
        if (dashed) pen.DashStyle = Dashes;
        dc.DrawGeometry(null, pen, path);
        if (reveal < 1)
        {
            if (!dashed) DrawTip(dc, At(reveal), tint, 0.72 * Math.Sin(Math.PI * reveal));
            return;
        }
        if (!active) return;

        foreach (var wave in _waves)
        {
            var age = _time - wave.Started;
            var phase = input ? age / 0.35 : (age - 0.35) / 0.69;
            if (phase < 0) continue;
            var strength = Math.Clamp(wave.Strength * gain, 0, 1);
            if (phase > 1)
            {
                if (input) continue;
                var fade = Ease((age - 1.04) / 0.2);
                dc.DrawEllipse(null, Stroke(WithAlpha(tint, (byte)(135 * strength * (1 - fade))), 1.6),
                    new Point(b.X + 24, b.Y), 24 + 12 * fade, 24 + 12 * fade);
                continue;
            }
            var head = At(phase);
            var tail = At(Math.Max(0, phase - 0.22));
            if ((head - tail).Length < 1) continue;
            var trail = new LinearGradientBrush(WithAlpha(tint, 0), tint, tail, head)
                { MappingMode = BrushMappingMode.Absolute, SpreadMethod = GradientSpreadMethod.Pad };
            // End the highlight at the head, even on steep branches.
            trail.GradientStops[1].Offset = 0.98;
            trail.GradientStops.Add(new GradientStop(WithAlpha(tint, 0), 1));
            dc.PushOpacity(0.48 + strength * 0.52);
            dc.DrawGeometry(null, new Pen(trail, 2.4), path);
            DrawTip(dc, head, tint, strength);
            dc.Pop();
        }
    }

    private readonly Dictionary<Color, RadialGradientBrush> _tipBrushes = [];
    private static readonly SolidColorBrush CoreBrush = new SolidColorBrush(White);
    private static readonly System.Windows.Vector[] TickDirections = Enumerable.Range(0, 60)
        .Select(i => new System.Windows.Vector(Math.Sin(i * Math.Tau / 60), -Math.Cos(i * Math.Tau / 60))).ToArray();

    private void DrawTip(DrawingContext dc, Point head, Color tint, double strength)
    {
        var radius = 6 + 8 * strength;
        if (!_tipBrushes.TryGetValue(tint, out var brush))
        {
            brush = new RadialGradientBrush(WithAlpha(tint, 175), WithAlpha(tint, 0));
            brush.Freeze();
            _tipBrushes[tint] = brush;
        }
        dc.DrawEllipse(brush, null, head, radius, radius);
        dc.DrawEllipse(CoreBrush, null, head, 1.6 + strength, 1.6 + strength);
    }

    private static readonly LinearGradientBrush Face = new(Color.FromRgb(41, 44, 51), Color.FromRgb(15, 16, 20), 80);
    private static readonly LinearGradientBrush Rim = new(Color.FromRgb(140, 146, 158), Color.FromRgb(50, 52, 61), 85);
    private static readonly double[] Stems = [0.17, 0.38, 0.42, 0.39, 0.33, 0.15];

    private void DrawHub(DrawingContext dc, Point center, double radius, double rise, Color tint, bool busy)
    {
        var scale = 0.72 + 0.28 * rise + (_hoveredNodeId == "HUB" ? 0.06 * _focus : 0);
        dc.PushTransform(new ScaleTransform(scale, scale, center.X, center.Y));
        dc.DrawEllipse(Face, new Pen(Rim, 1.4), center, radius, radius);
        dc.DrawEllipse(null, Stroke(WithAlpha(tint, 42), 1), center, radius + 5, radius + 5);
        var dim = Stroke(WithAlpha(Quiet, 115), 1.3);
        var lit = Stroke(tint, 1.8);
        var level = Math.Sqrt(_level);
        for (var i = 0; i < 60; i++)
        {
            var dir = TickDirections[i];
            var glow = busy && !MotionSettings.IsReducedMotion
                ? (i + 60 - _time * 46 % 60) % 60 < 10
                : Math.Min(i, 60 - i) < 30 * level;
            dc.DrawLine(glow ? lit : dim, center + dir * (radius - 5),
                center + dir * (radius - (i % 5 == 0 ? 10 : 8)));
        }
        var stem = Stroke(tint, radius * 0.069);
        for (var i = 0; i < Stems.Length; i++)
        {
            var x = center.X + (i - 2.5) * radius * 0.158;
            var y = center.Y + (i == 2 ? -1 : i == 3 ? 1 : 0) * radius * 0.085;
            var length = radius * (Stems[i] + 0.17 * level * Math.Sin(_time * 15 + i * 2));
            dc.DrawLine(stem, new Point(x, y - length * 0.8), new Point(x, y + length * 0.8));
        }
        dc.Pop();
    }

    private void DrawSocket(DrawingContext dc, Point node, double radius, Geometry icon, Color tint,
        double reveal, bool hover, bool active, bool dashed)
    {
        var scale = 0.76 + 0.24 * reveal + (hover ? 0.085 * _focus : 0);
        dc.PushTransform(new ScaleTransform(scale, scale, node.X, node.Y));
        var rim = active || hover || dashed ? Stroke(tint, 1.45) : new Pen(Rim, 1.2);
        if (dashed) rim.DashStyle = Dashes;
        dc.DrawEllipse(Face, rim, node, radius, radius);
        dc.PushTransform(new TranslateTransform(node.X - 12, node.Y - 12));
        var color = active || hover || dashed || tint == Red ? tint : White;
        if (icon == WindowsMark) dc.DrawGeometry(new SolidColorBrush(color), null, icon);
        else dc.DrawGeometry(null, Stroke(color, 1.8), icon);
        dc.Pop();
        dc.Pop();
    }

    private void Text(DrawingContext dc, string label, double size, Color color, double x, double centerY,
        double maxWidth, bool centered = false)
    {
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var key = (label, size, maxWidth, color, dpi);
        if (!_labels.TryGetValue(key, out var text))
        {
            if (_labels.Count >= 128) _labels.Clear();
            text = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                size >= 14 ? Title : Caption, size, new SolidColorBrush(color), dpi)
            {
                MaxLineCount = 1, MaxTextWidth = maxWidth, Trimming = TextTrimming.CharacterEllipsis
            };
            _labels[key] = text;
        }
        dc.DrawText(text, new Point(centered ? x - text.Width / 2 : x, centerY - text.Height / 2));
    }

    private void FocusNode(string? id)
    {
        if (_hoveredNodeId == id) return;
        _hoveredNodeId = id;
        if (id is not null) _focus = MotionSettings.IsReducedMotion ? 1 : 0;
        Cursor = id is null ? System.Windows.Input.Cursors.Arrow : System.Windows.Input.Cursors.Hand;
        InvalidateVisual();
        EnsureRenderLoop();
    }

    private static string ShortenLabel(string text)
    {
        // Prefer the device name in Windows labels such as "Headphones (OnePlus Nord Buds 3r)".
        var start = text.IndexOf(" (", StringComparison.Ordinal);
        if (start > 0 && text.EndsWith(')') && text.Length > start + 2)
        {
            text = text[(start + 2)..^1];
        }

        return text;
    }

    private static Point EvalBezier(Point p0, Point p1, Point p2, Point p3, double t)
    {
        var mt = 1.0 - t;
        var x = mt * mt * mt * p0.X + 3 * mt * mt * t * p1.X + 3 * mt * t * t * p2.X + t * t * t * p3.X;
        var y = mt * mt * mt * p0.Y + 3 * mt * mt * t * p1.Y + 3 * mt * t * t * p2.Y + t * t * t * p3.Y;
        return new Point(x, y);
    }

    private static Color WithAlpha(Color color, byte alpha) =>
        Color.FromArgb(alpha, color.R, color.G, color.B);

    // Real buttons expose the drawn nodes to keyboard navigation and UI Automation.
    // Reconcile by endpoint ID so a device refresh cannot redirect a pending press.
    private void RefreshTargets()
    {
        var order = 0;
        void Target(string id, string label, DiagramNodeKind kind, string? endpoint = null)
        {
            if (!_targets.TryGetValue(id, out var button))
            {
                button = new Button { Cursor = System.Windows.Input.Cursors.Hand };
                button.SetResourceReference(StyleProperty, "DiagramTarget");
                button.Click += (_, _) =>
                {
                    if (_targets.GetValueOrDefault(id) == button)
                        NodeClicked?.Invoke(this, new DiagramNodeClickedEventArgs(kind, endpoint));
                };
                button.MouseEnter += (_, _) => FocusNode(id);
                button.MouseLeave += (_, _) => FocusNode(null);
                _targets.Add(id, button);
                Children.Add(button);
            }
            button.TabIndex = order++;
            AutomationProperties.SetName(button, label);
            if (!Equals(button.ToolTip, label)) button.ToolTip = label;
        }

        Target("SYS", "System audio", DiagramNodeKind.SystemAudio);
        Target("HUB", "DualSync diagnostics", DiagramNodeKind.Hub);
        Target("PRIMARY", _primaryName + ", Windows default", DiagramNodeKind.PrimaryOutput);
        if (_outputs.Count == 0) Target("ADD", "Add output", DiagramNodeKind.AdditionalOutput);
        foreach (var output in _outputs)
            Target(output.EndpointId, output.Name + (output.IsMuted ? ", muted" : ", " + output.State),
                DiagramNodeKind.AdditionalOutput, output.EndpointId);

        foreach (var (id, button) in _targets)
        {
            if (id is "SYS" or "HUB" or "PRIMARY" || (id == "ADD" && _outputs.Count == 0) ||
                _outputs.Any(o => o.EndpointId == id)) continue;
            if (_hoveredNodeId == id) FocusNode(null);
            Children.Remove(button);
            _targets.Remove(id);
        }
        InvalidateArrange();
    }

    internal Button? TargetFor(string id) => _targets.GetValueOrDefault(id);

    private double OutputY(string id, double target)
    {
        if (_shift < 1 && _nodeY.TryGetValue(id, out var oldY))
            return oldY + (target - oldY) * Ease(_shift);
        _nodeY[id] = target;
        return target;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement child in InternalChildren) child.Measure(availableSize);
        return new Size(0, MinHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var w = finalSize.Width;
        var h = finalSize.Height;
        var r = Math.Clamp(w * 0.046, 32, 51);
        _targets["SYS"].Arrange(new Rect(w * 0.13 - 64, h * 0.46 - 34, 128, 105));
        _targets["HUB"].Arrange(new Rect(w * 0.42 - r, h * 0.46 - r, 2 * r, 2 * r + 55));
        var total = Math.Max(2, _outputs.Count + 1);
        var step = Math.Min(123, (h - 72) / (total - 1));
        for (var i = 0; i < total; i++)
        {
            var id = i == 0 ? "PRIMARY" : _outputs.Count == 0 ? "ADD" : _outputs[i - 1].EndpointId;
            var y = OutputY(id, h * 0.5 + (i - (total - 1) * 0.5) * step);
            _targets[id].Arrange(new Rect(w * 0.71 - 30, y - 31, w * 0.29 + 30, 62));
        }
        return finalSize;
    }

    private readonly record struct Wave(double Started, double Strength);
}
