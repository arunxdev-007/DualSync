using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
        DataContextChanged += OnDataContextChanged;
        TopologyDiagram.NodeClicked += OnDiagramNodeClicked;
    }

    public ScrollViewer Scroller => PageScroller;

    public FrameworkElement Header => HeaderBlock;

    public void PlayEntrance()
    {
        TopologyDiagram.TriggerEntrance();
        DeviceAnimations.AnimateStaggeredChildren(ContentRoot, baseDelayMs: 60);
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.TopologyUpdated -= OnTopologyUpdated;
        }

        _viewModel = e.NewValue as MainWindowViewModel;
        if (_viewModel is not null)
        {
            _viewModel.TopologyUpdated += OnTopologyUpdated;
            LiveVisualizer.AttachPeakProvider(() => _viewModel.CurrentInputPeak);
            TopologyDiagram.AttachPeakProvider(() => _viewModel.CurrentInputPeak);
            PrimaryMeter.AttachLevelProvider(() => _viewModel.CurrentInputPeak);
            PushTopology();
        }
        else
        {
            LiveVisualizer.AttachPeakProvider(null);
            TopologyDiagram.AttachPeakProvider(null);
            PrimaryMeter.AttachLevelProvider(null);
        }
    }

    private void OnTopologyUpdated(object? sender, EventArgs e) => PushTopology();

    private void PushTopology()
    {
        if (_viewModel is null)
        {
            return;
        }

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

        if (e.Kind == DiagramNodeKind.AdditionalOutput && e.EndpointId is null)
        {
            _viewModel.CurrentSection = MainSection.Devices;
        }
        else if (e.Kind == DiagramNodeKind.AdditionalOutput)
        {
            _viewModel.CurrentSection = MainSection.Synchronization;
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
        if (_viewModel is not null)
        {
            _viewModel.CurrentSection = MainSection.Synchronization;
        }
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
