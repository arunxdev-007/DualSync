using System.Windows;
using System.Windows.Controls;

namespace DualSync.App.Controls;

public partial class OutputControls : System.Windows.Controls.UserControl
{
    public OutputControls()
    {
        InitializeComponent();
        SizeChanged += (_, _) => ArrangeControls();
    }

    public bool OnDarkSurface
    {
        get;
        set
        {
            field = value;
            foreach (var reset in new[] { ResetVolume, ResetDelay })
                reset.SetResourceReference(ForegroundProperty, value ? "AccentPrimaryLightBrush" : "AccentInkBrush");
        }
    }

    private bool _stacked;

    private void ArrangeControls()
    {
        var stack = ActualWidth < 520;
        if (stack == _stacked) return;
        _stacked = stack;
        Grid.SetColumn(DelayGroup, stack ? 0 : 2);
        Grid.SetRow(DelayGroup, stack ? 1 : 0);
        DelayGroup.Margin = new Thickness(0, stack ? 10 : 0, 0, 0);
        Gap.Width = new GridLength(stack ? 0 : 26);
        SecondColumn.Width = stack ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
    }

    private void OnResetVolume(object sender, RoutedEventArgs e) => VolumeSlider.SpringToValue(100);
    private void OnResetDelay(object sender, RoutedEventArgs e) => DelaySlider.SpringToValue(0);
}
