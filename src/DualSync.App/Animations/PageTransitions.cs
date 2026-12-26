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
        // One direction across the tab strip. The content itself keeps its scale.
        const double x = 8;
        const int duration = MotionSettings.Navigate;

        if (outgoing is not null)
        {
            System.Windows.Controls.Panel.SetZIndex(outgoing, 0);
            var exit = new DoubleAnimation(outgoing.Opacity, 0, TimeSpan.FromMilliseconds(MotionSettings.Hover))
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
            drift.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(drift.X, -4 * direction, TimeSpan.FromMilliseconds(MotionSettings.Hover)));
        }

        System.Windows.Controls.Panel.SetZIndex(incoming, 1);
        var shift = DeviceAnimations.EnsureTranslateTransform(incoming);
        var startX = reversing ? shift.X : x * direction;
        var opacity = reversing ? incoming.Opacity : 0;
        ResetVisual(incoming);
        incoming.Visibility = Visibility.Visible;
        incoming.BeginAnimation(UIElement.OpacityProperty, Settle(opacity, 1, MotionSettings.Switch));
        shift.BeginAnimation(TranslateTransform.XProperty, Settle(startX, 0, duration));
    }

    private static DoubleAnimation Settle(double from, double to, int milliseconds) =>
        new(from, to, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };

    public static void MoveNavigationIndicator(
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

        var slot = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(activeNavItem);
        var target = slot.Top + (slot.Height - indicator.Height) / 2;
        var offset = DeviceAnimations.EnsureTranslateTransform(indicator);
        var from = offset.Y;
        offset.Y = target;
        offset.BeginAnimation(TranslateTransform.YProperty, animate && !MotionSettings.IsReducedMotion
            ? Settle(from, target, MotionSettings.Navigate) : null);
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
