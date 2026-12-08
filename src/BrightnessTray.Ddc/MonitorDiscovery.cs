using System.Runtime.InteropServices;
using static BrightnessTray.Ddc.NativeMethods;

namespace BrightnessTray.Ddc;

public static class MonitorDiscovery
{
    /// <summary>
    /// Finds every monitor that answers a DDC/CI brightness read, ordered left to right.
    /// Blocks for a while on slow monitors, so call it off the UI thread. The caller owns
    /// the returned monitors and must dispose them.
    /// </summary>
    public static List<DdcMonitor> Discover()
    {
        var names = FriendlyNamesByGdiDevice();
        var screens = new List<(IntPtr Monitor, RECT Rect)>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr _, ref RECT rect, IntPtr _) =>
        {
            screens.Add((monitor, rect));
            return true;
        }, IntPtr.Zero);

        var found = new List<DdcMonitor>();
        var displayNumber = 0;
        foreach (var (screen, _) in screens.OrderBy(s => s.Rect.Left).ThenBy(s => s.Rect.Top))
        {
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(screen, out var count) || count == 0) continue;
            var physical = new PHYSICAL_MONITOR[count];
            if (!GetPhysicalMonitorsFromHMONITOR(screen, count, physical)) continue;

            var info = new MONITORINFOEX { Size = Marshal.SizeOf<MONITORINFOEX>() };
            names.TryGetValue(GetMonitorInfo(screen, ref info) ? info.DeviceName : "", out var screenNames);

            for (var i = 0; i < physical.Length; i++)
            {
                displayNumber++;
                var name = screenNames is not null && i < screenNames.Count && !string.IsNullOrWhiteSpace(screenNames[i])
                    ? screenNames[i]
                    : $"Display {displayNumber}";
                if (DdcMonitor.TryCreate(physical[i].Handle, name) is { } monitor)
                    found.Add(monitor);
            }
        }
        return found;
    }

    // Maps a GDI device name such as \\.\DISPLAY1 to the friendly names of the monitors on it.
    private static Dictionary<string, List<string>> FriendlyNamesByGdiDevice()
    {
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (GetDisplayConfigBufferSizes(QdcOnlyActivePaths, out var pathCount, out var modeCount) != 0) return result;
            var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
            var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
            if (QueryDisplayConfig(QdcOnlyActivePaths, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero) != 0) return result;

            for (var i = 0; i < pathCount; i++)
            {
                var source = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
                source.Header.Type = GetSourceName;
                source.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>();
                source.Header.AdapterId = paths[i].SourceAdapterId;
                source.Header.Id = paths[i].SourceId;
                if (DisplayConfigGetDeviceInfo(ref source) != 0) continue;

                var target = new DISPLAYCONFIG_TARGET_DEVICE_NAME();
                target.Header.Type = GetTargetName;
                target.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>();
                target.Header.AdapterId = paths[i].TargetAdapterId;
                target.Header.Id = paths[i].TargetId;
                if (DisplayConfigGetDeviceInfo(ref target) != 0) continue;

                if (!result.TryGetValue(source.ViewGdiDeviceName, out var list))
                    result[source.ViewGdiDeviceName] = list = [];
                list.Add(target.MonitorFriendlyDeviceName ?? "");
            }
        }
        catch (Exception)
        {
            // Names are cosmetic; fall back to "Display N".
        }
        return result;
    }
}
