using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using DualSync.App.Animations;
using DualSync.App.ViewModels;

namespace DualSync.App.Views;

public partial class DevicesView : System.Windows.Controls.UserControl
{
    public DevicesView()
    {
        InitializeComponent();
    }

    public ScrollViewer Scroller => PageScroller;

    public FrameworkElement Header => HeaderBlock;

    public void TriggerDiscoveryPulse()
    {
        DeviceAnimations.PlayDiscoveryRing(RadarRing1);
        _ = Task.Run(async () =>
        {
            await Task.Delay(260);
            _ = Dispatcher.BeginInvoke(() => DeviceAnimations.PlayDiscoveryRing(RadarRing2));
        });
    }

    private void OnScanClicked(object sender, RoutedEventArgs e) => TriggerDiscoveryPulse();

    private void OnDeviceRingLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is Ellipse ring && ring.DataContext is EndpointItemViewModel { IsNewlyDiscovered: true } item)
        {
            item.IsNewlyDiscovered = false;
            DeviceAnimations.PlayDiscoveryRing(ring);
        }
    }
}
