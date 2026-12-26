using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DualSync.App.Animations;
using DualSync.App.Controls;
using DualSync.App.ViewModels;

namespace DualSync.App.Views;

public partial class DashboardView : System.Windows.Controls.UserControl
{
    private MainWindowViewModel? _viewModel;

    public DashboardView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            MotionSettings.Changed += OnMotionPolicy;
            if (_viewModel != null && !_mapOpen) ShowMap(true);
        };
        Unloaded += (_, _) => MotionSettings.Changed -= OnMotionPolicy;
        HeaderBlock.SizeChanged += (_, _) => Settle();
        Detail.DataContext = null;
        SizeChanged += (_, _) =>
        {
            HeaderBlock.Height = Math.Clamp(ActualHeight * 0.49, 292, 430);
            SourceInfo.Margin = new Thickness(ActualWidth < 930 ? 30 : 48, 0, 0, 0);
            SourceTitle.FontSize = Math.Clamp(ActualWidth * 0.05, 38, 62);
        };
        DataContextChanged += OnDataContextChanged;
        Portrait.Loaded += (_, _) => _portraitSource = Portrait.Source;
        TopologyDiagram.NodeClicked += OnDiagramNodeClicked;
    }

    public ScrollViewer Scroller => PageScroller;

    public FrameworkElement Header => HeaderBlock;

    public void PlayEntrance()
    {
        if (MotionSettings.IsReducedMotion) return;
        var focus = new DoubleAnimation(1.02, 1, TimeSpan.FromMilliseconds(MotionSettings.Portrait))
        {
            EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
        };
        Lens.BeginAnimation(ScaleTransform.ScaleXProperty, focus);
        Lens.BeginAnimation(ScaleTransform.ScaleYProperty, focus);
        DeviceAnimations.AnimateCardEntrance(SourceInfo);
    }

    private bool _mapOpen, _opening;
    private readonly Dictionary<string, ImageSource> _portraits = [];
    private FrameworkElement? _origin;
    private double _dx, _dy, _scroll;
    private int _version;

    private void OnMotionPolicy(object? sender, EventArgs args)
    {
        if (MotionSettings.CanAnimate) return;
        PreviousPortrait.BeginAnimation(OpacityProperty, null);
        Portrait.BeginAnimation(OpacityProperty, null);
        Lens.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        Lens.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        Settle();
    }

    private void Settle()
    {
        MapPanel.Clip = null;
        MapPanel.Visibility = _mapOpen ? Visibility.Visible : Visibility.Collapsed;
        SourceInfo.Visibility = _mapOpen ? Visibility.Hidden : Visibility.Visible;
        if (Detail.Visibility == Visibility.Visible) AnimateDetail(false);
    }

    internal void LeaveOverview()
    {
        _opening = false;
        Settle();
    }

    internal bool GoBack()
    {
        if (Detail.Visibility != Visibility.Visible) return CloseMap();
        _opening = false;
        AnimateDetail(true);
        return true;
    }

    private void OnDetailBack(object sender, RoutedEventArgs e) => GoBack();

    internal void ShowOutput(OutputRouteViewModel output, FrameworkElement anchor)
    {
        if (!output.IsRunning)
        {
            if (_viewModel != null) _viewModel.CurrentSection = MainSection.Devices;
            return;
        }
        RouteNotice.Visibility = Visibility.Collapsed;
        _origin = anchor;
        _scroll = PageScroller.VerticalOffset;
        var source = anchor.TranslatePoint(new System.Windows.Point(28, anchor.ActualHeight / 2), HeaderBlock);
        _dx = source.X - HeaderBlock.ActualWidth * 0.23;
        _dy = source.Y - HeaderBlock.ActualHeight / 2;
        PageScroller.ScrollToTop();
        Detail.DataContext = output;
        var art = StatusIcons.LooksLikeHeadphones(output.EndpointName) ? "Earphones" : "Monitor";
        if (!_portraits.TryGetValue(art, out var image))
        {
            image = new System.Windows.Media.Imaging.BitmapImage(
                new Uri($"pack://application:,,,/DualSync.App;component/Assets/{art}.png"));
            image.Freeze();
            _portraits.Add(art, image);
        }
        ProductBrush.ImageSource = image;
        if (Detail.Visibility != Visibility.Visible)
        {
            Detail.Opacity = MixPanel.Opacity = 0;
            ProductScale.ScaleX = ProductScale.ScaleY = 0.14;
            Travel.X = _dx;
            Travel.Y = _dy;
        }
        _opening = true;
        Detail.Visibility = Visibility.Visible;
        TopologyDiagram.Visibility = Visibility.Hidden;
        Detail.IsEnabled = true;
        SourceInfo.IsEnabled = MapPanel.IsEnabled = false;
        AnimateDetail(true);
        DetailBack.Focus();
    }

    private void AnimateDetail(bool animate)
    {
        var revision = ++_version;
        var open = _opening;
        var duration = open ? MotionSettings.OpenDevice : MotionSettings.ReturnDevice;
        MixPanel.IsEnabled = open;
        var moving = animate && MotionSettings.CanAnimate && IsVisible;
        DoubleAnimation? Move(double from, double to, int ms, int delay = 0) => !moving ? null :
            new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms))
            {
                BeginTime = TimeSpan.FromMilliseconds(delay),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
                FillBehavior = FillBehavior.HoldEnd
            };
        void Finish()
        {
            if (revision != _version) return;
            if (!open)
            {
                Detail.Visibility = Visibility.Collapsed;
                TopologyDiagram.Visibility = Visibility.Visible;
                Detail.DataContext = null;
                MapPanel.IsEnabled = SourceInfo.IsEnabled = true;
                PageScroller.ScrollToVerticalOffset(_scroll);
                if (IsVisible && animate)
                {
                    if (_origin is not { IsVisible: true } || !_origin.Focus())
                        (_mapOpen ? MapBack : MapTrigger).Focus();
                }
                _origin = null;
            }
            Detail.Opacity = MixPanel.Opacity = open ? 1 : 0;
            Travel.X = Travel.Y = 0;
            ProductScale.ScaleX = ProductScale.ScaleY = 1;
            Travel.BeginAnimation(TranslateTransform.XProperty, null);
            Travel.BeginAnimation(TranslateTransform.YProperty, null);
            ProductScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            ProductScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            Detail.BeginAnimation(OpacityProperty, null);
            MixPanel.BeginAnimation(OpacityProperty, null);
        }
        if (!moving) { Finish(); return; }
        var scale = Move(ProductScale.ScaleX, open ? 1 : 0.14, duration)!;
        scale.Completed += (_, _) => Finish();
        ProductScale.BeginAnimation(ScaleTransform.ScaleXProperty, scale);
        ProductScale.BeginAnimation(ScaleTransform.ScaleYProperty, Move(ProductScale.ScaleY, open ? 1 : 0.14, duration));
        Travel.BeginAnimation(TranslateTransform.XProperty, Move(Travel.X, open ? 0 : _dx, duration));
        Travel.BeginAnimation(TranslateTransform.YProperty, Move(Travel.Y, open ? 0 : _dy, duration));
        Detail.BeginAnimation(OpacityProperty, Move(Detail.Opacity, open ? 1 : 0, open ? 155 : duration));
        MixPanel.BeginAnimation(OpacityProperty, Move(MixPanel.Opacity, open ? 1 : 0, open ? 180 : 110, open ? 140 : 0));
    }

    internal void CheckOutput(IEnumerable<OutputRouteViewModel> outputs)
    {
        if (Detail.DataContext is not OutputRouteViewModel selected ||
            (selected.IsRunning && outputs.Contains(selected))) return;
        RouteNotice.Text = selected.EndpointName + " is no longer available.";
        RouteNotice.Visibility = Visibility.Visible;
        _opening = false;
        AnimateDetail(false);
        if (IsVisible) (_mapOpen ? MapBack : MapTrigger).Focus();
    }


    private void OnMapClicked(object sender, RoutedEventArgs e) => ShowMap(sender == MapTrigger);

    internal bool CloseMap()
    {
        if (!_mapOpen) return false;
        ShowMap(false);
        return true;
    }

    private void ShowMap(bool show)
    {
        if (show == _mapOpen) return;
        _mapOpen = show;
        SourceInfo.Visibility = Visibility.Visible;
        MapPanel.Visibility = Visibility.Visible;
        MapPanel.IsHitTestVisible = show;
        KeyboardNavigation.SetTabNavigation(MapPanel, show ? KeyboardNavigationMode.Continue : KeyboardNavigationMode.None);
        MapBack.IsTabStop = show;
        SourceInfo.IsHitTestVisible = !show;
        KeyboardNavigation.SetTabNavigation(SourceInfo, show ? KeyboardNavigationMode.None : KeyboardNavigationMode.Continue);
        if (show)
        {
            TopologyDiagram.TriggerEntrance();
            if (MapTrigger.IsKeyboardFocused) MapBack.Focus();
        }
        else if (MapBack.IsKeyboardFocused) MapTrigger.Focus();

        void Finish()
        {
            MapPanel.Clip = null;
            if (!show) MapPanel.Visibility = Visibility.Collapsed;
            else SourceInfo.Visibility = Visibility.Hidden;
        }
        if (MotionSettings.IsReducedMotion || !IsVisible || !MotionSettings.IsWindowActive || HeaderBlock.ActualWidth == 0)
        {
            Finish();
            return;
        }

        var center = MapTrigger.TranslatePoint(new System.Windows.Point(MapTrigger.ActualWidth / 2,
            MapTrigger.ActualHeight / 2), HeaderBlock);
        var width = Math.Max(center.X, HeaderBlock.ActualWidth - center.X);
        var height = Math.Max(center.Y, HeaderBlock.ActualHeight - center.Y);
        var radius = Math.Sqrt(width * width + height * height) + 2;
        var from = (MapPanel.Clip as EllipseGeometry)?.RadiusX ?? (show ? 0 : radius);
        var mask = new EllipseGeometry(center, from, from);
        MapPanel.Clip = mask;
        var sweep = new DoubleAnimation(from, show ? radius : 0, TimeSpan.FromMilliseconds(show ? 440 : 300))
        {
            EasingFunction = new CubicEase { EasingMode = show ? EasingMode.EaseOut : EasingMode.EaseInOut }
        };
        sweep.Completed += (_, _) =>
        {
            // A newer click owns the clip when a transition reverses in flight.
            if (MapPanel.Clip == mask) Finish();
        };
        mask.BeginAnimation(EllipseGeometry.RadiusXProperty, sweep);
        mask.BeginAnimation(EllipseGeometry.RadiusYProperty, sweep);
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.TopologyUpdated -= OnTopologyUpdated;
        }

        LeaveOverview();
        _viewModel = e.NewValue as MainWindowViewModel;
        if (_viewModel is not null)
        {
            _viewModel.TopologyUpdated += OnTopologyUpdated;
            LiveVisualizer.AttachPeakProvider(() => _viewModel.CurrentInputPeak);
            TopologyDiagram.AttachPeakProvider(() => _viewModel.CurrentInputPeak);
            PushTopology();
        }
        else
        {
            LiveVisualizer.AttachPeakProvider(null);
            TopologyDiagram.AttachPeakProvider(null);
        }
    }

    private void OnTopologyUpdated(object? sender, EventArgs e) => PushTopology();

    private ImageSource? _portraitSource;

    private void UpdatePortrait()
    {
        if (ReferenceEquals(_portraitSource, Portrait.Source)) return;
        var previous = _portraitSource;
        _portraitSource = Portrait.Source;
        if (previous == null || !IsVisible || !MotionSettings.CanAnimate || _mapOpen || _opening) return;
        PreviousPortrait.Source = previous;
        var buds = Portrait.Stretch != Stretch.Uniform;
        PreviousPortrait.Stretch = buds ? Stretch.Uniform : Stretch.UniformToFill;
        PreviousPortrait.HorizontalAlignment = buds ? System.Windows.HorizontalAlignment.Right : System.Windows.HorizontalAlignment.Stretch;
        PreviousPortrait.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, MotionSettings.Duration(MotionSettings.Accent))
        {
            FillBehavior = FillBehavior.Stop
        });
        Portrait.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, MotionSettings.Duration(MotionSettings.Accent))
        {
            FillBehavior = FillBehavior.Stop
        });
    }

    private void PushTopology()
    {
        if (_viewModel is null)
        {
            return;
        }

        UpdatePortrait();
        CheckOutput(_viewModel.Outputs);
        TopologyDiagram.UpdateTopology(
            _viewModel.RoutingState,
            _viewModel.PrimaryDeviceName,
            _viewModel.PrimaryIsBluetooth,
            _viewModel.BuildDiagramOutputs());
    }

    private void OnDiagramNodeClicked(object? sender, DiagramNodeClickedEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        if (e.EndpointId is { } id && TopologyDiagram.TargetFor(id) is { } target &&
            _viewModel.Outputs.FirstOrDefault(o => o.EndpointId == id) is { IsRunning: true } selected)
        {
            ShowOutput(selected, target);
            return;
        }
        CloseMap();
        if (e.Kind == DiagramNodeKind.AdditionalOutput && e.EndpointId is null)
        {
            _viewModel.CurrentSection = MainSection.Devices;
        }
        else if (e.Kind == DiagramNodeKind.AdditionalOutput)
        {
            _viewModel.CurrentSection = MainSection.Devices;
        }
        else if (e.Kind is DiagramNodeKind.PrimaryOutput or DiagramNodeKind.SystemAudio)
        {
            _viewModel.CurrentSection = MainSection.Devices;
        }
        else
        {
            _viewModel.CurrentSection = MainSection.Diagnostics;
        }
    }

    private void OnOutputCardClicked(object sender, MouseButtonEventArgs e)
    {
        for (var part = e.OriginalSource as DependencyObject; part is Visual && part != sender;
             part = VisualTreeHelper.GetParent(part))
            if (part is AnimatedSlider) return;
        OpenRow(sender);
    }

    private void OnOutputKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.OriginalSource != sender || e.Key is not (Key.Enter or Key.Space) || e.IsRepeat) return;
        e.Handled = true;
        OpenRow(sender);
    }

    private void OpenRow(object sender)
    {
        if (sender is FrameworkElement { DataContext: OutputRouteViewModel row } origin)
            ShowOutput(row, origin);
    }

    private void OnOutputMeterLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is LevelMeter meter && meter.Tag is OutputRouteViewModel output)
        {
            meter.AttachLevelProvider(() =>
            {
                if (_viewModel is null || !output.IsRunning || output.IsMuted)
                {
                    return 0.0;
                }

                return _viewModel.CurrentInputPeak * output.EffectiveGain;
            });
        }
    }
}
