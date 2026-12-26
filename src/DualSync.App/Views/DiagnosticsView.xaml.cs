using System.Windows;
using System.Windows.Media.Animation;
using DualSync.App.Animations;
using System.Windows.Controls;
using DualSync.App.ViewModels;

namespace DualSync.App.Views;

public partial class DiagnosticsView : System.Windows.Controls.UserControl
{
    private MainWindowViewModel? _viewModel;

    public DiagnosticsView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            _viewModel = e.NewValue as MainWindowViewModel;
            if (_viewModel is not null)
            {
                DiagVisualizer.AttachPeakProvider(() => _viewModel.CurrentInputPeak);
                DiagInputMeter.AttachLevelProvider(() => _viewModel.CurrentInputPeak);
            }
            else
            {
                DiagVisualizer.AttachPeakProvider(null);
                DiagInputMeter.AttachLevelProvider(null);
            }
        };
    }

    private string? _previousState;
    private void OnStateChanged(object sender, System.Windows.Data.DataTransferEventArgs args)
    {
        var text = ((TextBlock)sender).Text;
        if (text == _previousState) return;
        _previousState = text;
        if (IsVisible && MotionSettings.CanAnimate)
            ((TextBlock)sender).BeginAnimation(OpacityProperty,
                new DoubleAnimation(0.58, 1, MotionSettings.Duration(MotionSettings.Reset)) { FillBehavior = FillBehavior.Stop });
    }

    public ScrollViewer Scroller => PageScroller;

    public FrameworkElement Header => HeaderBlock;
}
