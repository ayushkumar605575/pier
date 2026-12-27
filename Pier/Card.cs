using System;
using System.Runtime.InteropServices;

namespace Pier;

/// <summary>How much memory the graphics card holds for Pier. Windows knows it per program; nothing is drawn or kept open for the question.</summary>
internal static class Card
{
    [StructLayout(LayoutKind.Sequential)] private struct Info { public ulong Budget, Usage, Free, Reserved; }

    // The functions before the one that is used are only there to keep the order.
    [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFactory
    {
        void A1(); void A2(); void A3(); void A4(); void B1(); void B2(); void B3(); void B4(); void B5();
        [PreserveSig] int EnumAdapters1(uint i, [MarshalAs(UnmanagedType.IUnknown)] out object? adapter);
    }
    [ComImport, Guid("645967A4-1392-4310-A798-8053CE3E93FD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAdapter
    {
        void A1(); void A2(); void A3(); void A4(); void B1(); void B2(); void B3(); void C1(); void D1(); void E1(); void E2();
        [PreserveSig] int QueryVideoMemoryInfo(uint node, int group, out Info info);
    }

    /// <summary>In bytes, on all cards together; 0 if Windows doesn't say.</summary>
    public static long Used()
    {
        object? factory = null; long all = 0;
        try
        {
            var iid = typeof(IFactory).GUID; if (Native.CreateDXGIFactory1(ref iid, out factory) != 0 || factory is not IFactory f) return 0;
            for (uint i = 0; i < 8 && f.EnumAdapters1(i, out var one) == 0 && one != null; i++)
            {
                if (one is IAdapter a) for (int group = 0; group < 2; group++) if (a.QueryVideoMemoryInfo(0, group, out var info) == 0) all += (long)info.Usage; // its own memory, and what it borrows from the PC
                Marshal.ReleaseComObject(one);
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException or DllNotFoundException or EntryPointNotFoundException) { }
        finally { if (factory != null) Marshal.ReleaseComObject(factory); }
        return all;
    }
}
