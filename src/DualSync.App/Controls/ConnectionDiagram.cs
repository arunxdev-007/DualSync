using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using DualSync.App.Animations;
using DualSync.Audio;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using FlowDirection = System.Windows.FlowDirection;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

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

/// <summary>
/// DualSync's signature interactive audio topology visualizer.
/// Displays Windows System Audio -> DualSync Hub -> Primary + Additional Outputs
/// with self-drawing Bezier paths, real signal packets (zero fake activity in silence),
/// acoustic arrival ripples, recovery checkmark bursts, and hover spotlighting.
/// </summary>
public sealed class ConnectionDiagram : FrameworkElement
{
    private readonly List<NodeState> _nodeStates = [];
    private readonly List<HitRegion> _hitRegions = [];
    private readonly List<SignalPacket> _packets = [];
    private readonly List<ArrivalRipple> _ripples = [];
    private Func<float>? _peakProvider;
    private string _primaryName = "No default output";
    private bool _primaryIsBluetooth;
    private AudioRoutingState _routingState = AudioRoutingState.Stopped;
    private IReadOnlyList<DiagramOutputNode> _outputs = [];
    private double _smoothedPeak;
    private double _phase;
    private double _packetSpawnTimer;
    private double _hubConnectProgress;
    private string? _hoveredNodeId;
    private bool _renderingHooked;
    private long _lastTicks;
    private Typeface _labelTypeface = new(new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private Typeface _subTypeface = new(new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    public ConnectionDiagram()
    {
        MinHeight = 252;
        Cursor = System.Windows.Input.Cursors.Arrow;
        ClipToBounds = true;
        Loaded += (_, _) => EnsureRenderLoop();
        Unloaded += (_, _) => StopRenderLoop();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) EnsureRenderLoop();
            else StopRenderLoop();
        };
        MotionSettings.Changed += (_, _) =>
        {
            if (MotionSettings.IsWindowActive && IsVisible) EnsureRenderLoop();
            else StopRenderLoop();
        };
        ThemeManager.ThemeChanged += (_, _) => InvalidateVisual();
        MouseMove += OnPointerMove;
        MouseLeave += (_, _) =>
        {
            if (_hoveredNodeId is not null)
            {
                _hoveredNodeId = null;
                Cursor = System.Windows.Input.Cursors.Arrow;
                InvalidateVisual();
            }
        };
        MouseLeftButtonUp += OnPointerClick;
    }

    public event EventHandler<DiagramNodeClickedEventArgs>? NodeClicked;

    public void AttachPeakProvider(Func<float>? provider)
    {
        _peakProvider = provider;
        EnsureRenderLoop();
    }

    public void UpdateTopology(
        AudioRoutingState routingState,
        string primaryName,
        bool primaryIsBluetooth,
        IReadOnlyList<DiagramOutputNode> outputs)
    {
        var previousState = _routingState;
        _routingState = routingState;
        _primaryName = string.IsNullOrWhiteSpace(primaryName) ? "No default output" : primaryName;
        _primaryIsBluetooth = primaryIsBluetooth;
        _outputs = outputs;

        // Track connection draw progress and recovery checkmark bursts per endpoint.
        var activeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var output in outputs)
        {
            activeIds.Add(output.EndpointId);
            var existing = _nodeStates.FirstOrDefault(n => string.Equals(n.EndpointId, output.EndpointId, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                existing = new NodeState(output.EndpointId)
                {
                    DrawProgress = output.State == AudioOutputWorkerState.Running ? 0.05 : 0.0,
                    LastState = output.State
                };
                _nodeStates.Add(existing);
            }
            else
            {
                if (existing.LastState != AudioOutputWorkerState.Running && output.State == AudioOutputWorkerState.Running)
                {
                    existing.RecoveryBurst = 1.0;
                    existing.DrawProgress = Math.Min(existing.DrawProgress, 0.25);
                }

                existing.LastState = output.State;
            }
        }

        _nodeStates.RemoveAll(n => !activeIds.Contains(n.EndpointId));

        if (previousState != AudioRoutingState.Running && routingState == AudioRoutingState.Running)
        {
            _hubConnectProgress = 0.05;
        }
        else if (routingState == AudioRoutingState.Stopped)
        {
            _packets.Clear();
            _ripples.Clear();
        }

        InvalidateVisual();
        EnsureRenderLoop();
    }

    public void TriggerEntrance()
    {
        if (MotionSettings.IsReducedMotion)
        {
            _hubConnectProgress = 1.0;
            foreach (var state in _nodeStates)
            {
                state.DrawProgress = 1.0;
            }
            InvalidateVisual();
            return;
        }

        _hubConnectProgress = 0.0;
        foreach (var state in _nodeStates)
        {
            state.DrawProgress = 0.0;
        }
        EnsureRenderLoop();
    }

    private bool NeedsAnimation()
    {
        if (_routingState is AudioRoutingState.Running or AudioRoutingState.Starting or AudioRoutingState.Recovering)
        {
            return true;
        }

        if (_smoothedPeak > 0.002 || _packets.Count > 0 || _ripples.Count > 0)
        {
            return true;
        }

        var targetHub = _routingState == AudioRoutingState.Stopped ? 0.65 : 1.0;
        if (Math.Abs(_hubConnectProgress - targetHub) > 0.01)
        {
            return true;
        }

        return _nodeStates.Any(n => n.RecoveryBurst > 0.01 || n.DrawProgress < 0.99);
    }

    private void EnsureRenderLoop()
    {
        if (_renderingHooked || !IsLoaded || !IsVisible || !MotionSettings.IsWindowActive)
        {
            return;
        }

        if (!NeedsAnimation())
        {
            InvalidateVisual();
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

    private void OnRenderFrame(object? sender, EventArgs e)
    {
        if (!IsVisible || !MotionSettings.IsWindowActive)
        {
            StopRenderLoop();
            return;
        }

        var now = Stopwatch.GetTimestamp();
        var dt = Math.Clamp((now - _lastTicks) / (double)Stopwatch.Frequency, 0.001, 0.08);
        _lastTicks = now;

        _phase += dt * 2.2;

        var rawPeak = _routingState == AudioRoutingState.Running
            ? Math.Clamp(_peakProvider?.Invoke() ?? 0f, 0f, 1f)
            : 0.0;
        if (rawPeak >= _smoothedPeak)
        {
            _smoothedPeak += (rawPeak - _smoothedPeak) * Math.Min(1.0, dt * 24.0);
        }
        else
        {
            _smoothedPeak *= Math.Exp(-dt * 6.5);
        }
        if (_smoothedPeak < 0.002)
        {
            _smoothedPeak = 0.0;
        }

        // Smooth hub connection path draw-in (500 ms feel).
        var hubTarget = _routingState is AudioRoutingState.Running or AudioRoutingState.Starting or AudioRoutingState.Recovering
            ? 1.0
            : 0.65;
        if (MotionSettings.IsReducedMotion)
        {
            _hubConnectProgress = hubTarget;
        }
        else
        {
            _hubConnectProgress += (hubTarget - _hubConnectProgress) * Math.Min(1.0, dt * 5.0);
        }

        foreach (var state in _nodeStates)
        {
            if (MotionSettings.IsReducedMotion)
            {
                state.DrawProgress = 1.0;
                state.RecoveryBurst = 0.0;
                continue;
            }

            state.DrawProgress += (1.0 - state.DrawProgress) * Math.Min(1.0, dt * 5.2);
            if (state.RecoveryBurst > 0.0)
            {
                state.RecoveryBurst = Math.Max(0.0, state.RecoveryBurst - dt * 1.05);
            }
        }

        // Spawn genuine audio packets only when routing and real signal > silence threshold.
        if (_routingState == AudioRoutingState.Running && _smoothedPeak > 0.015 && !MotionSettings.IsReducedMotion)
        {
            _packetSpawnTimer += dt;
            var interval = Math.Clamp(0.28 - _smoothedPeak * 0.14, 0.12, 0.28);
            if (_packetSpawnTimer >= interval)
            {
                _packetSpawnTimer = 0.0;
                _packets.Add(new SignalPacket("HUB", 0.0, _smoothedPeak, isInput: true));
                _packets.Add(new SignalPacket("PRIMARY", 0.0, _smoothedPeak, isInput: false));
                foreach (var output in _outputs)
                {
                    if (output.State == AudioOutputWorkerState.Running && !output.IsMuted && output.Volume > 0.01)
                    {
                        var strength = Math.Clamp(_smoothedPeak * (0.4 + 0.6 * output.Volume), 0.08, 1.0);
                        _packets.Add(new SignalPacket(output.EndpointId, 0.0, strength, isInput: false));
                    }
                }
            }
        }

        // Advance traveling packets and spawn acoustic arrival ripples.
        for (var i = _packets.Count - 1; i >= 0; i--)
        {
            var packet = _packets[i];
            packet.Progress += dt * (packet.IsInput ? 1.85 : 1.35);
            if (packet.Progress >= 1.0)
            {
                if (!packet.IsInput)
                {
                    _ripples.Add(new ArrivalRipple(packet.TargetId, 0.0, packet.Strength));
                }
                _packets.RemoveAt(i);
            }
            else
            {
                _packets[i] = packet;
            }
        }

        // Advance ripples.
        for (var i = _ripples.Count - 1; i >= 0; i--)
        {
            var ripple = _ripples[i];
            ripple.Progress += dt * 1.45;
            if (ripple.Progress >= 1.0)
            {
                _ripples.RemoveAt(i);
            }
            else
            {
                _ripples[i] = ripple;
            }
        }

        InvalidateVisual();

        if (!NeedsAnimation())
        {
            StopRenderLoop();
        }
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var dc = drawingContext;
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 220 || h < 180)
        {
            return;
        }

        _hitRegions.Clear();
        var palette = ThemeManager.CurrentPalette;
        var primaryColor = palette.Primary;
        var primaryLight = palette.PrimaryLight;
        var secondaryLight = palette.SecondaryLight;
        var successColor = Color.FromRgb(0x34, 0xD3, 0x99);
        var warningColor = Color.FromRgb(0xFB, 0xBF, 0x24);
        var dangerColor = Color.FromRgb(0xFB, 0x71, 0x85);

        var centerX = w * 0.5;
        var topNodeCenter = new Point(centerX, 34);
        var hubCenter = new Point(centerX, h * 0.43);

        // Ambient stage glow scaled by real audio peak when routing is active.
        var glowAlpha = _routingState == AudioRoutingState.Running
            ? (byte)(22 + _smoothedPeak * 44)
            : _routingState == AudioRoutingState.Recovering ? (byte)28 : (byte)14;
        var stageColor = _routingState == AudioRoutingState.Recovering
            ? warningColor
            : _routingState == AudioRoutingState.Faulted ? dangerColor : primaryColor;
        var ambient = new RadialGradientBrush(
            WithAlpha(stageColor, glowAlpha),
            WithAlpha(stageColor, 0));
        dc.DrawEllipse(ambient, null, hubCenter, Math.Min(w * 0.44, 240), Math.Min(h * 0.46, 125));

        // Build bottom output node layout: Primary + additional outputs.
        var totalBottomNodes = 1 + _outputs.Count;
        var maxSpread = Math.Min(w - 130, Math.Max(220, (totalBottomNodes - 1) * 190));
        var bottomY = h - 70;
        var primaryPos = totalBottomNodes == 1
            ? new Point(centerX, bottomY)
            : new Point(centerX - maxSpread * 0.5, bottomY);

        var outputPositions = new List<Point>(_outputs.Count);
        for (var i = 0; i < _outputs.Count; i++)
        {
            var ratio = totalBottomNodes <= 1 ? 0.5 : (i + 1.0) / (totalBottomNodes - 1.0);
            var x = centerX - maxSpread * 0.5 + ratio * maxSpread;
            outputPositions.Add(new Point(x, bottomY));
        }

        var isSpotlighting = _hoveredNodeId is not null;

        // 1. Draw System Audio -> DualSync Hub line.
        var sysStart = new Point(topNodeCenter.X, topNodeCenter.Y + 18);
        var sysEnd = new Point(hubCenter.X, hubCenter.Y - 22);
        var inputDim = isSpotlighting && _hoveredNodeId != "SYS" && _hoveredNodeId != "HUB" ? 0.45 : 1.0;
        var sysColor = _routingState == AudioRoutingState.Running ? primaryLight
            : _routingState == AudioRoutingState.Recovering ? warningColor
            : _routingState == AudioRoutingState.Faulted ? dangerColor
            : Color.FromRgb(0x6B, 0x72, 0x80);
        DrawStyledCurve(dc, sysStart, sysStart, sysEnd, sysEnd, sysColor,
            _hubConnectProgress, (_routingState == AudioRoutingState.Running ? 2.2 + _smoothedPeak * 2.0 : 1.6),
            dashed: _routingState == AudioRoutingState.Stopped, opacity: inputDim * (_routingState == AudioRoutingState.Running ? 0.85 : 0.45));

        // 2. Draw DualSync Hub -> Primary output path.
        var hubBottom = new Point(hubCenter.X, hubCenter.Y + 22);
        var primaryTop = new Point(primaryPos.X, primaryPos.Y - 24);
        var primaryDim = isSpotlighting && _hoveredNodeId != "PRIMARY" ? 0.35 : 1.0;
        var primaryPathColor = _routingState == AudioRoutingState.Running ? secondaryLight : Color.FromRgb(0x74, 0x7E, 0x96);
        var pC1 = new Point(hubBottom.X, hubBottom.Y + (primaryTop.Y - hubBottom.Y) * 0.48);
        var pC2 = new Point(primaryTop.X, hubBottom.Y + (primaryTop.Y - hubBottom.Y) * 0.45);
        DrawStyledCurve(dc, hubBottom, pC1, pC2, primaryTop, primaryPathColor,
            _hubConnectProgress, _routingState == AudioRoutingState.Running ? 2.2 + _smoothedPeak * 1.4 : 1.6,
            dashed: false, opacity: primaryDim * (_routingState == AudioRoutingState.Running ? 0.88 : 0.5));

        // 3. Draw DualSync Hub -> Additional output paths.
        for (var i = 0; i < _outputs.Count; i++)
        {
            var output = _outputs[i];
            var target = new Point(outputPositions[i].X, outputPositions[i].Y - 24);
            var c1 = new Point(hubBottom.X, hubBottom.Y + (target.Y - hubBottom.Y) * 0.48);
            var c2 = new Point(target.X, hubBottom.Y + (target.Y - hubBottom.Y) * 0.45);
            var state = _nodeStates.FirstOrDefault(n => string.Equals(n.EndpointId, output.EndpointId, StringComparison.OrdinalIgnoreCase));
            var drawProg = state?.DrawProgress ?? 1.0;
            var dimmed = isSpotlighting && !string.Equals(_hoveredNodeId, output.EndpointId, StringComparison.OrdinalIgnoreCase) ? 0.30 : 1.0;

            Color pathColor;
            bool isDashed;
            double baseOpacity;
            if (output.IsSelectedPreview)
            {
                pathColor = primaryLight;
                isDashed = true;
                baseOpacity = 0.42;
            }
            else if (output.State == AudioOutputWorkerState.Running)
            {
                pathColor = output.IsMuted ? Color.FromRgb(0x64, 0x74, 0x8B) : primaryLight;
                isDashed = output.IsMuted;
                baseOpacity = output.IsMuted ? 0.42 : 0.90;
            }
            else if (output.State == AudioOutputWorkerState.Starting)
            {
                pathColor = warningColor;
                isDashed = true;
                baseOpacity = 0.68;
            }
            else if (output.State == AudioOutputWorkerState.Faulted)
            {
                pathColor = dangerColor;
                isDashed = true;
                baseOpacity = 0.55;
            }
            else
            {
                pathColor = Color.FromRgb(0x64, 0x74, 0x8B);
                isDashed = true;
                baseOpacity = 0.36;
            }

            var thickness = output.State == AudioOutputWorkerState.Running && !output.IsMuted
                ? 2.2 + _smoothedPeak * output.Volume * 1.8
                : 1.6;
            DrawStyledCurve(dc, hubBottom, c1, c2, target, pathColor, drawProg, thickness, isDashed, baseOpacity * dimmed);

            // Delay echo ticks along path proportional to configured queue delay offset (0..5000 ms).
            if (output.DelayMs >= 5 && !isDashed && drawProg > 0.85)
            {
                var tickCount = Math.Clamp((int)Math.Ceiling(output.DelayMs / 750.0), 1, 5);
                var tickBrush = new SolidColorBrush(WithAlpha(secondaryLight, (byte)(145 * dimmed)));
                for (var t = 1; t <= tickCount; t++)
                {
                    var u = 0.25 + (t / (double)(tickCount + 1)) * 0.55;
                    var pt = EvalBezier(hubBottom, c1, c2, target, u);
                    dc.DrawEllipse(tickBrush, null, pt, 2.2, 2.2);
                }
            }
        }

        // 4. Draw live traveling signal packets (real audio only!).
        foreach (var packet in _packets)
        {
            Point pos;
            Color pktColor;
            if (packet.IsInput)
            {
                pos = EvalBezier(sysStart, sysStart, sysEnd, sysEnd, packet.Progress);
                pktColor = secondaryLight;
            }
            else if (packet.TargetId == "PRIMARY")
            {
                pos = EvalBezier(hubBottom, pC1, pC2, primaryTop, packet.Progress);
                pktColor = secondaryLight;
            }
            else
            {
                var idx = -1;
                for (var i = 0; i < _outputs.Count; i++)
                {
                    if (string.Equals(_outputs[i].EndpointId, packet.TargetId, StringComparison.OrdinalIgnoreCase))
                    {
                        idx = i;
                        break;
                    }
                }
                if (idx < 0) continue;
                var target = new Point(outputPositions[idx].X, outputPositions[idx].Y - 24);
                var c1 = new Point(hubBottom.X, hubBottom.Y + (target.Y - hubBottom.Y) * 0.48);
                var c2 = new Point(target.X, hubBottom.Y + (target.Y - hubBottom.Y) * 0.45);
                pos = EvalBezier(hubBottom, c1, c2, target, packet.Progress);
                pktColor = primaryLight;
            }

            var radius = 2.8 + packet.Strength * 2.8;
            var glow = new RadialGradientBrush(WithAlpha(pktColor, 200), WithAlpha(pktColor, 0));
            dc.DrawEllipse(glow, null, pos, radius * 2.6, radius * 2.6);
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFF)), null, pos, radius * 0.55, radius * 0.55);
        }

        // 5. Draw acoustic arrival ripples on receiving nodes.
        foreach (var ripple in _ripples)
        {
            Point? center = null;
            Color rippleColor = primaryLight;
            if (ripple.TargetId == "PRIMARY")
            {
                center = primaryPos;
                rippleColor = secondaryLight;
            }
            else
            {
                for (var i = 0; i < _outputs.Count; i++)
                {
                    if (string.Equals(_outputs[i].EndpointId, ripple.TargetId, StringComparison.OrdinalIgnoreCase))
                    {
                        center = outputPositions[i];
                        break;
                    }
                }
            }

            if (center is { } c)
            {
                var r = 21.0 + ripple.Progress * 22.0;
                var alpha = (byte)(Math.Clamp(1.0 - ripple.Progress, 0.0, 1.0) * ripple.Strength * 115);
                var pen = new Pen(new SolidColorBrush(WithAlpha(rippleColor, alpha)), 1.4);
                dc.DrawEllipse(null, pen, c, r, r);
            }
        }

        // 6. Draw System Audio node pill.
        DrawTopSourceNode(dc, topNodeCenter, primaryLight, _routingState == AudioRoutingState.Running);
        _hitRegions.Add(new HitRegion("SYS", DiagramNodeKind.SystemAudio, null,
            new Rect(topNodeCenter.X - 92, topNodeCenter.Y - 18, 184, 36)));

        // 7. Draw DualSync center hub pill.
        DrawHubNode(dc, hubCenter, primaryColor, secondaryLight, successColor, warningColor, dangerColor);
        _hitRegions.Add(new HitRegion("HUB", DiagramNodeKind.Hub, null,
            new Rect(hubCenter.X - 78, hubCenter.Y - 22, 156, 44)));

        // 8. Draw Primary Output node.
        DrawDeviceNode(
            dc,
            primaryPos,
            _primaryName,
            "Primary",
            _primaryIsBluetooth,
            _routingState == AudioRoutingState.Running ? secondaryLight : Color.FromRgb(0x64, 0x74, 0x8B),
            isConnected: _routingState == AudioRoutingState.Running,
            isSpinning: false,
            isDimmed: isSpotlighting && _hoveredNodeId != "PRIMARY",
            isHovered: _hoveredNodeId == "PRIMARY",
            badgeText: null,
            recoveryBurst: 0.0);
        _hitRegions.Add(new HitRegion("PRIMARY", DiagramNodeKind.PrimaryOutput, null,
            new Rect(primaryPos.X - 72, primaryPos.Y - 28, 144, 72)));

        // 9. Draw Additional Output nodes.
        for (var i = 0; i < _outputs.Count; i++)
        {
            var output = _outputs[i];
            var pos = outputPositions[i];
            var state = _nodeStates.FirstOrDefault(n => string.Equals(n.EndpointId, output.EndpointId, StringComparison.OrdinalIgnoreCase));
            var isHovered = string.Equals(_hoveredNodeId, output.EndpointId, StringComparison.OrdinalIgnoreCase);

            var accent = output.IsSelectedPreview ? primaryLight
                : output.State == AudioOutputWorkerState.Running ? (output.IsMuted ? Color.FromRgb(0x64, 0x74, 0x8B) : primaryLight)
                : output.State == AudioOutputWorkerState.Starting ? warningColor
                : output.State == AudioOutputWorkerState.Faulted ? dangerColor
                : Color.FromRgb(0x64, 0x74, 0x8B);

            var subtitle = output.IsSelectedPreview ? "Ready"
                : output.State == AudioOutputWorkerState.Running ? (output.IsMuted ? "Muted" : "Connected")
                : output.State == AudioOutputWorkerState.Starting ? "Connecting"
                : output.State == AudioOutputWorkerState.Faulted ? "Reconnecting"
                : "Stopped";

            var badge = output.IsMuted ? "MUTED"
                : output.DelayMs >= 1 ? $"+{output.DelayMs:0} ms"
                : null;

            DrawDeviceNode(
                dc,
                pos,
                output.Name,
                subtitle,
                output.IsBluetooth,
                accent,
                isConnected: output.State == AudioOutputWorkerState.Running && !output.IsMuted,
                isSpinning: output.State is AudioOutputWorkerState.Starting or AudioOutputWorkerState.Faulted,
                isDimmed: isSpotlighting && !isHovered,
                isHovered: isHovered,
                badgeText: badge,
                recoveryBurst: state?.RecoveryBurst ?? 0.0);

            _hitRegions.Add(new HitRegion(output.EndpointId, DiagramNodeKind.AdditionalOutput, output.EndpointId,
                new Rect(pos.X - 72, pos.Y - 28, 144, 72)));
        }

        // Empty-selection hint pill if no additional outputs exist yet.
        if (_outputs.Count == 0 && w >= 420)
        {
            var hintCenter = new Point(Math.Min(w - 110, centerX + 120), bottomY);
            DrawDashedAddHint(dc, hintCenter, primaryLight);
            _hitRegions.Add(new HitRegion("ADD", DiagramNodeKind.AdditionalOutput, null,
                new Rect(hintCenter.X - 66, hintCenter.Y - 24, 132, 48)));
        }
    }

    private void DrawTopSourceNode(DrawingContext dc, Point center, Color accent, bool isLive)
    {
        var rect = new Rect(center.X - 88, center.Y - 16, 176, 32);
        var bg = new SolidColorBrush(Color.FromArgb(0xC8, 0x1A, 0x1F, 0x2F));
        var borderColor = isLive ? WithAlpha(accent, 0x70) : Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF);
        dc.DrawRoundedRectangle(bg, new Pen(new SolidColorBrush(borderColor), 1.0), rect, 16, 16);

        var dotColor = isLive ? accent : Color.FromRgb(0x6B, 0x72, 0x80);
        dc.DrawEllipse(new SolidColorBrush(dotColor), null, new Point(rect.Left + 18, center.Y), 3.6, 3.6);

        var formatted = CreateText("WINDOWS SYSTEM AUDIO", 10.2, _labelTypeface,
            isLive ? Color.FromRgb(0xE2, 0xE8, 0xF5) : Color.FromRgb(0x94, 0xA0, 0xB8), 140);
        dc.DrawText(formatted, new Point(rect.Left + 29, center.Y - formatted.Height * 0.5));
    }

    private void DrawHubNode(
        DrawingContext dc,
        Point center,
        Color primary,
        Color secondaryLight,
        Color success,
        Color warning,
        Color danger)
    {
        var rect = new Rect(center.X - 76, center.Y - 22, 152, 44);
        var isLive = _routingState == AudioRoutingState.Running;
        var isBusy = _routingState is AudioRoutingState.Starting or AudioRoutingState.Recovering;
        var isFault = _routingState == AudioRoutingState.Faulted;

        var rimStart = isLive ? primary : isBusy ? warning : isFault ? danger : Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF);
        var rimEnd = isLive ? secondaryLight : isBusy ? warning : isFault ? danger : Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF);
        var rimBrush = new LinearGradientBrush(rimStart, rimEnd, new Point(0, 0), new Point(1, 1));
        var bg = new LinearGradientBrush(
            Color.FromArgb(0xE6, 0x1E, 0x24, 0x38),
            Color.FromArgb(0xDC, 0x15, 0x19, 0x26),
            new Point(0, 0),
            new Point(0, 1));

        dc.DrawRoundedRectangle(bg, new Pen(rimBrush, isLive ? 1.5 : 1.0), rect, 22, 22);

        // Pulsing outer ring while connecting/recovering.
        if (isBusy && !MotionSettings.IsReducedMotion)
        {
            var pulse = 0.5 + 0.5 * Math.Sin(_phase * 2.2);
            var haloRect = rect;
            haloRect.Inflate(4 + pulse * 5, 4 + pulse * 5);
            dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(WithAlpha(warning, (byte)(40 + pulse * 70))), 1.2),
                haloRect, 26, 26);
        }

        // Small converging dual-wave badge icon on the left side of the hub.
        var iconCenter = new Point(rect.Left + 26, center.Y);
        var badgeBrush = new LinearGradientBrush(primary, secondaryLight, new Point(0, 0), new Point(1, 1));
        dc.DrawEllipse(badgeBrush, null, iconCenter, 11, 11);

        var waveGeo = StatusIcons.DualWave;
        dc.PushTransform(new TranslateTransform(iconCenter.X - 7, iconCenter.Y - 7));
        dc.PushTransform(new ScaleTransform(14.0 / 24.0, 14.0 / 24.0));
        dc.DrawGeometry(null, new Pen(System.Windows.Media.Brushes.White, 2.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, waveGeo);
        dc.Pop();
        dc.Pop();

        var title = CreateText("DualSync", 14.0, _labelTypeface, Color.FromRgb(0xF5, 0xF7, 0xFC), 96);
        var status = _routingState switch
        {
            AudioRoutingState.Running => "Active mix",
            AudioRoutingState.Starting => "Connecting…",
            AudioRoutingState.Recovering => "Reconnecting…",
            AudioRoutingState.Stopping => "Stopping…",
            AudioRoutingState.Faulted => "Attention",
            _ => "Standby"
        };
        var statusColor = isLive ? success : isBusy ? warning : isFault ? danger : Color.FromRgb(0x94, 0xA0, 0xB8);
        var sub = CreateText(status, 10.5, _subTypeface, statusColor, 96);
        dc.DrawText(title, new Point(rect.Left + 46, center.Y - 14));
        dc.DrawText(sub, new Point(rect.Left + 46, center.Y + 2));
    }

    private void DrawDeviceNode(
        DrawingContext dc,
        Point center,
        string name,
        string subtitle,
        bool isBluetooth,
        Color accent,
        bool isConnected,
        bool isSpinning,
        bool isDimmed,
        bool isHovered,
        string? badgeText,
        double recoveryBurst)
    {
        var opacity = isDimmed ? 0.46 : 1.0;
        dc.PushOpacity(opacity);

        var circleRadius = isHovered ? 23.0 : 21.0;
        var bgBrush = new SolidColorBrush(Color.FromArgb(0xE0, 0x1B, 0x20, 0x30));
        var rimColor = isConnected || isHovered ? WithAlpha(accent, isHovered ? (byte)230 : (byte)170) : Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF);
        var rimPen = new Pen(new SolidColorBrush(rimColor), isConnected || isHovered ? 1.6 : 1.0);

        if (isConnected)
        {
            var glow = new RadialGradientBrush(WithAlpha(accent, 0x42), WithAlpha(accent, 0));
            dc.DrawEllipse(glow, null, center, circleRadius + 13, circleRadius + 13);
        }

        dc.DrawEllipse(bgBrush, rimPen, center, circleRadius, circleRadius);

        // Subtle circular spinner arc when starting/reconnecting.
        if (isSpinning && !MotionSettings.IsReducedMotion)
        {
            var startDeg = (_phase * 115.0) % 360.0;
            DrawArc(dc, center, circleRadius + 5.5, startDeg, 95, accent, 1.8);
        }

        // Recovery checkmark burst ring!
        if (recoveryBurst > 0.01)
        {
            var green = Color.FromRgb(0x34, 0xD3, 0x99);
            var burstRadius = circleRadius + 4.0 + (1.0 - recoveryBurst) * 20.0;
            dc.DrawEllipse(null, new Pen(new SolidColorBrush(WithAlpha(green, (byte)(recoveryBurst * 190))), 2.0),
                center, burstRadius, burstRadius);
        }

        // Vector icon inside node.
        var icon = StatusIcons.LooksLikeHeadphones(name) || isBluetooth
            ? StatusIcons.Headphones
            : StatusIcons.Speaker;
        var iconColor = isConnected || isHovered ? Color.FromRgb(0xF5, 0xF7, 0xFC) : Color.FromRgb(0xA7, 0xB0, 0xC5);
        dc.PushTransform(new TranslateTransform(center.X - 10, center.Y - 10));
        dc.PushTransform(new ScaleTransform(20.0 / 24.0, 20.0 / 24.0));
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(iconColor), 1.9) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, icon);
        dc.Pop();
        dc.Pop();

        // Short device label + subtitle below node.
        var shortName = ShortenLabel(name, 20);
        var labelWidth = Math.Clamp((ActualWidth - 130) / Math.Max(1, _outputs.Count) - 6, 40, 126);
        var nameText = CreateText(shortName, 11.8, _labelTypeface, Color.FromRgb(0xEE, 0xF2, 0xFB), labelWidth);
        dc.DrawText(nameText, new Point(center.X - nameText.Width * 0.5, center.Y + 26));

        var subText = CreateText(subtitle, 10.2, _subTypeface,
            isConnected ? accent : Color.FromRgb(0xA1, 0xA4, 0xAC), labelWidth);
        dc.DrawText(subText, new Point(center.X - subText.Width * 0.5, center.Y + 41));

        // Optional delay/muted badge chip beside top-right of node.
        if (!string.IsNullOrEmpty(badgeText))
        {
            var bt = CreateText(badgeText, 9.2, _labelTypeface, Color.FromRgb(0xF5, 0xF7, 0xFC), 68);
            var chipRect = new Rect(center.X + 12, center.Y - 29, bt.Width + 10, 15);
            dc.DrawRoundedRectangle(
                new SolidColorBrush(Color.FromArgb(0xD8, 0x22, 0x28, 0x3C)),
                new Pen(new SolidColorBrush(WithAlpha(accent, 0x80)), 0.8),
                chipRect, 7.5, 7.5);
            dc.DrawText(bt, new Point(chipRect.Left + 5, chipRect.Top + 1.5));
        }

        dc.Pop();
    }

    private void DrawDashedAddHint(DrawingContext dc, Point center, Color accent)
    {
        var rect = new Rect(center.X - 62, center.Y - 20, 124, 40);
        var pen = new Pen(new SolidColorBrush(WithAlpha(accent, 0x58)), 1.1)
        {
            DashStyle = new DashStyle([4, 4], 0)
        };
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x40, 0x1A, 0x1F, 0x2E)), pen, rect, 20, 20);
        var txt = CreateText("+ Add output", 11.2, _labelTypeface, WithAlpha(accent, 0xD8), 104);
        dc.DrawText(txt, new Point(center.X - txt.Width * 0.5, center.Y - txt.Height * 0.5));
    }

    private static void DrawStyledCurve(
        DrawingContext dc,
        Point p0,
        Point p1,
        Point p2,
        Point p3,
        Color color,
        double drawProgress,
        double thickness,
        bool dashed,
        double opacity)
    {
        var clamped = Math.Clamp(drawProgress, 0.0, 1.0);
        if (clamped <= 0.01)
        {
            return;
        }

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(p0, isFilled: false, isClosed: false);
            if (clamped >= 0.995)
            {
                ctx.BezierTo(p1, p2, p3, isStroked: true, isSmoothJoin: false);
            }
            else
            {
                const int segments = 18;
                for (var s = 1; s <= segments; s++)
                {
                    var u = (s / (double)segments) * clamped;
                    ctx.LineTo(EvalBezier(p0, p1, p2, p3, u), isStroked: true, isSmoothJoin: true);
                }
            }
        }
        geometry.Freeze();

        var pen = new Pen(new SolidColorBrush(WithAlpha(color, (byte)(255 * Math.Clamp(opacity, 0, 1)))), thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        if (dashed)
        {
            pen.DashStyle = new DashStyle([4.5, 4.5], 0);
        }
        dc.DrawGeometry(null, pen, geometry);
    }

    private static void DrawArc(DrawingContext dc, Point center, double radius, double startDeg, double sweepDeg, Color color, double thickness)
    {
        var startRad = startDeg * Math.PI / 180.0;
        var endRad = (startDeg + sweepDeg) * Math.PI / 180.0;
        var start = new Point(center.X + radius * Math.Cos(startRad), center.Y + radius * Math.Sin(startRad));
        var end = new Point(center.X + radius * Math.Cos(endRad), center.Y + radius * Math.Sin(endRad));

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(start, false, false);
            ctx.ArcTo(end, new Size(radius, radius), 0, sweepDeg > 180, SweepDirection.Clockwise, true, false);
        }
        geo.Freeze();

        var pen = new Pen(new SolidColorBrush(WithAlpha(color, 210)), thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        dc.DrawGeometry(null, pen, geo);
    }

    private FormattedText CreateText(string text, double size, Typeface typeface, Color color, double maxWidth)
    {
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        return new FormattedText(
            text,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            typeface,
            size,
            new SolidColorBrush(color),
            dpi)
        {
            MaxTextWidth = maxWidth,
            Trimming = TextTrimming.CharacterEllipsis,
            MaxLineCount = 1
        };
    }

    private static string ShortenLabel(string text, int maxLen)
    {
        // Prefer the device name in Windows labels such as "Headphones (OnePlus Nord Buds 3r)".
        var start = text.IndexOf('(');
        if (start > 0 && text.EndsWith(')') && text.Length > start + 2)
        {
            text = text[(start + 1)..^1];
        }

        return text.Length <= maxLen ? text : text[..(maxLen - 1)] + "…";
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

    private void OnPointerMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        var pos = e.GetPosition(this);
        string? hitId = null;
        foreach (var region in _hitRegions)
        {
            if (region.Bounds.Contains(pos))
            {
                hitId = region.Id;
                break;
            }
        }

        if (!string.Equals(hitId, _hoveredNodeId, StringComparison.OrdinalIgnoreCase))
        {
            _hoveredNodeId = hitId;
            Cursor = hitId is not null ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow;
            InvalidateVisual();
        }
    }

    private void OnPointerClick(object sender, MouseButtonEventArgs e)
    {
        var pos = e.GetPosition(this);
        foreach (var region in _hitRegions)
        {
            if (region.Bounds.Contains(pos))
            {
                NodeClicked?.Invoke(this, new DiagramNodeClickedEventArgs(region.Kind, region.EndpointId));
                break;
            }
        }
    }

    private sealed class NodeState(string endpointId)
    {
        public string EndpointId { get; } = endpointId;
        public double DrawProgress { get; set; } = 1.0;
        public double RecoveryBurst { get; set; }
        public AudioOutputWorkerState LastState { get; set; } = AudioOutputWorkerState.Stopped;
    }

    private readonly record struct HitRegion(string Id, DiagramNodeKind Kind, string? EndpointId, Rect Bounds);

    private struct SignalPacket(string targetId, double progress, double strength, bool isInput)
    {
        public string TargetId { get; } = targetId;
        public double Progress { get; set; } = progress;
        public double Strength { get; } = strength;
        public bool IsInput { get; } = isInput;
    }

    private struct ArrivalRipple(string targetId, double progress, double strength)
    {
        public string TargetId { get; } = targetId;
        public double Progress { get; set; } = progress;
        public double Strength { get; } = strength;
    }
}
