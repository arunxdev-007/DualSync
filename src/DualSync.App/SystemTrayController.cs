using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using DualSync.Audio;

namespace DualSync.App;

internal sealed class SystemTrayController : IDisposable
{
    private readonly System.Windows.Forms.NotifyIcon _notifyIcon;
    private readonly System.Windows.Forms.ToolStripMenuItem _routingItem;
    private readonly Icon _baseIcon;
    private readonly Icon? _activeIcon;
    private readonly Icon? _warningIcon;
    private readonly bool _ownsBaseIcon;
    private AudioRoutingState _lastState = AudioRoutingState.Stopped;

    public SystemTrayController()
    {
        var menu = new System.Windows.Forms.ContextMenuStrip();
        var restoreItem = new System.Windows.Forms.ToolStripMenuItem("Open DualSync");
        _routingItem = new System.Windows.Forms.ToolStripMenuItem("Start routing");
        var exitItem = new System.Windows.Forms.ToolStripMenuItem("Exit");
        restoreItem.Click += (_, _) => RestoreRequested?.Invoke(this, EventArgs.Empty);
        _routingItem.Click += (_, _) => ToggleRoutingRequested?.Invoke(this, EventArgs.Empty);
        exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);
        menu.Items.Add(restoreItem);
        menu.Items.Add(_routingItem);
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add(exitItem);

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "DualSync.ico");
        if (File.Exists(iconPath))
        {
            _baseIcon = new Icon(iconPath);
            _ownsBaseIcon = true;
        }
        else
        {
            _baseIcon = SystemIcons.Application;
        }

        _activeIcon = CreateBadgedIcon(_baseIcon, Color.FromArgb(0x34, 0xD3, 0x99));
        _warningIcon = CreateBadgedIcon(_baseIcon, Color.FromArgb(0xFB, 0xBF, 0x24));

        _notifyIcon = new System.Windows.Forms.NotifyIcon
        {
            Icon = _baseIcon,
            Text = "DualSync — standby",
            ContextMenuStrip = menu
        };
        _notifyIcon.DoubleClick += (_, _) => RestoreRequested?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? RestoreRequested;

    public event EventHandler? ToggleRoutingRequested;

    public event EventHandler? ExitRequested;

    public bool IsVisible
    {
        get => _notifyIcon.Visible;
        set => _notifyIcon.Visible = value;
    }

    public void UpdateRouting(bool isRunning) =>
        UpdateRouting(isRunning ? AudioRoutingState.Running : AudioRoutingState.Stopped);

    public void UpdateRouting(AudioRoutingState state)
    {
        if (state == _lastState)
        {
            return;
        }
        _lastState = state;

        var isActive = state is AudioRoutingState.Running or AudioRoutingState.Recovering;
        _routingItem.Text = isActive ? "Stop routing" : "Start routing";
        _notifyIcon.Text = state switch
        {
            AudioRoutingState.Running => "DualSync — routing audio",
            AudioRoutingState.Recovering => "DualSync — reconnecting audio",
            AudioRoutingState.Faulted => "DualSync — attention needed",
            AudioRoutingState.Starting => "DualSync — starting audio",
            _ => "DualSync — audio is stopped"
        };
        _notifyIcon.Icon = state switch
        {
            AudioRoutingState.Running => _activeIcon ?? _baseIcon,
            AudioRoutingState.Recovering or AudioRoutingState.Faulted => _warningIcon ?? _baseIcon,
            _ => _baseIcon
        };
    }

    public void ShowFailure(string message)
    {
        _notifyIcon.ShowBalloonTip(
            3500,
            "DualSync audio issue",
            message.Length > 240 ? message[..237] + "…" : message,
            System.Windows.Forms.ToolTipIcon.Warning);
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _activeIcon?.Dispose();
        _warningIcon?.Dispose();
        if (_ownsBaseIcon)
        {
            _baseIcon.Dispose();
        }
        GC.SuppressFinalize(this);
    }

    private static Icon? CreateBadgedIcon(Icon baseIcon, Color dotColor)
    {
        IntPtr hIcon = IntPtr.Zero;
        try
        {
            using var bitmap = new Bitmap(32, 32);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.Clear(Color.Transparent);
                graphics.DrawIcon(baseIcon, new Rectangle(0, 0, 32, 32));
                using var ringBrush = new SolidBrush(Color.FromArgb(0x0D, 0x0F, 0x16));
                using var dotBrush = new SolidBrush(dotColor);
                graphics.FillEllipse(ringBrush, 18, 18, 14, 14);
                graphics.FillEllipse(dotBrush, 20, 20, 10, 10);
            }

            hIcon = bitmap.GetHicon();
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        catch (ExternalException)
        {
            return null;
        }
        finally
        {
            if (hIcon != IntPtr.Zero)
            {
                _ = DestroyIcon(hIcon);
            }
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
