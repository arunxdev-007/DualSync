using System.Windows;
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

    public ScrollViewer Scroller => PageScroller;

    public FrameworkElement Header => HeaderBlock;
}
