using System.Windows;

namespace DualSync.App.Animations;

/// <summary>
/// Centralizes motion policy, Windows reduced-motion awareness, and window activity pausing
/// so visual animations remain responsive and respect user preferences without touching audio threads.
/// </summary>
public static class MotionSettings
{
    // Milliseconds. Keep direct manipulation independent from presentation timing.
    public const int Press = 70;
    public const int Hover = 100;
    public const int Reset = 140;
    public const int Switch = 160;
    public const int Accent = 180;
    public const int Navigate = 200;
    public const int Portrait = 320;
    public const int OpenDevice = 380;
    public const int ReturnDevice = 280;
    public static bool CanAnimate => IsWindowActive && !IsReducedMotion;

    private static bool _userReducedMotion;
    private static bool _windowActive = true;

    public static event EventHandler? Changed;

    public static bool SystemReducedMotion => !SystemParameters.ClientAreaAnimation;

    public static bool UserReducedMotion
    {
        get => _userReducedMotion;
        set
        {
            if (_userReducedMotion == value)
            {
                return;
            }

            _userReducedMotion = value;
            Changed?.Invoke(null, EventArgs.Empty);
        }
    }

    public static bool IsReducedMotion => _userReducedMotion || SystemReducedMotion;

    public static bool IsWindowActive
    {
        get => _windowActive;
        set
        {
            if (_windowActive == value)
            {
                return;
            }

            _windowActive = value;
            Changed?.Invoke(null, EventArgs.Empty);
        }
    }

    public static TimeSpan Duration(double milliseconds) =>
        IsReducedMotion ? TimeSpan.Zero : TimeSpan.FromMilliseconds(milliseconds);

    public static System.Windows.Duration WpfDuration(double milliseconds) =>
        new(Duration(milliseconds));

    public static TimeSpan Delay(double milliseconds) =>
        IsReducedMotion ? TimeSpan.Zero : TimeSpan.FromMilliseconds(milliseconds);
}
