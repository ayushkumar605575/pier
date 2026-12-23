using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Pier;

/// <summary>
/// Speaks to external monitors through Windows (DDC/CI): brightness only. The list of a monitor's abilities is never read, because on some
/// monitors that alone can crash Windows. Handles are opened for one question and closed again, so none outlives an unplugged monitor.
/// </summary>
internal sealed class MonitorLink : IMonitorLink
{
    private const byte Brightness = 0x10;

    public List<Display> Displays()
    {
        var list = new List<Display>(); Native.DisplayPath[] paths; uint n, modes;
        do { if (Native.GetDisplayConfigBufferSizes(2 /* active ones */, out n, out modes) != 0) return list; paths = new Native.DisplayPath[n]; int error = Native.QueryDisplayConfig(2, ref n, paths, ref modes, new byte[modes * 64], IntPtr.Zero); if (error == 0) break; if (error != 122 /* it changed in between */) return list; } while (true);
        foreach (var same in paths.Take((int)n).GroupBy(p => (p.SourceAdapter, p.SourceId))) // several monitors showing the same picture are one screen
        {
            var from = new Native.DisplaySourceName { Type = 1, Size = Marshal.SizeOf<Native.DisplaySourceName>(), Adapter = same.Key.SourceAdapter, Id = same.Key.SourceId, Device = "" }; if (Native.DisplayConfigGetDeviceInfo(ref from) != 0) continue;
            bool own = same.Any(p => p.Technology is 0x80000000 or 6 or 11 or 13); string name = "", key = "";
            foreach (var p in same)
            {
                var to = new Native.DisplayTargetName { Type = 2, Size = Marshal.SizeOf<Native.DisplayTargetName>(), Adapter = p.TargetAdapter, Id = p.TargetId, Name = "", Path = "" }; if (Native.DisplayConfigGetDeviceInfo(ref to) != 0) continue;
                key += to.Path; if (to.Name.Length > 0 && !name.Contains(to.Name)) name += (name.Length > 0 ? " + " : "") + to.Name;
            }
            list.Add(new Display(from.Device, key.Length > 0 ? key : from.Device, name, own));
        }
        return list;
    }

    public (int Now, int Most)? Read(Display d) => With<(int, int)?>(d, h => Native.GetVCPFeatureAndVCPFeatureReply(h, Brightness, IntPtr.Zero, out uint now, out uint most) && most is > 0 and <= 0xFFFF ? ((int)now, (int)most) : null).FirstOrDefault(r => r != null);
    public bool Write(Display d, int value) => With(d, h => Native.SetVCPFeature(h, Brightness, (uint)value)).Any(ok => ok);

    private static List<T> With<T>(Display d, Func<IntPtr, T> use)
    {
        var all = new List<T>(); if (d.BuiltIn || Native.Monitors().Find(m => m.Device == d.Device) is not { } mon || !Native.GetNumberOfPhysicalMonitorsFromHMONITOR(mon.Handle, out uint n) || n is 0 or > 16) return all;
        var list = new Native.PhysicalMonitor[n]; if (!Native.GetPhysicalMonitorsFromHMONITOR(mon.Handle, n, list)) return all;
        try { foreach (var p in list) all.Add(use(p.Handle)); } finally { Native.DestroyPhysicalMonitors(n, list); } return all;
    }
}
