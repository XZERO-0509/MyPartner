using MyPartner.Host.Interop;
using Xunit;

namespace MyPartner.Host.Tests.Interop;

public sealed class MonitorAndFullscreenTests
{
    private static readonly DisplayMonitorInfo PrimaryMonitor = new(
        Id: @"\\.\DISPLAY1",
        Name: "Primary Monitor",
        IsPrimary: true,
        Handle: new nint(1001),
        PhysicalBounds: new Win32Interop.RECT(0, 0, 1920, 1080),
        PhysicalWorkArea: new Win32Interop.RECT(0, 0, 1920, 1032),
        DpiX: 96,
        DpiY: 96);

    private static readonly DisplayMonitorInfo Secondary4KMonitor = new(
        Id: @"\\.\DISPLAY2",
        Name: "Secondary 4K",
        IsPrimary: false,
        Handle: new nint(1002),
        PhysicalBounds: new Win32Interop.RECT(1920, 0, 5760, 2160),
        PhysicalWorkArea: new Win32Interop.RECT(1920, 0, 5760, 2160),
        DpiX: 144,
        DpiY: 144);

    [Fact]
    public void SelectTargetMonitor_ResolvesPrimaryExplicitAndFallback()
    {
        var monitors = new[] { PrimaryMonitor, Secondary4KMonitor };

        Assert.Equal(PrimaryMonitor.Id, MonitorHelper.SelectTargetMonitor(monitors, "primary")?.Id);
        Assert.Equal(Secondary4KMonitor.Id, MonitorHelper.SelectTargetMonitor(monitors, @"\\.\display2")?.Id);
        Assert.Equal(PrimaryMonitor.Id, MonitorHelper.SelectTargetMonitor(monitors, @"\\.\DISPLAY99")?.Id);
        Assert.Null(MonitorHelper.SelectTargetMonitor([], "primary"));
    }

    [Fact]
    public void DisplayMonitorInfo_ComputesDipScaleAndDimensions()
    {
        Assert.Equal(1.5, Secondary4KMonitor.DpiScale, precision: 3);
        Assert.Equal(2560.0, Secondary4KMonitor.DipWidth, precision: 2);
        Assert.Equal(1440.0, Secondary4KMonitor.DipHeight, precision: 2);
    }

    [Fact]
    public void FullscreenDetector_ExcludesDesktopShellAndOwnProcessWindows()
    {
        var snapshot = new ForegroundWindowSnapshot(
            Hwnd: new nint(200),
            ProcessId: 9999,
            ClassName: "Progman",
            Bounds: new Win32Interop.RECT(0, 0, 1920, 1080),
            Style: 0,
            IsVisible: true,
            IsMinimized: false,
            MonitorHandle: PrimaryMonitor.Handle);

        Assert.False(FullscreenDetector.EvaluateFullscreen(
            snapshot,
            PrimaryMonitor,
            Win32Interop.QUERY_USER_NOTIFICATION_STATE.QUNS_ACCEPTS_NOTIFICATIONS,
            ownProcessId: 1234,
            excludedHwnds: new HashSet<nint>()));

        var workerW = snapshot with { ClassName = "WorkerW" };
        Assert.False(FullscreenDetector.EvaluateFullscreen(
            workerW,
            PrimaryMonitor,
            Win32Interop.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN,
            ownProcessId: 1234,
            excludedHwnds: new HashSet<nint>()));

        var ownWindow = snapshot with { ClassName = "HwndWrapper", ProcessId = 1234 };
        Assert.False(FullscreenDetector.EvaluateFullscreen(
            ownWindow,
            PrimaryMonitor,
            Win32Interop.QUERY_USER_NOTIFICATION_STATE.QUNS_ACCEPTS_NOTIFICATIONS,
            ownProcessId: 1234,
            excludedHwnds: new HashSet<nint>()));
    }

    [Fact]
    public void FullscreenDetector_DetectsFullscreenOnTargetMonitorOnly()
    {
        var fullscreenOnSecondary = new ForegroundWindowSnapshot(
            Hwnd: new nint(300),
            ProcessId: 7777,
            ClassName: "Chrome_WidgetWin_1",
            Bounds: new Win32Interop.RECT(1920, 0, 5760, 2160),
            Style: 0, // borderless fullscreen without WS_CAPTION
            IsVisible: true,
            IsMinimized: false,
            MonitorHandle: Secondary4KMonitor.Handle);

        Assert.False(FullscreenDetector.EvaluateFullscreen(
            fullscreenOnSecondary,
            PrimaryMonitor,
            Win32Interop.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN,
            ownProcessId: 1234,
            excludedHwnds: new HashSet<nint>()));

        Assert.True(FullscreenDetector.EvaluateFullscreen(
            fullscreenOnSecondary,
            Secondary4KMonitor,
            Win32Interop.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN,
            ownProcessId: 1234,
            excludedHwnds: new HashSet<nint>()));
    }

    [Fact]
    public void FullscreenDetector_DoesNotHideForNormalMaximizedWindow()
    {
        var maximizedBrowserOnPrimary = new ForegroundWindowSnapshot(
            Hwnd: new nint(301),
            ProcessId: 8888,
            ClassName: "Chrome_WidgetWin_1",
            Bounds: new Win32Interop.RECT(-8, -8, 1928, 1040),
            Style: Win32Interop.WS_CAPTION,
            IsVisible: true,
            IsMinimized: false,
            MonitorHandle: PrimaryMonitor.Handle);

        Assert.False(FullscreenDetector.EvaluateFullscreen(
            maximizedBrowserOnPrimary,
            PrimaryMonitor,
            Win32Interop.QUERY_USER_NOTIFICATION_STATE.QUNS_ACCEPTS_NOTIFICATIONS,
            ownProcessId: 1234,
            excludedHwnds: new HashSet<nint>()));

        // Secondary monitor with workArea == bounds: maximized app with WS_CAPTION is not fullscreen.
        var maximizedOnSecondary = new ForegroundWindowSnapshot(
            Hwnd: new nint(302),
            ProcessId: 8888,
            ClassName: "Chrome_WidgetWin_1",
            Bounds: new Win32Interop.RECT(1912, -8, 5768, 2168),
            Style: Win32Interop.WS_CAPTION,
            IsVisible: true,
            IsMinimized: false,
            MonitorHandle: Secondary4KMonitor.Handle);

        Assert.False(FullscreenDetector.EvaluateFullscreen(
            maximizedOnSecondary,
            Secondary4KMonitor,
            Win32Interop.QUERY_USER_NOTIFICATION_STATE.QUNS_ACCEPTS_NOTIFICATIONS,
            ownProcessId: 1234,
            excludedHwnds: new HashSet<nint>()));

        // QUNS_BUSY alone without covering the monitor must NOT falsely hide the Island when clicking apps/tabs.
        Assert.False(FullscreenDetector.EvaluateFullscreen(
            maximizedBrowserOnPrimary,
            PrimaryMonitor,
            Win32Interop.QUERY_USER_NOTIFICATION_STATE.QUNS_BUSY,
            ownProcessId: 1234,
            excludedHwnds: new HashSet<nint>()));
    }

    [Fact]
    public void FullscreenDetector_ExcludesWindows11TaskbarPreviewsAndShellFlyouts()
    {
        string[] shellClasses =
        [
            "TaskListThumbnailWnd",
            "XamlExplorerHostIslandWindow",
            "TopLevelWindowForOverflowXamlIsland",
            "Windows.UI.Core.CoreWindow",
        ];

        foreach (string cls in shellClasses)
        {
            var flyout = new ForegroundWindowSnapshot(
                Hwnd: new nint(400),
                ProcessId: 5555,
                ClassName: cls,
                Bounds: PrimaryMonitor.PhysicalBounds,
                Style: 0,
                IsVisible: true,
                IsMinimized: false,
                MonitorHandle: PrimaryMonitor.Handle);

            Assert.False(FullscreenDetector.EvaluateFullscreen(
                flyout,
                PrimaryMonitor,
                Win32Interop.QUERY_USER_NOTIFICATION_STATE.QUNS_BUSY,
                ownProcessId: 1234,
                excludedHwnds: new HashSet<nint>()));

            Assert.False(FullscreenDetector.EvaluateFullscreen(
                flyout,
                PrimaryMonitor,
                Win32Interop.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN,
                ownProcessId: 1234,
                excludedHwnds: new HashSet<nint>()));
        }
    }

    [Fact]
    public void FullscreenDetector_ExcludesShellHostProcesses()
    {
        string[] shellProcesses =
        [
            "explorer",
            "ShellExperienceHost",
            "StartMenuExperienceHost",
            "SearchHost",
        ];

        foreach (string procName in shellProcesses)
        {
            var shellWindow = new ForegroundWindowSnapshot(
                Hwnd: new nint(401),
                ProcessId: 5556,
                ClassName: "CustomShellWindowClass",
                Bounds: PrimaryMonitor.PhysicalBounds,
                Style: 0,
                IsVisible: true,
                IsMinimized: false,
                MonitorHandle: PrimaryMonitor.Handle,
                ProcessName: procName);

            Assert.False(FullscreenDetector.EvaluateFullscreen(
                shellWindow,
                PrimaryMonitor,
                Win32Interop.QUERY_USER_NOTIFICATION_STATE.QUNS_BUSY,
                ownProcessId: 1234,
                excludedHwnds: new HashSet<nint>()));

            Assert.False(FullscreenDetector.EvaluateFullscreen(
                shellWindow,
                PrimaryMonitor,
                Win32Interop.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN,
                ownProcessId: 1234,
                excludedHwnds: new HashSet<nint>()));
        }
    }

    [Fact]
    public void FullscreenDetector_AllowsMaximizedCaptionWindowsOnAutoHideTaskbarAndHidesBorderlessFullscreen()
    {
        DisplayMonitorInfo autoHideEqualBounds = PrimaryMonitor with
        {
            PhysicalWorkArea = new Win32Interop.RECT(0, 0, 1920, 1080),
        };
        DisplayMonitorInfo autoHide2PxStrip = PrimaryMonitor with
        {
            PhysicalWorkArea = new Win32Interop.RECT(0, 0, 1920, 1078),
        };

        var maximizedWindow = new ForegroundWindowSnapshot(
            Hwnd: new nint(402),
            ProcessId: 6666,
            ClassName: "Chrome_WidgetWin_1",
            Bounds: new Win32Interop.RECT(0, 0, 1920, 1080),
            Style: Win32Interop.WS_CAPTION | Win32Interop.WS_MAXIMIZE,
            IsVisible: true,
            IsMinimized: false,
            MonitorHandle: PrimaryMonitor.Handle,
            ProcessName: "chrome");

        foreach (DisplayMonitorInfo mon in new[] { autoHideEqualBounds, autoHide2PxStrip })
        {
            Assert.False(FullscreenDetector.EvaluateFullscreen(
                maximizedWindow,
                mon,
                Win32Interop.QUERY_USER_NOTIFICATION_STATE.QUNS_ACCEPTS_NOTIFICATIONS,
                ownProcessId: 1234,
                excludedHwnds: new HashSet<nint>()));

            Assert.False(FullscreenDetector.EvaluateFullscreen(
                maximizedWindow,
                mon,
                Win32Interop.QUERY_USER_NOTIFICATION_STATE.QUNS_BUSY,
                ownProcessId: 1234,
                excludedHwnds: new HashSet<nint>()));
        }

        var borderlessFullscreen = maximizedWindow with
        {
            ClassName = "UnityWndClass",
            Style = 0,
            ProcessName = "GameClient",
        };

        Assert.True(FullscreenDetector.EvaluateFullscreen(
            borderlessFullscreen,
            autoHide2PxStrip,
            Win32Interop.QUERY_USER_NOTIFICATION_STATE.QUNS_ACCEPTS_NOTIFICATIONS,
            ownProcessId: 1234,
            excludedHwnds: new HashSet<nint>()));
    }
}
