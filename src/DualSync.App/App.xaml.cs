using DualSync.App.Animations;

namespace DualSync.App;

public partial class App : System.Windows.Application
{
    private DualSyncApplicationServices? _services;

    public DualSyncApplicationServices Services => _services ??
        throw new InvalidOperationException("DualSync has not initialized.");

    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        // Launching the shortcut again restores the session already routing in this desktop.
        var restore = new EventWaitHandle(false, EventResetMode.AutoReset,
            @"Local\DualSync.Restore." + Environment.UserName, out var first);
        if (!first)
        {
            restore.Set();
            restore.Dispose();
            Shutdown();
            return;
        }

        ThemeManager.LoadPreferences();
        _services = DualSyncApplicationServices.Create();
        base.OnStartup(e);
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
        var listener = ThreadPool.RegisterWaitForSingleObject(restore, (_, _) =>
        {
            if (!Dispatcher.HasShutdownStarted)
            {
                _ = Dispatcher.InvokeAsync(window.RestoreFromTray);
            }
        }, null, Timeout.Infinite, false);
        Exit += (_, _) =>
        {
            listener.Unregister(null);
            restore.Dispose();
        };
    }

    protected override void OnExit(System.Windows.ExitEventArgs e)
    {
        try
        {
            _services?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        finally
        {
            base.OnExit(e);
        }
    }
}
