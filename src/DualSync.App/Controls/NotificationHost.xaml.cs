using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using DualSync.App.Animations;
using MediaBrushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Orientation = System.Windows.Controls.Orientation;

namespace DualSync.App.Controls;

public enum ToastSeverity
{
    Info,
    Success,
    Warning,
    Error
}

/// <summary>
/// Floating frosted-glass notification stack with slide+fade entrance,
/// auto-dismiss progress hairline (pauses on hover), and expandable error details.
/// </summary>
public partial class NotificationHost : System.Windows.Controls.UserControl
{
    private const int MaxVisibleToasts = 4;

    public NotificationHost()
    {
        InitializeComponent();
    }

    public void Show(
        string title,
        string? message = null,
        ToastSeverity severity = ToastSeverity.Info,
        string? details = null,
        TimeSpan? autoDismiss = null)
    {
        var key = (title, message, severity, details);
        if (ToastStack.Children.OfType<Border>().Any(item => Equals(item.Tag, key))) return;

        while (ToastStack.Children.Count >= MaxVisibleToasts)
        {
            ToastStack.Children.RemoveAt(0);
        }

        var accentColor = severity switch
        {
            ToastSeverity.Success => Color.FromRgb(0x34, 0xD3, 0x99),
            ToastSeverity.Warning => Color.FromRgb(0xFB, 0xBF, 0x24),
            ToastSeverity.Error => Color.FromRgb(0xFB, 0x71, 0x85),
            _ => Color.FromRgb(0x38, 0xBD, 0xF8)
        };
        var iconGeo = severity switch
        {
            ToastSeverity.Success => StatusIcons.Check,
            ToastSeverity.Warning => StatusIcons.Warning,
            ToastSeverity.Error => StatusIcons.Warning,
            _ => StatusIcons.Info
        };

        var accentBrush = new SolidColorBrush(accentColor);
        var card = new Border
        {
            CornerRadius = new CornerRadius(14),
            Margin = new Thickness(0, 8, 0, 0),
            Background = new SolidColorBrush(Color.FromArgb(0xEC, 0x18, 0x1D, 0x2B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, accentColor.R, accentColor.G, accentColor.B)),
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Opacity = 0.0,
            Tag = key,
            RenderTransform = new TranslateTransform(0, 6),
            MinWidth = 280,
            MaxWidth = 370
        };

        var outerGrid = new Grid();
        outerGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        outerGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2) });

        var contentGrid = new Grid { Margin = new Thickness(13, 11, 10, 11) };
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var iconBadge = new Border
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(13),
            Background = new SolidColorBrush(Color.FromArgb(0x28, accentColor.R, accentColor.G, accentColor.B)),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 1, 10, 0),
            Child = new Path
            {
                Data = iconGeo,
                Stroke = accentBrush,
                StrokeThickness = 2.0,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(6)
            }
        };
        Grid.SetColumn(iconBadge, 0);
        contentGrid.Children.Add(iconBadge);

        var bodyStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        bodyStack.Children.Add(new TextBlock
        {
            Text = title,
            FontWeight = FontWeights.SemiBold,
            FontSize = 13,
            Foreground = new SolidColorBrush(Color.FromRgb(0xF5, 0xF7, 0xFC)),
            TextWrapping = TextWrapping.Wrap
        });

        if (!string.IsNullOrWhiteSpace(message))
        {
            bodyStack.Children.Add(new TextBlock
            {
                Text = message,
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(0xA7, 0xB0, 0xC5)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0)
            });
        }

        if (!string.IsNullOrWhiteSpace(details))
        {
            var detailsBox = new Border
            {
                Visibility = Visibility.Collapsed,
                Background = new SolidColorBrush(Color.FromArgb(0x66, 0x0B, 0x0E, 0x15)),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 6, 0, 0),
                Child = new TextBlock
                {
                    Text = details,
                    FontSize = 11,
                    FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas, Segoe UI"),
                    Foreground = new SolidColorBrush(Color.FromRgb(0xC2, 0xCA, 0xDC)),
                    TextWrapping = TextWrapping.Wrap
                }
            };
            var toggleButton = new System.Windows.Controls.Button
            {
                Content = "Show details",
                Background = MediaBrushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = accentBrush,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(0, 4, 0, 0),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            toggleButton.Click += (_, _) =>
            {
                var expand = detailsBox.Visibility != Visibility.Visible;
                detailsBox.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;
                toggleButton.Content = expand ? "Hide details" : "Show details";
            };
            bodyStack.Children.Add(toggleButton);
            bodyStack.Children.Add(detailsBox);
        }

        Grid.SetColumn(bodyStack, 1);
        contentGrid.Children.Add(bodyStack);

        var closeBtn = new System.Windows.Controls.Button
        {
            Width = 22,
            Height = 22,
            Margin = new Thickness(6, 0, 0, 0),
            Background = MediaBrushes.Transparent,
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Top,
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = "Dismiss",
            Content = new Path
            {
                Data = StatusIcons.Close,
                Stroke = new SolidColorBrush(Color.FromRgb(0x88, 0x93, 0xAB)),
                StrokeThickness = 1.8,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(5)
            }
        };
        closeBtn.Click += (_, _) => DismissCard(card);
        Grid.SetColumn(closeBtn, 2);
        contentGrid.Children.Add(closeBtn);

        Grid.SetRow(contentGrid, 0);
        outerGrid.Children.Add(contentGrid);

        var progressBar = new Border
        {
            Height = 2,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
            Background = accentBrush,
            Opacity = 0.65,
            Width = 0
        };
        Grid.SetRow(progressBar, 1);
        outerGrid.Children.Add(progressBar);

        card.Child = outerGrid;
        ToastStack.Children.Add(card);

        // Brief lift on arrival.
        if (!MotionSettings.CanAnimate)
        {
            card.Opacity = 1.0;
            ((TranslateTransform)card.RenderTransform).Y = 0;
        }
        else
        {
            var ease = new QuarticEase { EasingMode = EasingMode.EaseOut };
            card.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(MotionSettings.Switch)) { EasingFunction = ease });
            ((TranslateTransform)card.RenderTransform).BeginAnimation(
                TranslateTransform.YProperty,
                new DoubleAnimation(6.0, 0.0, TimeSpan.FromMilliseconds(MotionSettings.Switch)) { EasingFunction = ease });
        }

        var duration = autoDismiss ?? (severity == ToastSeverity.Error ? TimeSpan.Zero : TimeSpan.FromSeconds(4.2));
        if (duration > TimeSpan.Zero)
        {
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = duration };
            card.Unloaded += (_, _) => timer.Stop();
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                DismissCard(card);
            };
            card.MouseEnter += (_, _) =>
            {
                timer.Stop();
                progressBar.BeginAnimation(WidthProperty, null);
                progressBar.Width = 0;
            };
            card.MouseLeave += (_, _) =>
            {
                if (ToastStack.Children.Contains(card))
                {
                    timer.Interval = TimeSpan.FromSeconds(2.5);
                    timer.Start();
                }
            };
            card.Loaded += (_, _) =>
            {
                if (MotionSettings.CanAnimate)
                {
                    progressBar.Width = card.ActualWidth;
                    progressBar.BeginAnimation(WidthProperty,
                        new DoubleAnimation(card.ActualWidth, 0.0, duration));
                }
            };
            timer.Start();
        }
    }

    public void DismissAll()
    {
        foreach (var child in ToastStack.Children.OfType<Border>().ToArray())
        {
            DismissCard(child);
        }
    }

    private void DismissCard(Border card)
    {
        if (!ToastStack.Children.Contains(card))
        {
            return;
        }

        if (!MotionSettings.CanAnimate)
        {
            ToastStack.Children.Remove(card);
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(card.Opacity, 0.0, TimeSpan.FromMilliseconds(MotionSettings.Switch)) { EasingFunction = ease };
        fade.Completed += (_, _) => ToastStack.Children.Remove(card);
        card.BeginAnimation(OpacityProperty, fade);
        if (card.RenderTransform is TranslateTransform tr)
        {
            tr.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(tr.Y, 4.0, TimeSpan.FromMilliseconds(MotionSettings.Switch)) { EasingFunction = ease });
        }
    }
}
