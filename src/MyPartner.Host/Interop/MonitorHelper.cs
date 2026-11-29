using System.Runtime.InteropServices;

namespace MyPartner.Host.Interop;

/// <summary>
/// Bridge monitor item matching <c>types.ts</c> <c>app:bootstrap</c> <c>monitors</c> entries.
/// </summary>
internal sealed record BridgeMonitorDescriptor(string Id, string Name, bool IsPrimary);

/// <summary>
/// Physical, DIP, and per-monitor DPI metadata for an attached display monitor.
/// </summary>
internal sealed record DisplayMonitorInfo(
    string Id,
    string Name,
    bool IsPrimary,
    nint Handle,
    Win32Interop.RECT PhysicalBounds,
    Win32Interop.RECT PhysicalWorkArea,
    uint DpiX,
    uint DpiY)
{
    public double DpiScale => DpiX > 0 ? DpiX / 96.0 : 1.0;
    public double DipLeft => PhysicalBounds.Left / DpiScale;
    public double DipTop => PhysicalBounds.Top / DpiScale;
    public double DipWidth => PhysicalBounds.Width / DpiScale;
    public double DipHeight => PhysicalBounds.Height / DpiScale;

    public BridgeMonitorDescriptor ToBridgeDescriptor() => new(Id, Name, IsPrimary);
}

/// <summary>
/// Enumerates Windows monitors with per-monitor DPI scales and selects the Island target monitor.
/// </summary>
internal static class MonitorHelper
{
    /// <summary>
    /// Enumerates active Windows displays with physical bounds, work area, and per-monitor DPI.
    /// </summary>
    public static IReadOnlyList<DisplayMonitorInfo> EnumerateMonitors()
    {
        List<DisplayMonitorInfo> monitors = [];
        int index = 0;

        Win32Interop.EnumDisplayMonitors(
            nint.Zero,
            nint.Zero,
            (nint hMonitor, nint _, ref Win32Interop.RECT _, nint _) =>
            {
                index++;
                var info = new Win32Interop.MONITORINFOEXW
                {
                    cbSize = Marshal.SizeOf<Win32Interop.MONITORINFOEXW>(),
                    szDevice = string.Empty,
                };

                if (!Win32Interop.GetMonitorInfoW(hMonitor, ref info))
                {
                    return true;
                }

                uint dpiX = 96;
                uint dpiY = 96;
                if (Win32Interop.GetDpiForMonitor(
                        hMonitor,
                        Win32Interop.MONITOR_DPI_TYPE.MDT_EFFECTIVE_DPI,
                        out uint rawX,
                        out uint rawY) == 0 &&
                    rawX > 0 &&
                    rawY > 0)
                {
                    dpiX = rawX;
                    dpiY = rawY;
                }

                bool isPrimary = (info.dwFlags & Win32Interop.MONITORINFOF_PRIMARY) != 0;
                string deviceId = string.IsNullOrWhiteSpace(info.szDevice)
                    ? $"DISPLAY-{index}"
                    : info.szDevice;
                string friendlyName = ResolveFriendlyName(deviceId, index, info.rcMonitor);

                monitors.Add(new DisplayMonitorInfo(
                    Id: deviceId,
                    Name: friendlyName,
                    IsPrimary: isPrimary,
                    Handle: hMonitor,
                    PhysicalBounds: info.rcMonitor,
                    PhysicalWorkArea: info.rcWork,
                    DpiX: dpiX,
                    DpiY: dpiY));

                return true;
            },
            nint.Zero);

        monitors.Sort(static (a, b) =>
        {
            int primaryOrder = b.IsPrimary.CompareTo(a.IsPrimary);
            if (primaryOrder != 0)
            {
                return primaryOrder;
            }

            int xOrder = a.PhysicalBounds.Left.CompareTo(b.PhysicalBounds.Left);
            return xOrder != 0 ? xOrder : a.PhysicalBounds.Top.CompareTo(b.PhysicalBounds.Top);
        });

        return monitors;
    }

    /// <summary>
    /// Selects the monitor matching <paramref name="targetMonitorId"/>, treating <c>"primary"</c>
    /// or missing/disconnected IDs as a fallback to the primary monitor.
    /// </summary>
    public static DisplayMonitorInfo? SelectTargetMonitor(
        IReadOnlyList<DisplayMonitorInfo>? monitors,
        string? targetMonitorId)
    {
        if (monitors is null || monitors.Count == 0)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(targetMonitorId) &&
            !string.Equals(targetMonitorId, "primary", StringComparison.OrdinalIgnoreCase))
        {
            for (int i = 0; i < monitors.Count; i++)
            {
                if (string.Equals(monitors[i].Id, targetMonitorId, StringComparison.OrdinalIgnoreCase))
                {
                    return monitors[i];
                }
            }
        }

        for (int i = 0; i < monitors.Count; i++)
        {
            if (monitors[i].IsPrimary)
            {
                return monitors[i];
            }
        }

        return monitors[0];
    }

    private static string ResolveFriendlyName(string deviceName, int displayIndex, Win32Interop.RECT bounds)
    {
        var displayDevice = new Win32Interop.DISPLAY_DEVICEW
        {
            cb = Marshal.SizeOf<Win32Interop.DISPLAY_DEVICEW>(),
            DeviceName = string.Empty,
            DeviceString = string.Empty,
            DeviceID = string.Empty,
            DeviceKey = string.Empty,
        };

        string label = $"Display {displayIndex}";
        if (Win32Interop.EnumDisplayDevicesW(deviceName, 0, ref displayDevice, 0) &&
            !string.IsNullOrWhiteSpace(displayDevice.DeviceString))
        {
            string trimmed = displayDevice.DeviceString.Trim();
            if (!string.Equals(trimmed, "Generic PnP Monitor", StringComparison.OrdinalIgnoreCase))
            {
                label = trimmed;
            }
            else
            {
                label = $"Display {displayIndex}";
            }
        }

        return $"{label} ({bounds.Width}×{bounds.Height})";
    }
}
