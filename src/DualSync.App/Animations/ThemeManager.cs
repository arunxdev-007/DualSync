using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Application = System.Windows.Application;
using Color = System.Windows.Media.Color;

namespace DualSync.App.Animations;

public enum DualSyncAccentTheme
{
    ElectricViolet,
    OceanBlue,
    EmeraldPulse,
    AmberStudio
}

public sealed record AccentPalette(
    DualSyncAccentTheme Id,
    string DisplayName,
    Color Primary,
    Color PrimaryLight,
    Color Secondary,
    Color SecondaryLight);

/// <summary>
/// Manages smooth color-animated accent theme switching and UI-only preferences
/// (stored separately from SQLite audio settings so existing schema/tests remain untouched).
/// </summary>
public static class ThemeManager
{
    private static readonly string PreferencesPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DualSync",
        "ui-preferences.json");

    public static IReadOnlyList<AccentPalette> Palettes { get; } =
    [
        new(DualSyncAccentTheme.ElectricViolet, "Electric Violet",
            Color.FromRgb(0x8B, 0x5C, 0xF6), Color.FromRgb(0xA7, 0x8B, 0xFA),
            Color.FromRgb(0x3B, 0x82, 0xF6), Color.FromRgb(0x60, 0xA5, 0xFA)),
        new(DualSyncAccentTheme.OceanBlue, "Ocean Blue",
            Color.FromRgb(0x0E, 0xA5, 0xE9), Color.FromRgb(0x38, 0xBD, 0xF8),
            Color.FromRgb(0x63, 0x66, 0xF1), Color.FromRgb(0x81, 0x8C, 0xF8)),
        new(DualSyncAccentTheme.EmeraldPulse, "Emerald Pulse",
            Color.FromRgb(0x10, 0xB9, 0x81), Color.FromRgb(0x34, 0xD3, 0x99),
            Color.FromRgb(0x06, 0xB6, 0xD4), Color.FromRgb(0x22, 0xD3, 0xEE)),
        new(DualSyncAccentTheme.AmberStudio, "Amber Studio",
            Color.FromRgb(0xF5, 0x9E, 0x0B), Color.FromRgb(0xFB, 0xBF, 0x24),
            Color.FromRgb(0xEC, 0x48, 0x99), Color.FromRgb(0xF4, 0x72, 0xB6))
    ];

    public static DualSyncAccentTheme CurrentTheme { get; private set; } = DualSyncAccentTheme.ElectricViolet;

    public static AccentPalette CurrentPalette => GetPalette(CurrentTheme);

    public static event EventHandler? ThemeChanged;

    public static AccentPalette GetPalette(DualSyncAccentTheme theme) =>
        Palettes.FirstOrDefault(p => p.Id == theme) ?? Palettes[0];

    public static void LoadPreferences()
    {
        try
        {
            ApplyTheme(CurrentTheme, animate: false, persist: false);
            if (!File.Exists(PreferencesPath))
            {
                return;
            }

            var json = File.ReadAllText(PreferencesPath);
            var prefs = JsonSerializer.Deserialize<UiPreferencesDto>(json);
            if (prefs is null)
            {
                return;
            }

            MotionSettings.UserReducedMotion = prefs.ReduceMotion;
            if (Enum.TryParse<DualSyncAccentTheme>(prefs.AccentTheme, out var theme))
            {
                ApplyTheme(theme, animate: false, persist: false);
            }
        }
        catch (IOException)
        {
            // Ignore unreadable preference file; defaults apply safely.
        }
        catch (JsonException)
        {
            // Ignore corrupted preference file; defaults apply safely.
        }
        catch (UnauthorizedAccessException)
        {
            // Ignore denied access; defaults apply safely.
        }
    }

    public static void SavePreferences()
    {
        try
        {
            var directory = Path.GetDirectoryName(PreferencesPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var dto = new UiPreferencesDto(CurrentTheme.ToString(), MotionSettings.UserReducedMotion);
            File.WriteAllText(PreferencesPath, JsonSerializer.Serialize(dto));
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public static void ApplyTheme(DualSyncAccentTheme theme, bool animate = true, bool persist = true)
    {
        CurrentTheme = theme;
        var palette = GetPalette(theme);
        var resources = Application.Current?.Resources;
        if (resources is null)
        {
            return;
        }

        var duration = animate && !MotionSettings.IsReducedMotion
            ? TimeSpan.FromMilliseconds(220)
            : TimeSpan.Zero;

        // A low-strength tint keeps neutral surfaces legible while reflecting the selection.
        Color Surface(int level) => Color.FromRgb(
            (byte)(level + palette.Primary.R / 22),
            (byte)(level + palette.Primary.G / 22),
            (byte)(level + palette.Primary.B / 22));
        AnimateSolidBrush(resources, "CanvasBackgroundBrush", Surface(13), duration);
        AnimateSolidBrush(resources, "RailBrush", Surface(19), duration);
        AnimateSolidBrush(resources, "GlassSurfaceBrush", Surface(24), duration);
        AnimateSolidBrush(resources, "GlassSurfaceSubtleBrush", Surface(21), duration);
        AnimateSolidBrush(resources, "AccentPrimaryBrush", palette.Primary, duration);
        AnimateSolidBrush(resources, "AccentPrimaryLightBrush", palette.PrimaryLight, duration);
        AnimateSolidBrush(resources, "AccentSecondaryBrush", palette.Secondary, duration);
        AnimateSolidBrush(resources, "AccentSecondaryLightBrush", palette.SecondaryLight, duration);
        AnimateSolidBrush(resources, "AccentGlowBrush", WithAlpha(palette.Primary, 0x44), duration);
        AnimateSolidBrush(resources, "AccentSecondaryGlowBrush", WithAlpha(palette.Secondary, 0x33), duration);

        AnimateGradient(resources, "AccentGradientBrush", palette.PrimaryLight, palette.PrimaryLight, duration);
        AnimateGradient(resources, "AccentGradientHorizontalBrush", palette.Primary, palette.SecondaryLight, duration);
        AnimateGradient(resources, "AccentSoftFillBrush", WithAlpha(palette.Primary, 0x38), WithAlpha(palette.Primary, 0x24), duration);
        AnimateGradient(resources, "AccentBorderBrush", WithAlpha(palette.PrimaryLight, 0x90), WithAlpha(palette.SecondaryLight, 0x80), duration);
        AnimateGradient(resources, "AmbientPrimaryGlowBrush", WithAlpha(palette.Primary, 0x2C), WithAlpha(palette.Primary, 0x00), duration);
        AnimateGradient(resources, "AmbientSecondaryGlowBrush", WithAlpha(palette.Secondary, 0x24), WithAlpha(palette.Secondary, 0x00), duration);

        if (persist)
        {
            SavePreferences();
        }

        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    private static Color WithAlpha(Color color, byte alpha) =>
        Color.FromArgb(alpha, color.R, color.G, color.B);

    private static void AnimateSolidBrush(ResourceDictionary resources, string key, Color target, TimeSpan duration)
    {
        if (resources[key] is not SolidColorBrush original)
        {
            return;
        }

        // XAML resources may be frozen. Publish a new brush for every dynamic reference.
        var brush = original.CloneCurrentValue();
        if (duration == TimeSpan.Zero)
        {
            brush.Color = target;
            resources[key] = brush;
            return;
        }

        var from = brush.Color;
        brush.Color = target;
        var anim = new ColorAnimation(from, target, duration)
        {
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };
        brush.BeginAnimation(SolidColorBrush.ColorProperty, anim, HandoffBehavior.SnapshotAndReplace);
        resources[key] = brush;
    }

    private static void AnimateGradient(ResourceDictionary resources, string key, Color start, Color end, TimeSpan duration)
    {
        if (resources[key] is not GradientBrush original || original.GradientStops.Count < 2)
        {
            return;
        }

        var brush = original.CloneCurrentValue();
        if (duration == TimeSpan.Zero)
        {
            brush.GradientStops[0].Color = start;
            brush.GradientStops[1].Color = end;
            resources[key] = brush;
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var fromStart = brush.GradientStops[0].Color;
        var fromEnd = brush.GradientStops[1].Color;
        brush.GradientStops[0].Color = start;
        brush.GradientStops[1].Color = end;
        brush.GradientStops[0].BeginAnimation(
            GradientStop.ColorProperty,
            new ColorAnimation(fromStart, start, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop },
            HandoffBehavior.SnapshotAndReplace);
        brush.GradientStops[1].BeginAnimation(
            GradientStop.ColorProperty,
            new ColorAnimation(fromEnd, end, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop },
            HandoffBehavior.SnapshotAndReplace);
        resources[key] = brush;
    }

    private sealed record UiPreferencesDto(string AccentTheme, bool ReduceMotion);
}
