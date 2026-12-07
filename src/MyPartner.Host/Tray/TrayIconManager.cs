using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using MyPartner.Host.Interop;
using Forms = System.Windows.Forms;

namespace MyPartner.Host.Tray;

/// <summary>
/// Manages the Windows System Tray icon and fallback controls for MyPartner.
/// </summary>
internal sealed class TrayIconManager : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ContextMenuStrip _menu;
    private readonly Forms.ToolStripMenuItem _showHideItem;
    private readonly Forms.ToolStripMenuItem _dndItem;
    private readonly Forms.ToolStripMenuItem _privacyItem;
    private readonly Icon _trayIcon;
    private nint _ownedIconHandle;
    private bool _disposed;

    public TrayIconManager(
        Action onToggleShowHide,
        Action onToggleDnd,
        Action onTogglePrivacyMode,
        Action onOpenSettings,
        Action onQuit,
        Action? onOpenInstallFolder = null,
        Action? onOpenAiStudio = null)
    {
        ArgumentNullException.ThrowIfNull(onToggleShowHide);
        ArgumentNullException.ThrowIfNull(onToggleDnd);
        ArgumentNullException.ThrowIfNull(onTogglePrivacyMode);
        ArgumentNullException.ThrowIfNull(onOpenSettings);
        ArgumentNullException.ThrowIfNull(onQuit);

        _showHideItem = new Forms.ToolStripMenuItem("Show / Hide Island", null, (_, _) => onToggleShowHide());
        _dndItem = new Forms.ToolStripMenuItem("Toggle Do Not Disturb", null, (_, _) => onToggleDnd());
        _privacyItem = new Forms.ToolStripMenuItem("Toggle Privacy Mode", null, (_, _) => onTogglePrivacyMode());
        var settingsItem = new Forms.ToolStripMenuItem("Open Settings", null, (_, _) => onOpenSettings());
        var quitItem = new Forms.ToolStripMenuItem("Quit", null, (_, _) => onQuit());

        _menu = new Forms.ContextMenuStrip();
        _menu.Items.AddRange(
        [
            _showHideItem,
            _dndItem,
            _privacyItem,
            new Forms.ToolStripSeparator(),
        ]);
        if (onOpenAiStudio is not null)
        {
            _menu.Items.Add(new Forms.ToolStripMenuItem("Open MP Workspace", null, (_, _) => onOpenAiStudio()));
        }

        _menu.Items.Add(settingsItem);
        if (onOpenInstallFolder is not null)
        {
            _menu.Items.Add(new Forms.ToolStripMenuItem("Open Install Folder", null, (_, _) => onOpenInstallFolder()));
        }
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add(quitItem);

        (_trayIcon, _ownedIconHandle) = LoadTrayIcon();

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _trayIcon,
            Text = "MyPartner — Dynamic Island",
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _notifyIcon.DoubleClick += (_, _) => onOpenSettings();
    }

    public void UpdateState(bool isHidden, bool isDnd, bool isPrivacyMode)
    {
        if (_disposed)
        {
            return;
        }

        _showHideItem.Text = isHidden ? "Show Island" : "Hide Island";
        _dndItem.Checked = isDnd;
        _privacyItem.Checked = isPrivacyMode;
    }

    private static (Icon Icon, nint Handle) LoadTrayIcon()
    {
        try
        {
            string icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "MyPartner.ico");
            if (File.Exists(icoPath))
            {
                return (new Icon(icoPath, new Size(32, 32)), 0);
            }
        }
        catch
        {
            // Fall back to procedural pill icon if file loading fails.
        }

        return CreatePillTrayIcon();
    }

    private static (Icon Icon, nint Handle) CreatePillTrayIcon()
    {
        using var bitmap = new Bitmap(32, 32);
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using GraphicsPath pillPath = CreateRoundedRectPath(new RectangleF(2, 8, 28, 16), 8);
            using var fillBrush = new SolidBrush(Color.Black);
            using var rimPen = new Pen(Color.FromArgb(200, 235, 240, 248), 1.6f);
            g.FillPath(fillBrush, pillPath);
            g.DrawPath(rimPen, pillPath);

            using var dotBrush = new SolidBrush(Color.FromArgb(255, 56, 189, 248));
            g.FillEllipse(dotBrush, 12.5f, 12.5f, 7f, 7f);
        }

        nint hIcon = bitmap.GetHicon();
        return (Icon.FromHandle(hIcon), hIcon);
    }

    private static GraphicsPath CreateRoundedRectPath(RectangleF bounds, float radius)
    {
        float diameter = radius * 2f;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _trayIcon.Dispose();

        if (_ownedIconHandle != 0)
        {
            _ = Win32Interop.DestroyIcon(_ownedIconHandle);
            _ownedIconHandle = 0;
        }
    }
}
