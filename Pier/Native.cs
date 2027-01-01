using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace Pier;

/// <summary>Every native call the app makes. Pier.PrivacyCheck holds the matching allowlist.</summary>
internal static class Native
{
    public delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr l);
    public delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr l);

    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; public int Width => Right - Left; public int Height => Bottom - Top; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int W, H; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MONITORINFOEX
    {
        public int Size; public RECT Monitor, Work; public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct APPBARDATA { public int Size; public IntPtr Hwnd; public uint Callback, Edge; public RECT Rect; public IntPtr LParam; }
    [StructLayout(LayoutKind.Sequential)]
    public struct THUMBPROPS
    {
        public uint Flags; public RECT Dest, Source; public byte Opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool Visible;
        [MarshalAs(UnmanagedType.Bool)] public bool ClientOnly;
    }
    [StructLayout(LayoutKind.Sequential)] public struct SHQUERYRBINFO { public int Size; public long Bytes, Items; }
    [StructLayout(LayoutKind.Sequential)]
    public struct POWER { public byte AcLine, BatteryFlag, Percent, Status; public int LifeTime, FullLifeTime; }
    [StructLayout(LayoutKind.Sequential)]
    public struct HEAPOPTIMIZE { public uint Version, Flags; }
    [StructLayout(LayoutKind.Sequential)]
    public struct MEMORYSTATUSEX { public int Length; public uint Load; public ulong Total, Avail, TotalPage, AvailPage, TotalVirt, AvailVirt, AvailExt; }
    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAP { public int Type, Width, Height, WidthBytes; public ushort Planes, BitsPixel; public IntPtr Bits; }
    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFOHEADER { public int Size, Width, Height; public ushort Planes, BitCount; public uint Compression, SizeImage; public int Xppm, Yppm; public uint ClrUsed, ClrImportant; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] public struct PROPERTYKEY { public Guid Fmt; public uint Pid; }
    [StructLayout(LayoutKind.Sequential)] public struct PROPVARIANT { public ushort Vt, R1, R2, R3; public IntPtr P1, P2; }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IPropertyStore
    {
        void GetCount(out uint n); void GetAt(uint i, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
        void SetValue(ref PROPERTYKEY key, ref PROPVARIANT value); void Commit();
    }
    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr hbitmap); }

    public delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);

    [ComImport, Guid("7E9FB0D3-919F-4307-AB2E-9B1860310C93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItem2
    {
        [PreserveSig] int BindToHandler(IntPtr bc, ref Guid handler, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? o);
        [PreserveSig] int GetParent(out IntPtr p);
        [PreserveSig] int GetDisplayName(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string? name);
        [PreserveSig] int GetAttributes(uint mask, out uint a);
        [PreserveSig] int Compare(IntPtr other, uint hint, out int order);
        [PreserveSig] int GetPropertyStore(int flags, ref Guid iid, out IntPtr p);
        [PreserveSig] int GetPropertyStoreWithCreateObject(int flags, IntPtr create, ref Guid iid, out IntPtr p);
        [PreserveSig] int GetPropertyStoreForKeys(IntPtr keys, uint n, int flags, ref Guid iid, out IntPtr p);
        [PreserveSig] int GetPropertyDescriptionList(ref PROPERTYKEY key, ref Guid iid, out IntPtr p);
        [PreserveSig] int Update(IntPtr bc);
        [PreserveSig] int GetProperty(ref PROPERTYKEY key, out PROPVARIANT v);
        [PreserveSig] int GetCLSID(ref PROPERTYKEY key, out Guid g);
        [PreserveSig] int GetFileTime(ref PROPERTYKEY key, out long t);
        [PreserveSig] int GetInt32(ref PROPERTYKEY key, out int i);
        [PreserveSig] int GetString(ref PROPERTYKEY key, [MarshalAs(UnmanagedType.LPWStr)] out string? s);
    }
    [ComImport, Guid("70629033-E363-4A28-A567-0DB78006E6D7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IEnumShellItems { [PreserveSig] int Next(uint n, [MarshalAs(UnmanagedType.IUnknown)] out object? item, out uint got); }

    // Out-of-context only: Windows queues these to our own thread and no code enters other processes.
    [DllImport("user32", ExactSpelling = true)] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc cb, uint pid, uint tid, uint flags);
    [DllImport("user32", ExactSpelling = true)] public static extern bool UnhookWinEvent(IntPtr hook);
    public static IntPtr Listen(uint min, uint max, WinEventProc cb) => SetWinEventHook(min, max, IntPtr.Zero, cb, 0, 0, 2 /* out of context, skip own process */);

    [DllImport("user32", ExactSpelling = true)] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
    [DllImport("user32", ExactSpelling = true)] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern IntPtr GetPropW(IntPtr h, string name);
    [DllImport("user32", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern bool SetPropW(IntPtr h, string name, IntPtr value);
    [DllImport("user32", ExactSpelling = true)] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32", ExactSpelling = true)] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32", ExactSpelling = true)] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32", ExactSpelling = true)] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32", ExactSpelling = true)] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32", ExactSpelling = true)] private static extern bool IsWindowArranged(IntPtr h);
    /// <summary>Did Windows' own snapping place this window? Windows 10 before 1903 can't tell.</summary>
    public static bool Arranged(IntPtr h) { try { return IsWindowArranged(h); } catch (EntryPointNotFoundException) { return false; } }
    [DllImport("user32", ExactSpelling = true)] public static extern bool SetForegroundWindow(IntPtr h);
    [StructLayout(LayoutKind.Sequential)] private struct NOINPUT { public long Type, Position; public int Data, Flags; public long Time, Extra; } // an INPUT for the mouse with nothing in it, 40 bytes
    [DllImport("user32", ExactSpelling = true)] private static extern uint SendInput(uint n, ref NOINPUT i, int size);
    /// <summary>
    /// Gives one of Pier's own windows the keyboard. Windows refuses that to a program that got no click or key, as when the pointer only rests in a
    /// hot corner. It allows it to the one that sent the last input, so Pier sends an empty mouse event: no movement, no button, no key.
    /// </summary>
    public static void TakeKeyboard(IntPtr h)
    {
        if (SetForegroundWindow(h) && GetForegroundWindow() == h) return;
        var nothing = new NOINPUT(); SendInput(1, ref nothing, Marshal.SizeOf<NOINPUT>()); SetForegroundWindow(h);
    }
    [StructLayout(LayoutKind.Explicit, Size = 40)] private struct KEYINPUT { [FieldOffset(0)] public int Type; [FieldOffset(8)] public ushort Key; [FieldOffset(12)] public uint Flags; } // an INPUT for the keyboard
    [DllImport("user32", ExactSpelling = true, EntryPoint = "SendInput")] private static extern uint SendKeys(uint n, KEYINPUT[] keys, int size);
    /// <summary>Ctrl+Win with an arrow key: Windows' shortcut for the next workspace on that side, once for each step. Only because the user clicked a workspace in the top bar (Spaces.Go). Together with Ctrl+V and the empty key below these are the only keys Pier sends.</summary>
    public static void PressWorkspace(int by)
    {
        KEYINPUT K(ushort key, uint flags) => new() { Type = 1, Key = key, Flags = flags }; ushort arrow = by < 0 ? (ushort)0x25 : (ushort)0x27; var all = new System.Collections.Generic.List<KEYINPUT> { K(0x11, 0), K(0x5B, 1) }; // 1: a key outside the number pad, 2: let go
        for (int i = 0; i < Math.Abs(by); i++) { all.Add(K(arrow, 1)); all.Add(K(arrow, 3)); } all.Add(K(0x5B, 3)); all.Add(K(0x11, 2)); SendKeys((uint)all.Count, all.ToArray(), Marshal.SizeOf<KEYINPUT>());
    }
    /// <summary>Ctrl+V, and never anything else, and only because the user clicked "Paste" in the island (Offers.Paste).</summary>
    public static void PressPaste()
    {
        KEYINPUT K(ushort key, bool up) => new() { Type = 1, Key = key, Flags = up ? 2u : 0 }; var all = new[] { K(0x11, false), K(0x56, false), K(0x56, true), K(0x11, true) }; SendKeys(4, all, Marshal.SizeOf<KEYINPUT>());
    }
    // ---- moving a window from anywhere in it (Grab.cs) --------------------------------------------------------------
    public delegate IntPtr MouseProc(int code, IntPtr what, IntPtr about);
    [DllImport("user32", ExactSpelling = true, SetLastError = true)] private static extern IntPtr SetWindowsHookExW(int kind, MouseProc cb, IntPtr module, uint thread);
    [DllImport("user32", ExactSpelling = true)] public static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32", ExactSpelling = true)] public static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr what, IntPtr about);
    [DllImport("user32", ExactSpelling = true)] public static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32", ExactSpelling = true)] public static extern bool IsHungAppWindow(IntPtr h);
    [DllImport("user32", ExactSpelling = true)] public static extern IntPtr GetAncestor(IntPtr h, uint which);
    [DllImport("user32", ExactSpelling = true)] private static extern short GetAsyncKeyState(int key);
    /// <summary>Windows asks this function about each event of the mouse before it goes on. Only of the mouse: 14 is its number, and the privacy check fails the build for any other, such as the keyboard's.</summary>
    public static IntPtr HookMouse(MouseProc cb) => SetWindowsHookExW(14, cb, Marshal.GetHINSTANCE(typeof(Native).Module), 0);
    /// <summary>Which of Alt (1), Ctrl (2), Shift (4) and Win (8) are held now. The privacy check fails the build if any other key is asked for.</summary>
    public static int ModsHeld() => (GetAsyncKeyState(0x12) < 0 ? 1 : 0) | (GetAsyncKeyState(0x11) < 0 ? 2 : 0) | (GetAsyncKeyState(0x10) < 0 ? 4 : 0) | (GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0 ? 8 : 0);
    /// <summary>A key that no keyboard has and no program knows. Without it, letting go of Alt or Win after moving a window would open a menu or Start, as if that key had been pressed alone.</summary>
    public static void PressNothing() { KEYINPUT K(uint flags) => new() { Type = 1, Key = 0xE8, Flags = flags }; SendKeys(2, new[] { K(0), K(2) }, Marshal.SizeOf<KEYINPUT>()); }
    [DllImport("user32", ExactSpelling = true, EntryPoint = "SendInput")] private static extern uint SendClick(uint n, MOUSEINPUT[] i, int size);
    [StructLayout(LayoutKind.Explicit, Size = 40)] private struct MOUSEINPUT { [FieldOffset(0)] public int Type; [FieldOffset(20)] public uint Flags; [FieldOffset(32)] public IntPtr Extra; } // an INPUT for the mouse
    /// <summary>Marks a click that Pier only hands on.</summary>
    public static readonly IntPtr HandedOn = new(0x50494552);
    /// <summary>The user's own click, which was held back to see whether a window would be moved or sized, and wasn't.</summary>
    public static void HandOnClick(bool right) => SendClick(2, new[] { new MOUSEINPUT { Flags = right ? 8u : 2, Extra = HandedOn }, new MOUSEINPUT { Flags = right ? 16u : 4, Extra = HandedOn } }, Marshal.SizeOf<MOUSEINPUT>());

    private static readonly uint _hello = RegisterWindowMessageW("Pier Reaches You");
    /// <summary>Windows lets no program send keys to one that runs as administrator, and doesn't say so. It does say so for a message, so an empty one that no program knows is tried first.</summary>
    public static bool Reachable(IntPtr h) => PostMessageW(h, _hello, IntPtr.Zero, IntPtr.Zero);
    [DllImport("user32", ExactSpelling = true)] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32", ExactSpelling = true, EntryPoint = "ShowWindowAsync")] private static extern bool AskToShow(IntPtr h, int cmd);
    /// <summary>
    /// Minimizes, restores or maximizes a window of any program. Windows refuses that for a program that runs as administrator (Task Manager, for example), but lets
    /// through what a click on its title bar would send: minimize and restore, not maximize. A window with an open dialog ignores even that.
    /// </summary>
    public static bool ShowWindowAsync(IntPtr h, int cmd)
    {
        if (AskToShow(h, cmd)) return true;
        int press = cmd switch { 6 or 7 when !IsIconic(h) => 0xF020, 9 => 0xF120, 3 or 4 when IsIconic(h) => 0xF120 /* one that was maximized comes back maximized */, _ => 0 }; return press != 0 && Press(h, press);
    }
    /// <summary>Closes a window as its own close button would.</summary>
    public static bool CloseWindow(IntPtr h) => PostMessageW(h, 0x10, IntPtr.Zero, IntPtr.Zero) || Press(h, 0xF060);
    private static bool Press(IntPtr h, int button) => PostMessageW(h, 0x112 /* WM_SYSCOMMAND */, new IntPtr(button), IntPtr.Zero);
    [DllImport("user32", ExactSpelling = true)] public static extern bool PostMessageW(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32", ExactSpelling = true)] public static extern IntPtr GetWindowLongPtrW(IntPtr h, int i);
    [DllImport("user32", ExactSpelling = true)] public static extern IntPtr SetWindowLongPtrW(IntPtr h, int i, IntPtr v);
    [DllImport("user32", ExactSpelling = true)] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
    [DllImport("user32", ExactSpelling = true)] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32", ExactSpelling = true)] public static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32", ExactSpelling = true)] public static extern IntPtr GetWindowDpiAwarenessContext(IntPtr h);
    [DllImport("user32", ExactSpelling = true)] public static extern int GetAwarenessFromDpiAwarenessContext(IntPtr c);
    /// <summary>A program that doesn't follow the scale of each screen, so Windows scales it by itself.</summary>
    public static bool Unaware(IntPtr h) => GetAwarenessFromDpiAwarenessContext(GetWindowDpiAwarenessContext(h)) is 0 or 1;
    [DllImport("user32", ExactSpelling = true)] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32", ExactSpelling = true)] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowW(string? cls, string? title);
    // The window that receives the tray icons (Tray.cs). Its class name matters, and WPF chooses the names of its own windows itself.
    public delegate IntPtr WindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct WNDCLASS { public uint Style; public IntPtr Proc; public int ClassExtra, WindowExtra; public IntPtr Instance, Icon, Cursor, Background; public string? Menu; public string Name; }
    [StructLayout(LayoutKind.Sequential)] public struct COPYDATA { public IntPtr Kind; public int Size; public IntPtr Data; }
    [DllImport("user32", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern ushort RegisterClassW(ref WNDCLASS c);
    [DllImport("user32", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern IntPtr CreateWindowExW(uint ex, string cls, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32", ExactSpelling = true)] public static extern IntPtr DefWindowProcW(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32", ExactSpelling = true)] public static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32", ExactSpelling = true)] public static extern bool AllowSetForegroundWindow(uint pid);
    [DllImport("user32", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string? cls, string? title);
    [DllImport("user32", ExactSpelling = true)] public static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc cb, IntPtr l);
    [DllImport("user32", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfoW(IntPtr m, ref MONITORINFOEX i);
    [DllImport("user32", ExactSpelling = true)] public static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessageW(string s);
    [DllImport("user32", ExactSpelling = true)] public static extern bool LockWorkStation();
    [DllImport("shcore", ExactSpelling = true)] public static extern int GetDpiForMonitor(IntPtr m, int type, out uint x, out uint y);
    [DllImport("kernel32", ExactSpelling = true)] public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32", ExactSpelling = true)] public static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, StringBuilder s, ref int n);
    [DllImport("kernel32", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern int GetApplicationUserModelId(IntPtr h, ref int n, StringBuilder s);
    [DllImport("kernel32", ExactSpelling = true)] public static extern bool GetSystemPowerStatus(out POWER p);
    [DllImport("kernel32", ExactSpelling = true)] public static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32", ExactSpelling = true)] public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    [DllImport("d3d11", ExactSpelling = true)] public static extern int D3D11CreateDevice(IntPtr adapter, int kind, IntPtr software, uint flags, IntPtr levels, uint count, uint sdk, out IntPtr device, out int level, out IntPtr context);
    [DllImport("kernel32", ExactSpelling = true)] public static extern bool HeapSetInformation(IntPtr heap /* zero: all */, int what, ref HEAPOPTIMIZE how, IntPtr size);
    [DllImport("dwmapi", ExactSpelling = true)] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int size);
    [DllImport("dwmapi", ExactSpelling = true)] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT v, int size);
    [DllImport("dwmapi", ExactSpelling = true)] public static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int size);
    [DllImport("dwmapi", ExactSpelling = true)] public static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr id);
    [DllImport("dwmapi", ExactSpelling = true)] public static extern int DwmFlush();
    [DllImport("dxgi", ExactSpelling = true)] public static extern int CreateDXGIFactory1(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? factory); // only for Card.cs
    [DllImport("user32", ExactSpelling = true)] public static extern bool SetWindowDisplayAffinity(IntPtr h, uint how);
    [DllImport("dwmapi", ExactSpelling = true)] public static extern int DwmUnregisterThumbnail(IntPtr id);
    [DllImport("dwmapi", ExactSpelling = true)] public static extern int DwmUpdateThumbnailProperties(IntPtr id, ref THUMBPROPS p);
    [DllImport("dwmapi", ExactSpelling = true)] public static extern int DwmQueryThumbnailSourceSize(IntPtr id, out SIZE s);
    [DllImport("shell32", ExactSpelling = true)] public static extern IntPtr SHAppBarMessage(uint m, ref APPBARDATA d);
    [DllImport("shlwapi", ExactSpelling = true)] public static extern IntPtr SHAllocShared(IntPtr data, int size, uint pid); // memory that one other program can open (Tray.cs)
    [DllImport("shlwapi", ExactSpelling = true)] public static extern IntPtr SHLockShared(IntPtr h, uint pid);
    [DllImport("shlwapi", ExactSpelling = true)] public static extern bool SHUnlockShared(IntPtr data);
    [DllImport("shlwapi", ExactSpelling = true)] public static extern bool SHFreeShared(IntPtr h, uint pid);
    [DllImport("shell32", ExactSpelling = true, CharSet = CharSet.Unicode)]
    public static extern int SHCreateItemFromParsingName(string path, IntPtr bc, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? item);
    [DllImport("shell32", ExactSpelling = true)]
    public static extern int SHGetPropertyStoreForWindow(IntPtr h, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? store);
    [DllImport("shell32", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern int SHQueryRecycleBinW(string? root, ref SHQUERYRBINFO i);
    [DllImport("shell32", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern int SHEmptyRecycleBinW(IntPtr h, string? root, uint flags);
    [DllImport("ole32", ExactSpelling = true)] public static extern int PropVariantClear(ref PROPVARIANT v);
    [DllImport("gdi32", ExactSpelling = true)] public static extern int GetObjectW(IntPtr h, int n, out BITMAP b);
    [DllImport("gdi32", ExactSpelling = true)] public static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER bi, uint usage);
    [DllImport("gdi32", ExactSpelling = true)] public static extern bool DeleteObject(IntPtr h);
    [DllImport("gdi32", ExactSpelling = true)] public static extern IntPtr CreateCompatibleDC(IntPtr h);
    [DllImport("gdi32", ExactSpelling = true)] public static extern bool DeleteDC(IntPtr h);

    [StructLayout(LayoutKind.Sequential)] public struct WINDOWPLACEMENT { public int Length, Flags, ShowCmd; public POINT Min, Max; public RECT Normal; }
    [StructLayout(LayoutKind.Sequential)] public struct ANIMATIONINFO { public int Size, MinAnimate; }
    [DllImport("user32", ExactSpelling = true)] public static extern bool GetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT p);
    [DllImport("user32", ExactSpelling = true)] public static extern bool SetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT p);
    public static WINDOWPLACEMENT Placement(IntPtr h) { var p = new WINDOWPLACEMENT { Length = Marshal.SizeOf<WINDOWPLACEMENT>() }; GetWindowPlacement(h, ref p); return p; }
    [DllImport("user32", ExactSpelling = true)] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint key);
    [DllImport("user32", ExactSpelling = true)] public static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32", ExactSpelling = true)] public static extern bool RegisterShellHookWindow(IntPtr h); // only posts "window flashed" messages to us
    [DllImport("user32", ExactSpelling = true)] public static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32", ExactSpelling = true)] public static extern bool SystemParametersInfoW(uint action, uint n, ref ANIMATIONINFO a, uint flags);
    [DllImport("user32", ExactSpelling = true)] public static extern bool SystemParametersInfoW(uint action, uint n, ref int v, uint flags);
    [DllImport("user32", ExactSpelling = true)] public static extern bool SystemParametersInfoW(uint action, uint n, IntPtr v, uint flags);
    [DllImport("user32", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern bool SystemParametersInfoW(uint action, uint n, string s, uint flags);
    [DllImport("user32", ExactSpelling = true)] public static extern IntPtr SendMessageTimeoutW(IntPtr h, uint m, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr result);
    [DllImport("user32", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern IntPtr SendMessageTimeoutW(IntPtr h, uint m, IntPtr w, string l, uint flags, uint ms, out IntPtr result);
    [DllImport("powrprof", ExactSpelling = true)] public static extern bool SetSuspendState(bool hibernate, bool force, bool disableWake);
    // Local adapter byte counters, for the network speed display. Reads statistics; opens no connection.
    [DllImport("iphlpapi", ExactSpelling = true)] public static extern int GetIfTable2(out IntPtr table);
    [DllImport("iphlpapi", ExactSpelling = true)] public static extern int GetIfEntry2([In, Out] byte[] row);
    [DllImport("iphlpapi", ExactSpelling = true)] public static extern void FreeMibTable(IntPtr table);
    // Asks Windows to tell Pier when the screen's brightness changes.
    [DllImport("user32", ExactSpelling = true)] public static extern IntPtr RegisterPowerSettingNotification(IntPtr h, ref Guid setting, int flags);
    // Laptop screen brightness only (\\.\LCD).
    [DllImport("kernel32", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr sec, uint how, uint flags, IntPtr template);
    [DllImport("kernel32", ExactSpelling = true)] public static extern bool DeviceIoControl(IntPtr h, uint code, byte[]? input, int inSize, byte[]? output, int outSize, out int got, IntPtr overlapped);

    [DllImport("advapi32", ExactSpelling = true)] public static extern int RegNotifyChangeKeyValue(IntPtr key, bool subkeys, uint filter, IntPtr signal, bool async);
    [DllImport("user32", ExactSpelling = true)] public static extern int GetKeyboardLayoutList(int n, [Out] IntPtr[]? list);
    [DllImport("user32", ExactSpelling = true)] public static extern IntPtr GetMessageExtraInfo();
    [StructLayout(LayoutKind.Sequential)] private struct LASTINPUT { public int Size; public uint Time; }
    [DllImport("user32", ExactSpelling = true)] private static extern bool GetLastInputInfo(ref LASTINPUT i);
    /// <summary>Seconds since the last key press or mouse movement. Windows tells only when that was, not what it was.</summary>
    public static double Idle() { var i = new LASTINPUT { Size = 8 }; return GetLastInputInfo(ref i) ? unchecked((uint)Environment.TickCount - i.Time) / 1000.0 : 0; }
    // External monitors: which there are, and their brightness.
    [StructLayout(LayoutKind.Sequential, Pack = 4)] public struct DisplayPath { public long SourceAdapter; public uint SourceId, SourceMode, SourceState; public long TargetAdapter; public uint TargetId, TargetMode, Technology, Rotation, Scaling, RateUp, RateDown, Lines; public int Available; public uint TargetState, Flags; }
    [StructLayout(LayoutKind.Sequential, Pack = 4, CharSet = CharSet.Unicode)] public struct DisplaySourceName { public int Type, Size; public long Adapter; public uint Id; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; }
    [StructLayout(LayoutKind.Sequential, Pack = 4, CharSet = CharSet.Unicode)] public struct DisplayTargetName { public int Type, Size; public long Adapter; public uint Id, Flags, Technology; public ushort Maker, Product; public uint Connector; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Path; }
    [StructLayout(LayoutKind.Sequential, Pack = 1, CharSet = CharSet.Unicode)] public struct PhysicalMonitor { public IntPtr Handle; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description; }
    [DllImport("user32", ExactSpelling = true)] public static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32", ExactSpelling = true)] public static extern int QueryDisplayConfig(uint flags, ref uint paths, [Out] DisplayPath[] path, ref uint modes, [Out] byte[] mode, IntPtr topology);
    [DllImport("user32", ExactSpelling = true)] public static extern int DisplayConfigGetDeviceInfo(ref DisplaySourceName name);
    [DllImport("user32", ExactSpelling = true)] public static extern int DisplayConfigGetDeviceInfo(ref DisplayTargetName name);
    [DllImport("dxva2", ExactSpelling = true)] public static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr monitor, out uint n);
    [DllImport("dxva2", ExactSpelling = true)] public static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr monitor, uint n, [Out] PhysicalMonitor[] list);
    [DllImport("dxva2", ExactSpelling = true)] public static extern bool DestroyPhysicalMonitors(uint n, [In] PhysicalMonitor[] list);
    [DllImport("dxva2", ExactSpelling = true)] public static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr h, byte code, IntPtr type, out uint now, out uint most);
    [DllImport("dxva2", ExactSpelling = true)] public static extern bool SetVCPFeature(IntPtr h, byte code, uint value);
    // Asks Windows not to go to sleep by itself. It counts for the calling thread, and ends with it.
    [DllImport("kernel32", ExactSpelling = true)] public static extern uint SetThreadExecutionState(uint state);
    // The whole screen without colours, for bedtime mode. The matrix has 5 x 5 numbers.
    [DllImport("magnification", ExactSpelling = true)] public static extern bool MagInitialize();
    [DllImport("magnification", ExactSpelling = true)] public static extern bool MagUninitialize();
    [DllImport("magnification", ExactSpelling = true)] public static extern bool MagSetFullscreenColorEffect(float[] matrix);
    [StructLayout(LayoutKind.Sequential)] public struct QUEUEOPTIONS { public int Size, Thread, Apartment; }
    [DllImport("coremessaging", ExactSpelling = true)] public static extern int CreateDispatcherQueueController(QUEUEOPTIONS o, out IntPtr controller);
    [DllImport("user32", ExactSpelling = true)] public static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("powrprof", ExactSpelling = true)] public static extern int PowerSetActiveOverlayScheme(Guid mode);
    [DllImport("powrprof", ExactSpelling = true)] public static extern int PowerGetEffectiveOverlayScheme(out Guid mode);

    public static IntPtr ListenThread(uint ev, WinEventProc cb, uint thread) => SetWinEventHook(ev, ev, IntPtr.Zero, cb, 0, thread, 2);

    /// <summary>Where a window is, or would be if it weren't minimized.</summary>
    public static RECT RestoredRect(IntPtr h)
    {
        if (!IsIconic(h)) { GetWindowRect(h, out var r); return r; }
        var p = new WINDOWPLACEMENT { Length = Marshal.SizeOf<WINDOWPLACEMENT>() }; GetWindowPlacement(h, ref p);
        var mon = Monitors().Find(x => x.Handle == MonitorFromWindow(h, 2));
        if (mon == null) return p.Normal;
        if ((p.Flags & 2) != 0) return mon.Work;
        return Shift(p, mon);
    }
    /// <summary>The size and place a maximized window goes back to.</summary>
    public static RECT NormalRect(IntPtr h)
    {
        var p = new WINDOWPLACEMENT { Length = Marshal.SizeOf<WINDOWPLACEMENT>() }; GetWindowPlacement(h, ref p); var mon = Monitors().Find(x => x.Handle == MonitorFromWindow(h, 2)); return mon == null ? p.Normal : Shift(p, mon);
    }
    /// <summary>Gives a window a place in pixels of the screen, and shows, minimizes or maximizes it. Works for a minimized one too, without opening it.</summary>
    /// <param name="show">4: open without the keyboard, 7: minimized, 3: maximized.</param>
    /// <param name="max">Is it maximized once it opens?</param>
    public static WINDOWPLACEMENT PlaceAs(IntPtr h, RECT to, MonitorInfo mon, int show, bool max)
    {
        int dx = mon.Work.Left - mon.Bounds.Left, dy = mon.Work.Top - mon.Bounds.Top; var p = Placement(h); p.ShowCmd = show; p.Flags = 4 /* a hung app can't hold Pier up */ | (max ? 2 : 0);
        p.Normal = new RECT { Left = to.Left - dx, Right = to.Right - dx, Top = to.Top - dy, Bottom = to.Bottom - dy }; SetWindowPlacement(h, ref p); return p;
    }
    private static RECT Shift(WINDOWPLACEMENT p, MonitorInfo mon)
    {
        int dx = mon.Work.Left - mon.Bounds.Left, dy = mon.Work.Top - mon.Bounds.Top; // placement counts from the work area
        return new RECT { Left = p.Normal.Left + dx, Right = p.Normal.Right + dx, Top = p.Normal.Top + dy, Bottom = p.Normal.Bottom + dy };
    }

    public const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    public const long WS_EX_TOPMOST = 8, WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x08000000;
    public const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10;
    public static readonly IntPtr HWND_TOPMOST = new(-1), HWND_NOTOPMOST = new(-2);

    public static string Text(IntPtr h) { var s = new StringBuilder(512); GetWindowTextW(h, s, s.Capacity); return s.ToString(); }
    public static string Class(IntPtr h) { var s = new StringBuilder(256); GetClassNameW(h, s, s.Capacity); return s.ToString(); }

    /// <summary>The Store-app ID of a process, or null for ordinary programs.</summary>
    public static string? PackagedId(uint pid)
    {
        var p = OpenProcess(0x1000, false, pid);
        if (p == IntPtr.Zero) return null;
        try { int n = 256; var s = new StringBuilder(n); return GetApplicationUserModelId(p, ref n, s) == 0 ? s.ToString() : null; }
        finally { CloseHandle(p); }
    }

    public static string? ExePath(uint pid)
    {
        var p = OpenProcess(0x1000 /* query limited information only */, false, pid);
        if (p == IntPtr.Zero) return null;
        try { var s = new StringBuilder(1024); int n = s.Capacity; return QueryFullProcessImageNameW(p, 0, s, ref n) ? s.ToString() : null; }
        finally { CloseHandle(p); }
    }

    /// <summary>The AppUserModelID a window declares, or null.</summary>
    public static string? AppId(IntPtr h)
    {
        var iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(h, ref iid, out var store) != 0 || store == null) return null;
        try
        {
            var key = new PROPERTYKEY { Fmt = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Pid = 5 };
            if (store.GetValue(ref key, out var v) != 0) return null;
            string? s = v.Vt == 31 ? Marshal.PtrToStringUni(v.P1) : null;
            PropVariantClear(ref v);
            return string.IsNullOrEmpty(s) ? null : s;
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    /// <summary>Styles one of our own windows so it never takes focus or shows in Alt+Tab.</summary>
    public static void MakeOverlay(IntPtr h, bool noActivate = true)
    {
        long ex = (long)GetWindowLongPtrW(h, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | (noActivate ? WS_EX_NOACTIVATE : 0);
        SetWindowLongPtrW(h, GWL_EXSTYLE, new IntPtr(ex));
    }

    public sealed record MonitorInfo(IntPtr Handle, string Device, RECT Bounds, RECT Work, bool Primary, double Scale);

    private static List<MonitorInfo> _lastMonitors = new();
    /// <summary>The screens there are. For a moment there can be none, as when the only one is unplugged: then those that were there last.</summary>
    public static List<MonitorInfo> Monitors()
    {
        var list = new List<MonitorInfo>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (m, _, _, _) =>
        {
            var i = new MONITORINFOEX { Size = Marshal.SizeOf<MONITORINFOEX>(), Device = "" };
            if (GetMonitorInfoW(m, ref i))
            {
                double scale = GetDpiForMonitor(m, 0, out var dx, out _) == 0 ? dx / 96.0 : 1;
                list.Add(new MonitorInfo(m, i.Device, i.Monitor, i.Work, (i.Flags & 1) != 0, scale));
            }
            return true;
        }, IntPtr.Zero);
        if (list.Count == 0) return new(_lastMonitors); _lastMonitors = new(list); return list;
    }
}
