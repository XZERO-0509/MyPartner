using System.Windows.Threading;

namespace MyPartner.Host.Interop;

/// <summary>
/// Snapshot of the current Windows foreground window used by <see cref="FullscreenDetector"/>.
/// </summary>
internal sealed record ForegroundWindowSnapshot(
    nint Hwnd,
    uint ProcessId,
    string ClassName,
    Win32Interop.RECT Bounds,
    uint Style,
    bool IsVisible,
    bool IsMinimized,
    nint MonitorHandle,
    string ProcessName = "");

/// <summary>
/// Detects fullscreen apps, D3D games, video players, and presentations on the Island's target monitor.
/// </summary>
internal sealed class FullscreenDetector : IDisposable
{
    private static readonly HashSet<string> ExcludedShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "TaskListThumbnailWnd",
        "XamlExplorerHostIslandWindow",
        "TopLevelWindowForOverflowXamlIsland",
        "Windows.UI.Core.CoreWindow",
        "NotifyIconOverflowWindow",
        "TrayNotifyWnd",
        "MSTaskSwWClass",
        "MSTaskListWClass",
        "Shell_InputSwitchTopLevelWindow",
        "MultitaskingViewFrame",
        "ForegroundStaging",
        "ApplicationManager_DesktopShellWindow",
        "TaskSwitcherWnd",
        "TaskSwitcherOverlayWnd",
        "Windows.UI.Input.InputSite.WindowClass",
    };

    private static readonly HashSet<string> ExcludedShellProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer",
        "ShellExperienceHost",
        "StartMenuExperienceHost",
        "SearchHost",
        "SearchApp",
        "LockApp",
        "TextInputHost",
        "Widgets",
        "CrossDeviceResume",
    };

    private readonly DispatcherTimer _timer;
    private readonly int _ownProcessId = Environment.ProcessId;
    private readonly HashSet<nint> _excludedHwnds = [];
    private DisplayMonitorInfo? _targetMonitor;
    private nint _cachedHwnd;
    private uint _cachedPid;
    private string _cachedClassName = string.Empty;
    private string _cachedProcessName = string.Empty;
    private bool _disposed;

    public FullscreenDetector()
    {
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(1000),
        };
        _timer.Tick += (_, _) => Poll();
    }

    public bool IsFullscreen { get; private set; }

    public event EventHandler<bool>? FullscreenChanged;

    public void Start() => _timer.Start();

    public void Stop() => _timer.Stop();

    public void SetTargetMonitor(DisplayMonitorInfo? monitor)
    {
        _targetMonitor = monitor;
        Poll();
    }

    public void SetExcludedHandles(params nint[] hwnds)
    {
        _excludedHwnds.Clear();
        foreach (nint hwnd in hwnds)
        {
            if (hwnd != 0)
            {
                _excludedHwnds.Add(hwnd);
            }
        }
    }

    public void Poll()
    {
        if (_disposed)
        {
            return;
        }

        ForegroundWindowSnapshot? fg = CaptureForegroundSnapshot();
        Win32Interop.QUERY_USER_NOTIFICATION_STATE quns =
            Win32Interop.SHQueryUserNotificationState(out Win32Interop.QUERY_USER_NOTIFICATION_STATE state) == 0
                ? state
                : Win32Interop.QUERY_USER_NOTIFICATION_STATE.QUNS_ACCEPTS_NOTIFICATIONS;

        bool next = EvaluateFullscreen(fg, _targetMonitor, quns, _ownProcessId, _excludedHwnds);
        if (next == IsFullscreen)
        {
            return;
        }

        IsFullscreen = next;
        FullscreenChanged?.Invoke(this, next);
    }

    /// <summary>
    /// Evaluates whether <paramref name="fg"/> and <paramref name="quns"/> represent a fullscreen
    /// application occupying <paramref name="targetMonitor"/>, excluding desktop shells and MyPartner itself.
    /// </summary>
    internal static bool EvaluateFullscreen(
        ForegroundWindowSnapshot? fg,
        DisplayMonitorInfo? targetMonitor,
        Win32Interop.QUERY_USER_NOTIFICATION_STATE quns,
        int ownProcessId,
        IReadOnlySet<nint> excludedHwnds)
    {
        if (targetMonitor is null ||
            fg is null ||
            fg.Hwnd == 0 ||
            !fg.IsVisible ||
            fg.IsMinimized)
        {
            return false;
        }

        if (fg.ProcessId == ownProcessId || excludedHwnds.Contains(fg.Hwnd))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(fg.ClassName) && ExcludedShellClasses.Contains(fg.ClassName))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(fg.ProcessName) && ExcludedShellProcesses.Contains(fg.ProcessName))
        {
            return false;
        }

        Win32Interop.RECT mon = targetMonitor.PhysicalBounds;
        bool coversTargetMonitor =
            fg.Bounds.Left <= mon.Left &&
            fg.Bounds.Top <= mon.Top &&
            fg.Bounds.Right >= mon.Right &&
            fg.Bounds.Bottom >= mon.Bottom;

        bool onTargetMonitor =
            fg.MonitorHandle == targetMonitor.Handle ||
            RectsIntersect(fg.Bounds, mon);

        bool hasCaption = (fg.Style & Win32Interop.WS_CAPTION) == Win32Interop.WS_CAPTION;
        bool isMaximizedWithCaption = hasCaption && (fg.Style & Win32Interop.WS_MAXIMIZE) == Win32Interop.WS_MAXIMIZE;

        bool exclusiveQuns = quns is
            Win32Interop.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN or
            Win32Interop.QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE;

        if (exclusiveQuns &&
            onTargetMonitor &&
            !isMaximizedWithCaption &&
            (coversTargetMonitor || fg.MonitorHandle == targetMonitor.Handle))
        {
            return true;
        }

        if (!coversTargetMonitor || isMaximizedWithCaption)
        {
            return false;
        }

        if (quns == Win32Interop.QUERY_USER_NOTIFICATION_STATE.QUNS_BUSY && !hasCaption)
        {
            return true;
        }

        // If the monitor has a non-auto-hide taskbar band (>= 20px), any normal maximized window
        // stops short of the taskbar edge. Ignore 1-2px auto-hide taskbar strips so maximized
        // windows with WS_CAPTION are never misclassified as fullscreen.
        int taskbarThickness = Math.Max(
            Math.Max(
                Math.Max(0, targetMonitor.PhysicalWorkArea.Left - mon.Left),
                Math.Max(0, targetMonitor.PhysicalWorkArea.Top - mon.Top)),
            Math.Max(
                Math.Max(0, mon.Right - targetMonitor.PhysicalWorkArea.Right),
                Math.Max(0, mon.Bottom - targetMonitor.PhysicalWorkArea.Bottom)));
        bool hasVisibleTaskbarBand = taskbarThickness >= 20;
        return !hasCaption || hasVisibleTaskbarBand;
    }

    private ForegroundWindowSnapshot? CaptureForegroundSnapshot()
    {
        nint hwnd = Win32Interop.GetForegroundWindow();
        if (hwnd == 0 || !Win32Interop.IsWindow(hwnd))
        {
            return null;
        }

        if (!Win32Interop.TryGetVisibleWindowRect(hwnd, out Win32Interop.RECT rect))
        {
            return null;
        }

        _ = Win32Interop.GetWindowThreadProcessId(hwnd, out uint pid);
        string className;
        string processName;
        if (hwnd == _cachedHwnd && pid == _cachedPid)
        {
            className = _cachedClassName;
            processName = _cachedProcessName;
        }
        else
        {
            className = Win32Interop.GetWindowClassName(hwnd);
            processName = Win32Interop.GetProcessName(pid);
            _cachedHwnd = hwnd;
            _cachedPid = pid;
            _cachedClassName = className;
            _cachedProcessName = processName;
        }

        uint style = Win32Interop.GetWindowStyle(hwnd);
        bool visible = Win32Interop.IsWindowVisible(hwnd) && !Win32Interop.IsWindowCloaked(hwnd);
        bool minimized = Win32Interop.IsIconic(hwnd);
        nint monitor = Win32Interop.MonitorFromWindow(hwnd, Win32Interop.MONITOR_DEFAULTTONEAREST);

        return new ForegroundWindowSnapshot(hwnd, pid, className, rect, style, visible, minimized, monitor, processName);
    }

    private static bool RectsIntersect(Win32Interop.RECT a, Win32Interop.RECT b) =>
        a.Left < b.Right && a.Right > b.Left && a.Top < b.Bottom && a.Bottom > b.Top;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Stop();
    }
}
