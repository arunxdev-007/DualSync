namespace DualSync.Core;

public sealed record ApplicationSettings(
    bool StartWithWindows = false,
    bool MinimizeToTray = false,
    bool StartMinimized = false,
    bool NotificationsEnabled = true,
    Guid? DefaultProfileId = null);
