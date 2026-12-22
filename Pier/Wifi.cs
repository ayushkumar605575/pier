using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.Networking.Connectivity;

namespace Pier;

/// <summary>The current Wi-Fi network, the saved ones, and the Wi-Fi switch.
/// Pier deliberately never lists or scans for nearby networks: Windows treats that as reading this PC's precise location.
/// Windows' own list, one click away, does it instead.</summary>
internal static class Wifi
{
    internal sealed record State(bool Present, bool On, bool HardwareOff, string Profile, string Name, int Bars, double Mbps, List<string> Saved);
    private const int RadioState = 4; // the only thing ever asked with WlanQueryInterface

    [StructLayout(LayoutKind.Sequential)] public struct Connection { public int Mode; public IntPtr Profile, Ssid, Bssids; public int Type, Flags; }
    [StructLayout(LayoutKind.Sequential)] public struct Radio { public int Phy, Software, Hardware; } // 1 on, 2 off
    [DllImport("wlanapi", ExactSpelling = true)] private static extern int WlanOpenHandle(int version, IntPtr r, out int got, out IntPtr h);
    [DllImport("wlanapi", ExactSpelling = true)] private static extern int WlanCloseHandle(IntPtr h, IntPtr r);
    [DllImport("wlanapi", ExactSpelling = true)] private static extern void WlanFreeMemory(IntPtr p);
    [DllImport("wlanapi", ExactSpelling = true)] private static extern int WlanEnumInterfaces(IntPtr h, IntPtr r, out IntPtr list);
    [DllImport("wlanapi", ExactSpelling = true)] private static extern int WlanGetProfileList(IntPtr h, ref Guid card, IntPtr r, out IntPtr list);
    [DllImport("wlanapi", ExactSpelling = true)] private static extern int WlanQueryInterface(IntPtr h, ref Guid card, int what, IntPtr r, out int size, out IntPtr data, IntPtr type);
    [DllImport("wlanapi", ExactSpelling = true)] private static extern int WlanSetInterface(IntPtr h, ref Guid card, int what, int size, ref Radio data, IntPtr r);
    [DllImport("wlanapi", ExactSpelling = true)] private static extern int WlanConnect(IntPtr h, ref Guid card, ref Connection c, IntPtr r);
    [DllImport("wlanapi", ExactSpelling = true)] private static extern int WlanDisconnect(IntPtr h, ref Guid card, IntPtr r);

    /// <summary>Runs something with the first Wi-Fi card, if there is one.</summary>
    private static T With<T>(T none, Func<IntPtr, Guid, T> f)
    {
        IntPtr h;
        try { if (WlanOpenHandle(2, IntPtr.Zero, out _, out h) != 0) return none; } catch (DllNotFoundException) { return none; }
        try
        {
            if (WlanEnumInterfaces(h, IntPtr.Zero, out var list) != 0) return none;
            Guid card; try { if (Marshal.ReadInt32(list) == 0) return none; card = Marshal.PtrToStructure<Guid>(list + 8); } finally { WlanFreeMemory(list); }
            return f(h, card);
        }
        finally { WlanCloseHandle(h, IntPtr.Zero); }
    }
    private static List<Radio> Radios(IntPtr h, Guid card)
    {
        var all = new List<Radio>(); if (WlanQueryInterface(h, ref card, RadioState, IntPtr.Zero, out _, out var p, IntPtr.Zero) != 0) return all;
        try { int n = Math.Min(64, Marshal.ReadInt32(p)); for (int i = 0; i < n; i++) all.Add(Marshal.PtrToStructure<Radio>(p + 4 + i * 12)); } finally { WlanFreeMemory(p); }
        return all;
    }

    public static State Read()
    {
        var (profile, name, bars, mbps) = Current();
        return With(new State(false, false, false, "", "", 0, 0, new()), (h, card) =>
        {
            var saved = new List<string>();
            if (WlanGetProfileList(h, ref card, IntPtr.Zero, out var p) == 0)
                try { int n = Marshal.ReadInt32(p); for (int i = 0; i < n; i++) saved.Add(Marshal.PtrToStringUni(p + 8 + i * 516) ?? ""); } finally { WlanFreeMemory(p); }
            var r = Radios(h, card);
            return new State(true, r.Count == 0 || r.Any(x => x.Software == 1 && x.Hardware == 1), r.Count > 0 && r.All(x => x.Hardware == 2), profile, name, bars, mbps, saved.Where(s => s.Length > 0).Distinct().ToList());
        });
    }
    /// <summary>The connected network, from Windows' list of connections. This needs no location access.</summary>
    private static (string Profile, string Name, int Bars, double Mbps) Current()
    {
        try
        {
            foreach (var p in NetworkInformation.GetConnectionProfiles())
                if (p.IsWlanConnectionProfile && p.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None)
                {
                    string ssid = p.WlanConnectionProfileDetails.GetConnectedSsid();
                    if (ssid.Length > 0) return (p.ProfileName, ssid, p.GetSignalBars() ?? 0, (p.NetworkAdapter?.InboundMaxBitsPerSecond ?? 0) / 1e6);
                }
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException) { }
        return ("", "", 0, 0);
    }

    public static bool Switch(bool on) => With(false, (h, card) =>
    {
        bool ok = false; foreach (var r in Radios(h, card)) { var x = new Radio { Phy = r.Phy, Software = on ? 1 : 2, Hardware = r.Hardware }; ok |= WlanSetInterface(h, ref card, RadioState, 12, ref x, IntPtr.Zero) == 0; }
        return ok;
    });
    public static bool Disconnect() => With(false, (h, card) => WlanDisconnect(h, ref card, IntPtr.Zero) == 0);
    private static bool Start(string profile) => With(false, (h, card) =>
    {
        var name = Marshal.StringToHGlobalUni(profile);
        try { var c = new Connection { Profile = name, Type = 3 }; return WlanConnect(h, ref card, ref c, IntPtr.Zero) == 0; } finally { Marshal.FreeHGlobal(name); }
    });
    /// <summary>Connects to a saved network. If that fails, for example because it is out of range, goes back to the one in use before.</summary>
    public static async Task<bool> Connect(string profile)
    {
        string before = await Task.Run(() => Current().Profile); if (before == profile) return true;
        if (await Task.Run(() => Start(profile)))
            for (int i = 0; i < 24; i++) { await Task.Delay(500); if (await Task.Run(() => Current().Profile) == profile) return true; }
        if (before.Length > 0 && await Task.Run(() => Current().Profile) != before) await Task.Run(() => Start(before));
        return false;
    }
}
