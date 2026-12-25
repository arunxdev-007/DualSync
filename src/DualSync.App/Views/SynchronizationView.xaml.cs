using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DualSync.App.Controls;
using DualSync.App.ViewModels;

namespace DualSync.App.Views;

public partial class SynchronizationView : System.Windows.Controls.UserControl
{
    private MainWindowViewModel? _viewModel;

    public SynchronizationView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) => _viewModel = e.NewValue as MainWindowViewModel;
    }

    public ScrollViewer Scroller => PageScroller;

    public FrameworkElement Header => HeaderBlock;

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

    private void OnResetVolumeClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && FindSiblingSlider(element, "VolumeSlider") is { } slider)
        {
            slider.SpringToValue(100);
        }
    }

    private void OnResetDelayClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && FindSiblingSlider(element, "DelaySlider") is { } slider)
        {
            slider.SpringToValue(0);
        }
    }

    private static AnimatedSlider? FindSiblingSlider(DependencyObject start, string targetName)
    {
        DependencyObject? current = start;
        while (current is not null)
        {
            if (current is StackPanel stack)
            {
                foreach (var child in stack.Children)
                {
                    if (child is AnimatedSlider slider && slider.Name == targetName)
                    {
                        return slider;
                    }
                }
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }
}
