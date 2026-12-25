using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DualSync.App.ViewModels;

namespace DualSync.App.Animations;

/// <summary>Interruptible render-only transitions. One page accepts input at a time.</summary>
public sealed class PageTransitions
{
    private readonly Dictionary<MainSection, FrameworkElement> _pages = [];
    private readonly Dictionary<MainSection, ScrollViewer?> _scrollers = [];
    private readonly Dictionary<MainSection, double> _scrollOffsets = [];
    private readonly Dictionary<MainSection, FrameworkElement?> _headers = [];
    private MainSection? _activeSection;
    private int _transitionVersion;

    public void RegisterPage(
        MainSection section,
        FrameworkElement page,
        ScrollViewer? scroller = null,
        FrameworkElement? header = null)
    {
        ArgumentNullException.ThrowIfNull(page);
        _pages[section] = page;
        _scrollers[section] = scroller;
        _headers[section] = header;
        page.Visibility = Visibility.Collapsed;
        page.RenderTransformOrigin = new System.Windows.Point(0.5, 0.25);
        DeviceAnimations.EnsureScaleTransform(page);
        DeviceAnimations.EnsureTranslateTransform(page);
    }

    public void ShowInitial(MainSection section)
    {
        ++_transitionVersion;
        _activeSection = section;
        foreach (var (key, page) in _pages)
        {
            ResetVisual(page);
            if (_headers.TryGetValue(key, out var header) && header is not null)
            {
                ResetVisual(header);
            }
            page.IsEnabled = key == section;
            page.IsHitTestVisible = key == section;
            page.Visibility = key == section ? Visibility.Visible : Visibility.Collapsed;
            page.Opacity = key == section ? 1.0 : 0.0;
        }
    }

    private static void ResetVisual(FrameworkElement element)
    {
        element.BeginAnimation(UIElement.OpacityProperty, null);
        element.Opacity = 1;
        var translate = DeviceAnimations.EnsureTranslateTransform(element);
        translate.BeginAnimation(TranslateTransform.XProperty, null);
        translate.X = 0;
        translate.BeginAnimation(TranslateTransform.YProperty, null);
        translate.Y = 0;
        var scale = DeviceAnimations.EnsureScaleTransform(element);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        scale.ScaleX = scale.ScaleY = 1;
    }

    public void TransitionTo(MainSection nextSection, bool animate = true)
    {
        if (!_pages.TryGetValue(nextSection, out var incoming))
        {
            return;
        }

        if (_activeSection == nextSection)
        {
            return;
        }

        var version = ++_transitionVersion;
        FrameworkElement? outgoing = null;
        if (_activeSection is { } prev && _pages.TryGetValue(prev, out var prevPage))
        {
            outgoing = prevPage;
            if (_scrollers.TryGetValue(prev, out var prevScroller) && prevScroller is not null)
            {
                _scrollOffsets[prev] = prevScroller.VerticalOffset;
            }
        }

        _activeSection = nextSection;
        foreach (var (key, page) in _pages)
        {
            page.IsEnabled = key == nextSection;
            page.IsHitTestVisible = key == nextSection;
        }

        // Restore previous scroll offset for the incoming section.
        if (_scrollers.TryGetValue(nextSection, out var nextScroller) && nextScroller is not null)
        {
            var offset = _scrollOffsets.TryGetValue(nextSection, out var saved) ? saved : 0.0;
            nextScroller.ScrollToVerticalOffset(offset);
        }

        if (!animate || MotionSettings.IsReducedMotion || !MotionSettings.IsWindowActive)
        {
            ShowInitial(nextSection);
            return;
        }

        // Hide any unrelated pages immediately.
        foreach (var (key, page) in _pages)
        {
            if (key != nextSection && page != outgoing)
            {
                page.Visibility = Visibility.Collapsed;
                ResetVisual(page);
                page.Opacity = 0.0;
            }
        }

        // On reversal, start from the currently rendered position instead of snapping back.
        var reversing = incoming.Visibility == Visibility.Visible;
        var direction = outgoing is null || FindKey(outgoing) < nextSection ? 1 : -1;
        var (x, y, zoom, duration) = nextSection switch
        {
            MainSection.Overview => (0d, 4d, 0.978, 340),
            MainSection.Devices => (22d, 0d, 1d, 290),
            MainSection.Synchronization => (0d, 15d, 0.993, 310),
            MainSection.Profiles => (-14d, 6d, 1d, 300),
            MainSection.Diagnostics => (0d, -9d, 1d, 235),
            MainSection.Settings => (10d, 8d, 0.99, 320),
            _ => (0d, 8d, 1d, 260)
        };

        if (outgoing is not null)
        {
            System.Windows.Controls.Panel.SetZIndex(outgoing, 0);
            var exit = new DoubleAnimation(outgoing.Opacity, 0, TimeSpan.FromMilliseconds(125))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            exit.Completed += (_, _) =>
            {
                if (version != _transitionVersion) return;
                outgoing.Visibility = Visibility.Collapsed;
                ResetVisual(outgoing);
            };
            outgoing.BeginAnimation(UIElement.OpacityProperty, exit);
            var drift = DeviceAnimations.EnsureTranslateTransform(outgoing);
            drift.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(drift.Y, -7 * direction, TimeSpan.FromMilliseconds(145)));
        }

        System.Windows.Controls.Panel.SetZIndex(incoming, 1);
        var shift = DeviceAnimations.EnsureTranslateTransform(incoming);
        var scale = DeviceAnimations.EnsureScaleTransform(incoming);
        var startX = reversing ? shift.X : x * direction;
        var startY = reversing ? shift.Y : y;
        var startZoom = reversing ? scale.ScaleX : zoom;
        var opacity = reversing ? incoming.Opacity : 0;
        ResetVisual(incoming);
        incoming.Visibility = Visibility.Visible;
        incoming.BeginAnimation(UIElement.OpacityProperty, Settle(opacity, 1, 190));
        shift.BeginAnimation(TranslateTransform.XProperty, Settle(startX, 0, duration));
        shift.BeginAnimation(TranslateTransform.YProperty, Settle(startY, 0, duration));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, Settle(startZoom, 1, duration));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, Settle(startZoom, 1, duration));

        if (!reversing && _headers[nextSection] is { } title)
        {
            ResetVisual(title);
            var headerMotion = DeviceAnimations.EnsureTranslateTransform(title);
            headerMotion.BeginAnimation(TranslateTransform.XProperty, Settle(-x * direction * 0.55, 0, 255));
            headerMotion.BeginAnimation(TranslateTransform.YProperty, Settle(-y * 0.5, 0, 255));
            // Cards trail the heading in reading order. Skip rows above the restored viewport.
            if (title.Parent is StackPanel stack && _scrollers[nextSection]?.VerticalOffset is not > 1)
            {
                var index = 0;
                foreach (var card in stack.Children.OfType<FrameworkElement>())
                {
                    if (card == title || card.Visibility != Visibility.Visible) continue;
                    var offset = DeviceAnimations.EnsureTranslateTransform(card);
                    var distance = Math.Min(16, 5 + 3 * index);
                    offset.BeginAnimation(TranslateTransform.YProperty, Settle(distance, 0, 260 + index * 26));
                    if (++index >= 5) break;
                }
            }
        }
    }

    private static DoubleAnimation Settle(double from, double to, int milliseconds) =>
        new(from, to, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };

    public static void MoveSidebarIndicator(
        FrameworkElement indicator,
        FrameworkElement activeNavItem,
        FrameworkElement relativeContainer,
        bool animate = true)
    {
        ArgumentNullException.ThrowIfNull(indicator);
        ArgumentNullException.ThrowIfNull(activeNavItem);
        ArgumentNullException.ThrowIfNull(relativeContainer);

        if (!activeNavItem.IsLoaded || !relativeContainer.IsLoaded)
        {
            return;
        }

        // The button can be compressed by a pointer press. Its center stays anchored.
        var center = activeNavItem.TranslatePoint(new System.Windows.Point(0, activeNavItem.ActualHeight / 2), relativeContainer);
        var targetY = center.Y - activeNavItem.ActualHeight / 2 - DeviceAnimations.EnsureTranslateTransform(activeNavItem).Y;
        var targetHeight = activeNavItem.ActualHeight;

        var indicatorTranslate = DeviceAnimations.EnsureTranslateTransform(indicator);
        if (!animate || MotionSettings.IsReducedMotion)
        {
            indicatorTranslate.BeginAnimation(TranslateTransform.YProperty, null);
            indicator.BeginAnimation(FrameworkElement.HeightProperty, null);
            indicatorTranslate.Y = targetY;
            if (targetHeight > 0)
            {
                indicator.Height = targetHeight;
            }
            return;
        }

        var duration = TimeSpan.FromMilliseconds(Math.Clamp(195 + Math.Abs(targetY - indicatorTranslate.Y) * 0.42, 190, 315));
        var spring = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.12 };
        indicatorTranslate.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(targetY, duration) { EasingFunction = spring },
            HandoffBehavior.SnapshotAndReplace);
        if (targetHeight > 0)
        {
            indicator.BeginAnimation(FrameworkElement.HeightProperty,
                new DoubleAnimation(targetHeight, duration) { EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut } },
                HandoffBehavior.SnapshotAndReplace);
        }
    }

    private MainSection? FindKey(FrameworkElement element)
    {
        foreach (var (key, value) in _pages)
        {
            if (ReferenceEquals(value, element))
            {
                return key;
            }
        }

        return null;
    }
}
