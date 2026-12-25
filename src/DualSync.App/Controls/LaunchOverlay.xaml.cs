using System.Windows;
using System.Windows.Media.Animation;
using DualSync.App.Animations;

namespace DualSync.App.Controls;

/// <summary>
/// Non-blocking ~950 ms launch sequence: background illuminates, DualSync logo fades in,
/// two audio waves converge with a ring burst, then emblem glides toward the sidebar while
/// revealing the dashboard underneath. Never delays app initialization.
/// </summary>
public partial class LaunchOverlay : System.Windows.Controls.UserControl
{
    private bool _played;

    public LaunchOverlay()
    {
        InitializeComponent();
    }

    public event EventHandler? SequenceCompleted;

    public void Play()
    {
        if (_played)
        {
            return;
        }
        _played = true;

        if (MotionSettings.IsReducedMotion)
        {
            Visibility = Visibility.Collapsed;
            SequenceCompleted?.Invoke(this, EventArgs.Empty);
            return;
        }

        Visibility = Visibility.Visible;
        var outQuart = new QuarticEase { EasingMode = EasingMode.EaseOut };
        var inOutCubic = new CubicEase { EasingMode = EasingMode.EaseInOut };

        // 1. Background illumination.
        GlowEllipse.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(520)) { EasingFunction = outQuart });

        // 2. Converging violet & blue audio waves (0 -> 480 ms).
        var waveFade = new DoubleAnimationUsingKeyFrames();
        waveFade.KeyFrames.Add(new LinearDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        waveFade.KeyFrames.Add(new LinearDoubleKeyFrame(0.95, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180))));
        waveFade.KeyFrames.Add(new LinearDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(540))));
        LeftWave.BeginAnimation(OpacityProperty, waveFade);
        RightWave.BeginAnimation(OpacityProperty, waveFade);

        LeftWaveShift.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty,
            new DoubleAnimation(-65.0, 0.0, TimeSpan.FromMilliseconds(460)) { EasingFunction = inOutCubic });
        RightWaveShift.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty,
            new DoubleAnimation(65.0, 0.0, TimeSpan.FromMilliseconds(460)) { EasingFunction = inOutCubic });

        // 3. Logo fade/scale in (120 -> 500 ms).
        LogoLockup.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(340))
            {
                BeginTime = TimeSpan.FromMilliseconds(120),
                EasingFunction = outQuart
            });
        LogoScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.86, 1.0, TimeSpan.FromMilliseconds(380))
            {
                BeginTime = TimeSpan.FromMilliseconds(120),
                EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.25 }
            });
        LogoScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.86, 1.0, TimeSpan.FromMilliseconds(380))
            {
                BeginTime = TimeSpan.FromMilliseconds(120),
                EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.25 }
            });
        LogoShift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
            new DoubleAnimation(10.0, 0.0, TimeSpan.FromMilliseconds(360))
            {
                BeginTime = TimeSpan.FromMilliseconds(120),
                EasingFunction = outQuart
            });

        // 4. Convergence ring flash (400 -> 820 ms).
        var ringFade = new DoubleAnimationUsingKeyFrames();
        ringFade.KeyFrames.Add(new LinearDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(380))));
        ringFade.KeyFrames.Add(new LinearDoubleKeyFrame(0.75, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(470))));
        ringFade.KeyFrames.Add(new LinearDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(820))));
        ConvergeRing.BeginAnimation(OpacityProperty, ringFade);

        var ringExpand = new DoubleAnimation(0.65, 2.35, TimeSpan.FromMilliseconds(440))
        {
            BeginTime = TimeSpan.FromMilliseconds(380),
            EasingFunction = outQuart
        };
        ConvergeRingScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, ringExpand);
        ConvergeRingScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, ringExpand);

        // 5. Glide emblem toward top-left sidebar while fading overlay away (620 -> 960 ms).
        var glideDuration = TimeSpan.FromMilliseconds(340);
        LogoShift.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty,
            new DoubleAnimation(0.0, -360.0, glideDuration) { BeginTime = TimeSpan.FromMilliseconds(600), EasingFunction = inOutCubic });
        LogoShift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
            new DoubleAnimation(0.0, -250.0, glideDuration) { BeginTime = TimeSpan.FromMilliseconds(600), EasingFunction = inOutCubic });
        LogoScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty,
            new DoubleAnimation(1.0, 0.56, glideDuration) { BeginTime = TimeSpan.FromMilliseconds(600), EasingFunction = inOutCubic });
        LogoScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty,
            new DoubleAnimation(1.0, 0.56, glideDuration) { BeginTime = TimeSpan.FromMilliseconds(600), EasingFunction = inOutCubic });

        var overlayFade = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(360))
        {
            BeginTime = TimeSpan.FromMilliseconds(620),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        overlayFade.Completed += (_, _) =>
        {
            Visibility = Visibility.Collapsed;
            SequenceCompleted?.Invoke(this, EventArgs.Empty);
        };
        BeginAnimation(OpacityProperty, overlayFade);
    }
}
