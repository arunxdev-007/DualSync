using System.Windows.Media;

namespace DualSync.App.Controls;

/// <summary>
/// Minimal, consistent 24x24 line-icon geometries used across navigation, cards, and diagrams.
/// </summary>
public static class StatusIcons
{
    public static readonly Geometry DualWave = Frozen("M 2,12 C 5,4 9,4 12,12 C 15,20 19,20 22,12");
    public static readonly Geometry Overview = Frozen("M 3,10 L 12,3 L 21,10 V 20 A 1,1 0 0 1 20,21 H 15 V 14 H 9 V 21 H 4 A 1,1 0 0 1 3,20 Z");
    public static readonly Geometry Devices = Frozen("M 4,14 A 8,8 0 0 1 20,14 M 4,14 V 18 A 2,2 0 0 0 6,20 H 7.5 A 1.5,1.5 0 0 0 9,18.5 V 14.5 A 1.5,1.5 0 0 0 7.5,13 H 4 M 20,14 V 18 A 2,2 0 0 1 18,20 H 16.5 A 1.5,1.5 0 0 1 15,18.5 V 14.5 A 1.5,1.5 0 0 1 16.5,13 H 20");
    public static readonly Geometry Sync = Frozen("M 3,8 H 17 M 13,4 L 17,8 L 13,12 M 21,16 H 7 M 11,12 L 7,16 L 11,20");
    public static readonly Geometry Profiles = Frozen("M 5,6 H 19 M 5,12 H 19 M 5,18 H 13 M 17,16 L 20,19 M 20,16 L 17,19");
    public static readonly Geometry Diagnostics = Frozen("M 2,12 H 6 L 9,5 L 13,19 L 16,12 H 22");
    public static readonly Geometry Settings = Frozen("M 12,9 A 3,3 0 1 0 12,15 A 3,3 0 1 0 12,9 M 19.4,15 A 1.65,1.65 0 0 0 19.7,16.8 L 19.8,16.9 A 2,2 0 1 1 17,19.7 L 16.9,19.6 A 1.65,1.65 0 0 0 15.1,19.3 A 1.65,1.65 0 0 0 14,20.8 V 21 A 2,2 0 1 1 10,21 V 20.9 A 1.65,1.65 0 0 0 8.9,19.4 A 1.65,1.65 0 0 0 7.1,19.7 L 7,19.8 A 2,2 0 1 1 4.2,17 L 4.3,16.9 A 1.65,1.65 0 0 0 4.6,15.1 A 1.65,1.65 0 0 0 3.1,14 H 3 A 2,2 0 1 1 3,10 H 3.1 A 1.65,1.65 0 0 0 4.6,8.9 A 1.65,1.65 0 0 0 4.3,7.1 L 4.2,7 A 2,2 0 1 1 7,4.2 L 7.1,4.3 A 1.65,1.65 0 0 0 8.9,4.6 H 9 A 1.65,1.65 0 0 0 10,3.1 V 3 A 2,2 0 1 1 14,3 V 3.1 A 1.65,1.65 0 0 0 15,4.6 A 1.65,1.65 0 0 0 16.8,4.3 L 16.9,4.2 A 2,2 0 1 1 19.7,7 L 19.6,7.1 A 1.65,1.65 0 0 0 19.3,8.9 V 9 A 1.65,1.65 0 0 0 20.8,10 H 21 A 2,2 0 1 1 21,14 H 20.9 A 1.65,1.65 0 0 0 19.4,15 Z");

    public static readonly Geometry Speaker = Frozen("M 4,9 H 8 L 13,4 V 20 L 8,15 H 4 Z M 16.5,8.5 A 5,5 0 0 1 16.5,15.5 M 19.2,5.8 A 9,9 0 0 1 19.2,18.2");
    public static readonly Geometry SpeakerMuted = Frozen("M 4,9 H 8 L 13,4 V 20 L 8,15 H 4 Z M 16.5,9.5 L 21.5,14.5 M 21.5,9.5 L 16.5,14.5");
    public static readonly Geometry Headphones = Frozen("M 4,14 A 8,8 0 0 1 20,14 M 4,14 V 18 A 2,2 0 0 0 6,20 H 7.5 A 1.5,1.5 0 0 0 9,18.5 V 14.5 A 1.5,1.5 0 0 0 7.5,13 H 4 M 20,14 V 18 A 2,2 0 0 1 18,20 H 16.5 A 1.5,1.5 0 0 1 15,18.5 V 14.5 A 1.5,1.5 0 0 1 16.5,13 H 20");
    public static readonly Geometry Bluetooth = Frozen("M 7,7 L 17,17 L 12,21.5 V 2.5 L 17,7 L 7,17");
    public static readonly Geometry Monitor = Frozen("M 3,5 H 21 V 16 H 3 Z M 8,20 H 16 M 12,16 V 20");
    public static readonly Geometry Check = Frozen("M 4,12.5 L 9.5,18 L 20,6.5");
    public static readonly Geometry Refresh = Frozen("M 20,12 A 8,8 0 1 1 17.6,6.3 M 20,4 V 8.8 H 15.2");
    public static readonly Geometry Plus = Frozen("M 12,5 V 19 M 5,12 H 19");
    public static readonly Geometry Play = Frozen("M 7,5 L 19,12 L 7,19 Z");
    public static readonly Geometry Stop = Frozen("M 6.5,6.5 H 17.5 V 17.5 H 6.5 Z");
    public static readonly Geometry Clock = Frozen("M 12,4 A 8,8 0 1 0 12,20 A 8,8 0 1 0 12,4 M 12,7.5 V 12 L 15.5,14");
    public static readonly Geometry Trash = Frozen("M 4,7 H 20 M 9,7 V 4 H 15 V 7 M 7,7 L 8,20 H 16 L 17,7");
    public static readonly Geometry Close = Frozen("M 6,6 L 18,18 M 18,6 L 6,18");
    public static readonly Geometry Download = Frozen("M 12,4 V 15 M 7,10.5 L 12,15.5 L 17,10.5 M 4,19 H 20");
    public static readonly Geometry Info = Frozen("M 12,4 A 8,8 0 1 0 12,20 A 8,8 0 1 0 12,4 M 12,11 V 16 M 12,8 H 12.01");
    public static readonly Geometry Warning = Frozen("M 12,4 L 21,19 H 3 Z M 12,10 V 14 M 12,16.5 H 12.01");
    public static readonly Geometry ChevronDown = Frozen("M 6,9 L 12,15 L 18,9");

    public static bool LooksLikeHeadphones(string? deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName))
        {
            return false;
        }

        return deviceName.Contains("head", StringComparison.OrdinalIgnoreCase)
            || deviceName.Contains("bud", StringComparison.OrdinalIgnoreCase)
            || deviceName.Contains("airpod", StringComparison.OrdinalIgnoreCase)
            || deviceName.Contains("ear", StringComparison.OrdinalIgnoreCase)
            || deviceName.Contains("pod", StringComparison.OrdinalIgnoreCase)
            || deviceName.Contains("wh-", StringComparison.OrdinalIgnoreCase)
            || deviceName.Contains("wf-", StringComparison.OrdinalIgnoreCase);
    }

    private static Geometry Frozen(string data)
    {
        var geometry = Geometry.Parse(data);
        geometry.Freeze();
        return geometry;
    }
}
