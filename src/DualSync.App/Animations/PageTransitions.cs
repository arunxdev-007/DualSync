using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DualSync.App.ViewModels;

namespace DualSync.App.Animations;

/// <summary>
/// Orchestrates 350 ms depth-aware cross-page transitions, independent page title motion,
/// animated sidebar selection pill gliding, and per-section scroll position restoration.
/// </summary>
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

        if (!animate || MotionSettings.IsReducedMotion)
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

        // Animate outgoing page slightly back & faded out.
        if (outgoing is not null && outgoing != incoming)
        {
            var outTranslate = DeviceAnimations.EnsureTranslateTransform(outgoing);
            var outScale = DeviceAnimations.EnsureScaleTransform(outgoing);
            var outDuration = TimeSpan.FromMilliseconds(160);
            var outEase = new CubicEase { EasingMode = EasingMode.EaseIn };

            var outFade = new DoubleAnimation(0.0, outDuration) { EasingFunction = outEase };
            outFade.Completed += (_, _) =>
            {
                if (_activeSection != FindKey(outgoing) && version == _transitionVersion)
                {
                    outgoing.Visibility = Visibility.Collapsed;
                }
            };
            outgoing.BeginAnimation(UIElement.OpacityProperty, outFade, HandoffBehavior.SnapshotAndReplace);
            outTranslate.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(-8.0, outDuration) { EasingFunction = outEase }, HandoffBehavior.SnapshotAndReplace);
            outScale.BeginAnimation(ScaleTransform.ScaleXProperty,
                new DoubleAnimation(0.985, outDuration) { EasingFunction = outEase }, HandoffBehavior.SnapshotAndReplace);
            outScale.BeginAnimation(ScaleTransform.ScaleYProperty,
                new DoubleAnimation(0.985, outDuration) { EasingFunction = outEase }, HandoffBehavior.SnapshotAndReplace);
        }

        // Animate incoming page with gentle depth & deceleration (350 ms).
        incoming.Visibility = Visibility.Visible;
        incoming.Opacity = 0.0;
        var inTranslate = DeviceAnimations.EnsureTranslateTransform(incoming);
        var inScale = DeviceAnimations.EnsureScaleTransform(incoming);
        inTranslate.Y = 14.0;
        inScale.ScaleX = 0.988;
        inScale.ScaleY = 0.988;

        var inDuration = TimeSpan.FromMilliseconds(240);
        var inDelay = outgoing is null ? TimeSpan.Zero : TimeSpan.FromMilliseconds(25);
        var inEase = new QuarticEase { EasingMode = EasingMode.EaseOut };

        incoming.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0.0, 1.0, inDuration) { BeginTime = inDelay, EasingFunction = inEase },
            HandoffBehavior.SnapshotAndReplace);
        inTranslate.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(14.0, 0.0, inDuration) { BeginTime = inDelay, EasingFunction = inEase },
            HandoffBehavior.SnapshotAndReplace);
        inScale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.988, 1.0, inDuration) { BeginTime = inDelay, EasingFunction = inEase },
            HandoffBehavior.SnapshotAndReplace);
        inScale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.988, 1.0, inDuration) { BeginTime = inDelay, EasingFunction = inEase },
            HandoffBehavior.SnapshotAndReplace);

        // Animate page header independently for editorial parallax feel.
        if (_headers.TryGetValue(nextSection, out var header) && header is not null)
        {
            var headerTranslate = DeviceAnimations.EnsureTranslateTransform(header);
            header.Opacity = 0.0;
            headerTranslate.Y = 10.0;
            header.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(220))
                {
                    BeginTime = TimeSpan.FromMilliseconds(40),
                    EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
                },
                HandoffBehavior.SnapshotAndReplace);
            headerTranslate.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(10.0, 0.0, TimeSpan.FromMilliseconds(220))
                {
                    BeginTime = TimeSpan.FromMilliseconds(40),
                    EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
                },
                HandoffBehavior.SnapshotAndReplace);
        }
    }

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

        var transform = activeNavItem.TransformToAncestor(relativeContainer);
        var position = transform.Transform(new System.Windows.Point(0, 0));
        var targetY = position.Y;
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

        var duration = TimeSpan.FromMilliseconds(280);
        var spring = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.2 };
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
