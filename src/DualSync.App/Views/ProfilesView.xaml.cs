using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DualSync.App.Animations;
using DualSync.App.ViewModels;

namespace DualSync.App.Views;

public partial class ProfilesView : System.Windows.Controls.UserControl
{
    private MainWindowViewModel? _viewModel;

    public ProfilesView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    public ScrollViewer Scroller => PageScroller;

    public FrameworkElement Header => HeaderBlock;

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _viewModel = e.NewValue as MainWindowViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }

        UpdateDeleteAvailability(_viewModel);
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.SelectedProfile))
        {
            UpdateDeleteAvailability(_viewModel);
        }
    }

    private void UpdateDeleteAvailability(MainWindowViewModel? vm)
    {
        RequestDeleteButton.IsEnabled = vm?.SelectedProfile is not null;
    }

    private void OnProfileSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateDeleteAvailability(DataContext as MainWindowViewModel);
        HideDeleteConfirm();
    }

    private void OnRequestDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel { SelectedProfile: not null })
        {
            return;
        }

        DeleteConfirmBar.Visibility = Visibility.Visible;
        if (MotionSettings.IsReducedMotion)
        {
            DeleteConfirmBar.Opacity = 1.0;
            DeleteConfirmShift.Y = 0;
            return;
        }

        var ease = new QuarticEase { EasingMode = EasingMode.EaseOut };
        DeleteConfirmBar.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(MotionSettings.Switch)) { EasingFunction = ease });
        DeleteConfirmShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-6.0, 0.0, TimeSpan.FromMilliseconds(MotionSettings.Navigate)) { EasingFunction = ease });
    }

    private void OnCancelDeleteClicked(object sender, RoutedEventArgs e) {
        HideDeleteConfirm();
        RequestDeleteButton.Focus();
    }

    private void OnConfirmDeleteClicked(object sender, RoutedEventArgs e) => HideDeleteConfirm();

    private void HideDeleteConfirm()
    {
        if (DeleteConfirmBar.Visibility != Visibility.Visible)
        {
            return;
        }

        if (MotionSettings.IsReducedMotion)
        {
            DeleteConfirmBar.Visibility = Visibility.Collapsed;
            DeleteConfirmBar.Opacity = 0.0;
            return;
        }

        var fade = new DoubleAnimation(DeleteConfirmBar.Opacity, 0.0, TimeSpan.FromMilliseconds(160));
        fade.Completed += (_, _) => DeleteConfirmBar.Visibility = Visibility.Collapsed;
        DeleteConfirmBar.BeginAnimation(OpacityProperty, fade);
    }
}

public sealed class ProfileDeviceNameConverter : System.Windows.Data.IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        => values is [string id, IReadOnlyDictionary<string, string> names] && names.TryGetValue(id, out var name)
            ? name : "Unavailable output";

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, System.Globalization.CultureInfo culture)
        => throw new NotSupportedException();
}
