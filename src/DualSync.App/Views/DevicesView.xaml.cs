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
        if (MotionSettings.IsReducedMotion) return;
        DeviceAnimations.PlayDiscoveryRing(RadarRing1);
        DeviceAnimations.PlayDiscoveryRing(RadarRing2, delayMs: 175);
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
