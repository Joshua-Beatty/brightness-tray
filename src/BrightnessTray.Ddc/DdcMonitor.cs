using System.ComponentModel;
using System.Runtime.InteropServices;
using BrightnessTray.Core;

namespace BrightnessTray.Ddc;

/// <summary>A physical monitor that answered a DDC/CI brightness read.</summary>
public sealed class DdcMonitor : IMonitor, IDisposable
{
    private const int ReadAttempts = 3;

    private readonly object _gate = new();
    private readonly IntPtr _handle;
    private readonly uint _maximum;
    private bool _disposed;

    private DdcMonitor(IntPtr handle, string name, uint maximum)
    {
        _handle = handle;
        _maximum = maximum;
        Name = name;
    }

    public string Name { get; }

    /// <summary>
    /// Takes ownership of a physical monitor handle. Returns null, destroying the handle,
    /// if the monitor does not report a usable brightness range.
    /// </summary>
    internal static DdcMonitor? TryCreate(IntPtr handle, string name)
    {
        if (TryRead(handle, out _, out var maximum) && maximum > 0)
            return new DdcMonitor(handle, name, maximum);

        NativeMethods.DestroyPhysicalMonitor(handle);
        return null;
    }

    public int ReadBrightness()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!TryRead(_handle, out var current, out _))
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"Reading brightness from {Name} failed.");
            return (int)Math.Round(Math.Min(current, _maximum) * 100.0 / _maximum, MidpointRounding.AwayFromZero);
        }
    }

    public void SetBrightness(int percent)
    {
        var raw = (uint)Math.Round(Math.Clamp(percent, 0, 100) * _maximum / 100.0, MidpointRounding.AwayFromZero);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!NativeMethods.SetVCPFeature(_handle, NativeMethods.VcpBrightness, raw))
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"Setting brightness on {Name} failed.");
        }
    }

    private static bool TryRead(IntPtr handle, out uint current, out uint maximum)
    {
        for (var attempt = 1; ; attempt++)
        {
            if (NativeMethods.GetVCPFeatureAndVCPFeatureReply(handle, NativeMethods.VcpBrightness, out _, out current, out maximum))
                return true;
            if (attempt == ReadAttempts) return false;
            Thread.Sleep(50);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            NativeMethods.DestroyPhysicalMonitor(_handle);
        }
    }
}
