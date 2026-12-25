using Microsoft.Win32;

namespace DualSync.Platform.Windows;

/// <summary>Controls the current user's standard Windows Run entry for the desktop app.</summary>
public sealed class WindowsStartupRegistration
{
    private readonly string _runKeyPath = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";
    private readonly string _valueName = "DualSync";

    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(_runKeyPath, writable: false);
            var registeredCommand = key?.GetValue(_valueName) as string;
            return string.Equals(registeredCommand, GetStartupCommand(), StringComparison.OrdinalIgnoreCase);
        }
    }

    public void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(_runKeyPath, writable: true)
            ?? throw new InvalidOperationException("Windows could not open the current-user startup settings.");
        if (enabled)
        {
            key.SetValue(_valueName, GetStartupCommand(), RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(_valueName, throwOnMissingValue: false);
        }
    }

    private static string GetStartupCommand()
    {
        var processPath = Environment.ProcessPath
            ?? throw new InvalidOperationException("Windows could not determine the DualSync application path.");
        return $"\"{processPath}\"";
    }
}
