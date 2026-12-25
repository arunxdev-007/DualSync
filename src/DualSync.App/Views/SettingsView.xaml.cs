using System.Windows;
using System.Windows.Controls;
using DualSync.App.Animations;
using DualSync.App.ViewModels;

namespace DualSync.App.Views;

public partial class SettingsView : System.Windows.Controls.UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        Loaded += (_, _) => HighlightSelectedTheme();
        ThemeManager.ThemeChanged += (_, _) => HighlightSelectedTheme();
    }

    public ScrollViewer Scroller => PageScroller;

    public FrameworkElement Header => HeaderBlock;

    private void OnThemeClicked(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: string tag } &&
            Enum.TryParse<DualSyncAccentTheme>(tag, out var theme))
        {
            if (DataContext is MainWindowViewModel vm)
            {
                vm.AccentTheme = theme;
            }
            else
            {
                ThemeManager.ApplyTheme(theme, animate: true, persist: true);
            }
        }
    }

    private void HighlightSelectedTheme()
    {
        var activeName = ThemeManager.CurrentTheme.ToString();
        foreach (var child in ThemeSwatches.Children.OfType<System.Windows.Controls.Button>())
        {
            var isSelected = string.Equals(child.Tag as string, activeName, StringComparison.Ordinal);
            child.BorderThickness = new Thickness(isSelected ? 1.6 : 1.0);
            child.SetResourceReference(
                System.Windows.Controls.Control.BorderBrushProperty,
                isSelected ? "AccentPrimaryLightBrush" : "LineBrush");
            child.SetResourceReference(
                System.Windows.Controls.Control.BackgroundProperty,
                isSelected ? "AccentSoftFillBrush" : "PanelBrush");
        }
    }
}
