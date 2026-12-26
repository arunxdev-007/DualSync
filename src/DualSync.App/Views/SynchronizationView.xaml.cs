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

    private async void OnStartVirtual(object sender, RoutedEventArgs args)
    {
        if (_viewModel != null) await _viewModel.StartVirtualAsync();
    }

    private void OnMixer(object sender, RoutedEventArgs args)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:apps-volume")
            {
                UseShellExecute = true
            });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            System.Windows.MessageBox.Show("Open Settings → System → Sound → Volume mixer.", "DualSync");
        }
    }

    private async void OnTestPlay(object sender, RoutedEventArgs args)
    {
        if (_viewModel != null) await _viewModel.PlayPairAsync(null);
    }

    private async void OnPlayFile(object sender, RoutedEventArgs args)
    {
        if (_viewModel is not { IsStopped: true } model) return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Play local audio on both outputs",
            Filter = "Audio files|*.wav;*.mp3;*.flac;*.m4a;*.aac;*.wma"
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            await model.PlayPairAsync(dialog.FileName);
        }
    }

    private void OnStopPair(object sender, RoutedEventArgs args) => _viewModel?.StopPair();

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
