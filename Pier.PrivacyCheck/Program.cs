// Runs after every build of Pier and fails the build if the app gains a network, keyboard hook, injection,
// location or notification API, or one for the clipboard beyond what the history needs. Native imports are an allowlist:
// anything not named here is rejected, so new ones need a deliberate edit to this file.
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

string[] bannedNamespaces =
{
    "System.Net", "System.IO.Pipes", "Windows.Web", "Windows.Networking", "Windows.Devices.Geolocation",
    "Windows.UI.Notifications", "Windows.ApplicationModel.DataTransfer", "Windows.Media.Capture",
    "Windows.Devices.Radios", "Windows.Graphics.Capture", "Windows.Security.Credentials", "Windows.System.UserProfile",
    "Microsoft.VisualBasic", "System.Reflection.Emit"
};
string[] allowedNamespaces = { "Windows.Networking.Connectivity" }; // local connection status only
// Reading other apps' notifications, which the user has to turn on (News.cs). Only these types: none that sends or removes one.
string[] allowedTypes =
{
    "Windows.UI.Notifications.Management.UserNotificationListener", "Windows.UI.Notifications.Management.UserNotificationListenerAccessStatus",
    "Windows.UI.Notifications.UserNotification", "Windows.UI.Notifications.Notification", "Windows.UI.Notifications.NotificationVisual",
    "Windows.UI.Notifications.NotificationBinding", "Windows.UI.Notifications.AdaptiveNotificationText", "Windows.UI.Notifications.KnownNotificationBindings",
    "Windows.UI.Notifications.NotificationKinds",
    // The switches for Bluetooth and the hotspot in the quick settings (Quick.cs, the only file that uses these). Left out on purpose: whatever reads or changes the name and password of the hotspot, or tells who uses it.
    "Windows.Devices.Radios.Radio", "Windows.Devices.Radios.RadioKind", "Windows.Devices.Radios.RadioState", "Windows.Devices.Radios.RadioAccessStatus",
    "Windows.Networking.NetworkOperators.NetworkOperatorTetheringManager", "Windows.Networking.NetworkOperators.NetworkOperatorTetheringOperationResult", "Windows.Networking.NetworkOperators.TetheringOperationStatus",
    "Windows.Networking.NetworkOperators.TetheringOperationalState", "Windows.Networking.NetworkOperators.TetheringCapability",
    // The camera mirror, which the user has to turn on (Mirror.cs, the only file that uses these). They open a camera and hand over one picture after the other.
    // Left out on purpose: whatever takes photographs, records, or listens (LowLagPhotoCapture, LowLagMediaRecording, AppCapture and others).
    "Windows.Media.Capture.MediaCapture", "Windows.Media.Capture.MediaCaptureInitializationSettings", "Windows.Media.Capture.MediaCaptureSharingMode",
    "Windows.Media.Capture.MediaCaptureMemoryPreference", "Windows.Media.Capture.StreamingCaptureMode", "Windows.Media.Capture.MediaStreamType",
    "Windows.Media.Capture.MediaCaptureFailedEventHandler", "Windows.Media.Capture.MediaCaptureFailedEventArgs",
    "Windows.Media.Capture.Frames.MediaFrameReader", "Windows.Media.Capture.Frames.MediaFrameReference", "Windows.Media.Capture.Frames.VideoMediaFrame",
    "Windows.Media.Capture.Frames.VideoMediaFrameFormat", "Windows.Media.Capture.Frames.MediaFrameFormat", "Windows.Media.Capture.Frames.MediaFrameSource",
    "Windows.Media.Capture.Frames.MediaFrameSourceInfo", "Windows.Media.Capture.Frames.MediaFrameSourceKind", "Windows.Media.Capture.Frames.MediaFrameArrivedEventArgs",
    "Windows.Media.Capture.Frames.MediaFrameReaderAcquisitionMode", "Windows.Media.Capture.Frames.MediaFrameReaderStartStatus"
};
string[] bannedTypes =
{
    "System.Windows.Clipboard", "System.Windows.Forms.Clipboard", "System.Windows.Controls.WebBrowser",
    "System.Runtime.InteropServices.NativeLibrary", "System.Windows.Forms.SendKeys", "System.Windows.Navigation.NavigationWindow",
    "System.Windows.Controls.Frame"
};
var allowedImports = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
{
    "user32!EnumWindows", "user32!IsWindowVisible", "user32!IsWindow", "user32!IsIconic", "user32!GetWindow",
    "user32!GetWindowTextW", "user32!GetClassNameW", "user32!GetWindowThreadProcessId", "user32!GetForegroundWindow",
    "user32!SetForegroundWindow", "user32!ShowWindow", "user32!ShowWindowAsync", "user32!PostMessageW",
    "user32!GetWindowLongPtrW", "user32!SetWindowLongPtrW", "user32!SetWindowPos", "user32!GetWindowRect",
    "user32!SetCursorPos", // moves the pointer to another screen after the user switched there by key, or asked for it by key (Along.cs, off at first); reads nothing
    "user32!GetCursorPos", "user32!FindWindowW", "user32!FindWindowExW", "user32!EnumDisplayMonitors",
    "user32!GetMonitorInfoW", "user32!MonitorFromWindow", "user32!RegisterWindowMessageW", "user32!LockWorkStation",
    "user32!SetWinEventHook", "user32!UnhookWinEvent", // window events, out-of-context (nothing injected)
    "user32!IsWindowArranged", "user32!GetWindowPlacement", "user32!RegisterHotKey", "user32!UnregisterHotKey", // hot keys: Windows reports only the chosen combination
    // The icons that programs send to the taskbar (Tray.cs): an unseen window with the taskbar's name, which passes everything on. The last one lets
    // the program whose icon was clicked come to the front.
    "user32!RegisterClassW", "user32!CreateWindowExW", "user32!DefWindowProcW", "user32!DestroyWindow", "user32!AllowSetForegroundWindow",
    "user32!SetWindowDisplayAffinity", // leaves Pier's own island out of shared and recorded screens while the teleprompter is open; it hides, and reads nothing
    "user32!GetPropW", "user32!SetPropW", // the window that programs send their taskbar progress and badges to (Badges.cs)
    "user32!RegisterShellHookWindow", // "window is flashing" messages; despite the name, no hook is installed
    "user32!GetKeyboardLayout", "user32!SystemParametersInfoW", "user32!SendMessageTimeoutW", "user32!GetDpiForWindow",
    "user32!GetWindowDpiAwarenessContext", "user32!GetAwarenessFromDpiAwarenessContext", // whether Windows scales a program by itself, for a window dragged to another screen (Grab.cs)
    "powrprof!SetSuspendState", "user32!RegisterPowerSettingNotification", "iphlpapi!GetIfTable2", "iphlpapi!GetIfEntry2", "iphlpapi!FreeMibTable", "kernel32!CreateFileW", "kernel32!DeviceIoControl",
    "coremessaging!CreateDispatcherQueueController", "user32!SetLayeredWindowAttributes", // glass effect
    "powrprof!PowerSetActiveOverlayScheme", "powrprof!PowerGetEffectiveOverlayScheme",
    // Wi-Fi: the switch, saved networks, connecting. Left out on purpose, because Windows counts them as reading the location:
    // WlanScan, WlanGetAvailableNetworkList, WlanGetNetworkBssList. WlanQueryInterface is only asked for the switch's state.
    "wlanapi!WlanOpenHandle", "wlanapi!WlanCloseHandle", "wlanapi!WlanFreeMemory", "wlanapi!WlanEnumInterfaces", "wlanapi!WlanGetProfileList",
    "wlanapi!WlanQueryInterface", "wlanapi!WlanSetInterface", "wlanapi!WlanConnect", "wlanapi!WlanDisconnect",
    "advapi32!RegNotifyChangeKeyValue", // wakes Pier when Windows' own list of apps using the location changes, and for other settings of Windows
    // Which programs a camera is sending pictures to right now (InUse.cs): numbers of programs from Windows' camera service. The first two only start and stop the library that has the list.
    // Left out on purpose: everything else of it, which could open a camera or a microphone.
    "mfplat!MFStartup", "mfplat!MFShutdown", "mfsensorgroup!MFCreateSensorActivityMonitor",
    "user32!GetKeyboardLayoutList",
    "user32!IsHungAppWindow", // whether a window still answers (Frozen.cs): asks Windows, not the program, and reads nothing of it
    "user32!SetWindowPlacement", // puts a minimized window back on its screen when that is plugged in again; reads nothing
    "user32!GetMessageExtraInfo", // tells whether a click in one of Pier's own windows came from a finger
    "user32!SendInput", // one empty mouse event (Native.TakeKeyboard), so that Launchpad gets the keyboard when a hot corner opens it; Ctrl+V (Native.PressPaste), only when the user clicks "Paste" in the island; and Ctrl+Win with an arrow key (Native.PressWorkspace), only when the user clicks a workspace in the top bar. Moving a window from anywhere in it (Grab.cs, off at first) hands on the user's own click if no window was moved, and sends one key that no program knows (0xE8). Pier never sends other keys, clicks or movement
    // Moving a window from anywhere in it (Grab.cs, which the user has to turn on). The hook runs inside Pier, nothing is injected into other programs.
    // Below, two more checks make sure that it can only be one for the mouse, and that only Alt, Ctrl, Shift and Win can be asked for.
    "user32!SetWindowsHookExW", "user32!UnhookWindowsHookEx", "user32!CallNextHookEx", "user32!GetAsyncKeyState", "user32!WindowFromPoint", "user32!GetAncestor",
    "user32!GetLastInputInfo", // how long ago the last input was, never what it was: screen time stops counting when nobody is there
    "ntdll!NtQueryInformationFile", // which programs have a file, a folder or a stick open (Who.cs), only when the user asks. It can tell many things about a file; a check below makes sure that only this one is asked (47)
    "kernel32!SetThreadExecutionState", // "Keep awake": asks Windows not to go to sleep by itself; reads nothing
    // Brightness of external monitors. CapabilitiesRequestAndCapabilitiesReply and GetMonitorCapabilities are left out on purpose: reading a
    // monitor's list of abilities can crash Windows. The display configuration only tells which screen is a laptop's own, and the monitors' names.
    "dxva2!GetNumberOfPhysicalMonitorsFromHMONITOR", "dxva2!GetPhysicalMonitorsFromHMONITOR", "dxva2!DestroyPhysicalMonitors",
    "dxva2!GetVCPFeatureAndVCPFeatureReply", "dxva2!SetVCPFeature",
    "user32!GetDisplayConfigBufferSizes", "user32!QueryDisplayConfig", "user32!DisplayConfigGetDeviceInfo",
    "magnification!MagInitialize", "magnification!MagUninitialize", "magnification!MagSetFullscreenColorEffect", // black and white at bedtime; reads no pixels
    "shcore!GetDpiForMonitor",
    "kernel32!OpenProcess", "kernel32!CloseHandle", "kernel32!QueryFullProcessImageNameW", "kernel32!GetApplicationUserModelId",
    "kernel32!GetSystemPowerStatus", "kernel32!GetSystemTimes", "kernel32!GlobalMemoryStatusEx",
    "kernel32!HeapSetInformation", // gives memory that Pier no longer needs back to Windows (App.Tidy); reads nothing
    "d3d11!D3D11CreateDevice", // carries finished pictures of icons to Windows' compositor (Paint.cs, the only file that may use it); it reads nothing from the screen
    "dxgi!CreateDXGIFactory1", // how much memory the graphics card holds for Pier (Card.cs, the only file that may use it). The same library can copy the screen: Pier declares none of those functions
    "dwmapi!DwmGetWindowAttribute", "dwmapi!DwmSetWindowAttribute", "dwmapi!DwmRegisterThumbnail",
    "dwmapi!DwmFlush", "dwmapi!DwmUnregisterThumbnail", "dwmapi!DwmUpdateThumbnailProperties", "dwmapi!DwmQueryThumbnailSourceSize",
    "shlwapi!SHAllocShared", "shlwapi!SHLockShared", "shlwapi!SHUnlockShared", "shlwapi!SHFreeShared", // hands Pier's own request for the room of the bar on to Explorer (Tray.cs): a place on the screen, nothing else
    "shell32!SHAppBarMessage", "shell32!SHCreateItemFromParsingName", "shell32!SHGetPropertyStoreForWindow",
    "shell32!SHQueryRecycleBinW", "shell32!SHEmptyRecycleBinW", "ole32!PropVariantClear",
    "ole32!DoDragDrop", // drags a file or text out of Pier while the user holds the button (Drag.cs); WPF's own way of doing it leaves Pier standing still until a large file is copied
    "shell32!SHAssocEnumHandlers", // which programs Windows recommends for a file type (Offers.cs): tells a writing app from a music player; opens nothing
    // The clipboard history, which the user has to turn on (Clips.cs, the only file that uses these). Reading, and putting an entry back when the
    // user picks it, or the text of a code that the camera mirror read. The ready-made classes of .NET and Windows stay banned, so that nothing else in Pier can touch the clipboard by the way.
    "user32!AddClipboardFormatListener", "user32!RemoveClipboardFormatListener", "user32!GetClipboardSequenceNumber", "user32!GetClipboardOwner",
    "user32!OpenClipboard", "user32!CloseClipboard", "user32!EmptyClipboard", "user32!IsClipboardFormatAvailable", "user32!GetClipboardData",
    "user32!SetClipboardData", "user32!RegisterClipboardFormatW", "shell32!DragQueryFileW",
    "kernel32!GlobalAlloc", "kernel32!GlobalFree", "kernel32!GlobalReAlloc", "kernel32!GlobalLock", "kernel32!GlobalUnlock", "kernel32!GlobalSize",
    "crypt32!CryptProtectData", "crypt32!CryptUnprotectData", "kernel32!LocalFree", // encrypts the history on disk for this Windows user
    "gdi32!GetObjectW", "gdi32!GetDIBits", "gdi32!DeleteObject", "gdi32!CreateCompatibleDC", "gdi32!DeleteDC",
};

if (args.Length != 1) { Console.Error.WriteLine("usage: Pier.PrivacyCheck <assembly>"); return 2; }
using var pe = new PEReader(File.OpenRead(args[0]));
var md = pe.GetMetadataReader();
var problems = new List<string>();
bool In(string ns, string root) => ns == root || ns.StartsWith(root + ".", StringComparison.Ordinal);

foreach (var h in md.TypeReferences)
{
    var t = md.GetTypeReference(h);
    string ns = md.GetString(t.Namespace), full = ns + "." + md.GetString(t.Name);
    if (bannedNamespaces.Any(b => In(ns, b)) && !allowedNamespaces.Any(a => In(ns, a)) && !allowedTypes.Contains(full)) problems.Add("type " + full);
    if (bannedTypes.Contains(full)) problems.Add("type " + full);
}
// WPF fetches a picture itself if its address is one on the web, and the address may come from a file. Pictures are opened as files instead.
foreach (var h in md.MemberReferences) if (md.GetString(md.GetMemberReference(h).Name) is "set_UriSource") problems.Add("picture by address (set_UriSource)");
int imports = 0;
foreach (var h in md.MethodDefinitions)
{
    var imp = md.GetMethodDefinition(h).GetImport();
    if (imp.Module.IsNil) continue;
    imports++;
    string dll = Path.GetFileNameWithoutExtension(md.GetString(md.GetModuleReference(imp.Module).Name));
    string name = dll + "!" + md.GetString(imp.Name);
    if (!allowedImports.Contains(name)) problems.Add("native import " + name);
}
// A hook must be for the mouse (14; 13 would be the keyboard), and only the four modifier keys may be asked for. Both numbers have to stand in the code
// as they are, directly where the function is called, so that nothing else can get there.
foreach (var h in md.MethodDefinitions)
{
    var m = md.GetMethodDefinition(h); if (m.RelativeVirtualAddress == 0) continue; var code = pe.GetMethodBody(m.RelativeVirtualAddress).GetILBytes(); if (code == null) continue;
    foreach (var called in new[] { "SetWindowsHookExW", "GetAsyncKeyState" })
        foreach (var target in md.MethodDefinitions)
        {
            var t = md.GetMethodDefinition(target); if (md.GetString(t.Name) != called) continue; var token = BitConverter.GetBytes(MetadataTokens.GetToken(target));
            foreach (int i in Named(code))
            {
                if (!code.AsSpan(i, 4).SequenceEqual(token)) continue;
                bool fine = code[i - 1] == 0x28 && (called == "SetWindowsHookExW" ? code[0] == 0x1F && code[1] == 14 && code.Length < 40 : i >= 3 && code[i - 3] == 0x1F && code[i - 2] is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C);
                if (!fine) problems.Add($"{called} in {md.GetString(m.Name)}: only for the mouse, and only for Alt, Ctrl, Shift and Win");
            }
        }
}
// Of all that Windows can tell about a file, only the programs that use it may be asked: the number must stand directly before the call.
foreach (var h in md.MethodDefinitions)
{
    var m = md.GetMethodDefinition(h); if (m.RelativeVirtualAddress == 0) continue; var code = pe.GetMethodBody(m.RelativeVirtualAddress).GetILBytes(); if (code == null) continue;
    foreach (var target in md.MethodDefinitions)
    {
        if (md.GetString(md.GetMethodDefinition(target).Name) != "NtQueryInformationFile") continue; var token = BitConverter.GetBytes(MetadataTokens.GetToken(target));
        foreach (int i in Named(code)) if (code.AsSpan(i, 4).SequenceEqual(token) && !(code[i - 1] == 0x28 && i >= 3 && code[i - 3] == 0x1F && code[i - 2] == 47)) problems.Add($"NtQueryInformationFile in {md.GetString(m.Name)}: only which programs use a file");
    }
}
// Objects made by name appear in no type list, so their names are checked here. The only database connection allowed is the one to
// Windows' own search index on this PC ("Search inside files"); any other provider could reach another computer.
const string LocalSearch = "Provider=Search.CollatorDSO;Extended Properties='Application=Windows';";
string[] bannedText = { "XMLHTTP", "WinHttp", "InternetExplorer.", "Msxml2.", "ADODB.Stream", "WScript." };
// No web addresses may be embedded in code (XAML namespace URIs live in resources, not here).
for (var h = MetadataTokens_FirstUserString(); !h.IsNil; h = md.GetNextHandle(h))
{
    string s = md.GetUserString(h);
    if (s.Contains("http://", StringComparison.OrdinalIgnoreCase) || s.Contains("https://", StringComparison.OrdinalIgnoreCase) ||
        s.Contains("ws://", StringComparison.OrdinalIgnoreCase)) problems.Add("web address \"" + s + "\"");
    if (bannedText.Any(b => s.Contains(b, StringComparison.OrdinalIgnoreCase))) problems.Add("object \"" + s + "\"");
    if (s != LocalSearch && (s.Contains("Provider=", StringComparison.OrdinalIgnoreCase) || s.Contains("Data Source", StringComparison.OrdinalIgnoreCase) || s.Contains("OLEDB", StringComparison.OrdinalIgnoreCase))) problems.Add("database connection \"" + s + "\"");
}
// The only library that isn't from Microsoft: ZXing.Net 0.16.11 (Apache 2.0), which reads QR codes and barcodes (Codes.cs). It must be exactly the file that was looked at.
// For another version look at it again first: no network, no native functions, no files of its own; then change the checksum.
const string Decoder = "2D9A1A3276FA21F5E20C0E8AFA4EA33CA18FD6F984BD5B32AD457279E2709D73"; string folder = Path.GetDirectoryName(Path.GetFullPath(args[0]))!; string[] known = { "zxing", "WinRT.Runtime" }, microsoft = { "B77A5C561934E089", "B03F5F7F11D50A3A", "31BF3856AD364E35", "CC7B13FFCD2DDD51", "ADB9793829DDAE60" }; // the keys of .NET and Windows
string zxing = Path.Combine(folder, "zxing.dll"); if (!File.Exists(zxing) || Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(zxing))) != Decoder) problems.Add("zxing.dll: not the version that was checked"); else
{
    using var other = new PEReader(File.OpenRead(zxing)); var om = other.GetMetadataReader(); foreach (var h in om.TypeReferences) { var t = om.GetTypeReference(h); string ns = om.GetString(t.Namespace); if (bannedNamespaces.Any(b => In(ns, b))) problems.Add($"zxing.dll: type {ns}.{om.GetString(t.Name)}"); }
    if (om.MethodDefinitions.Any(h => !om.GetMethodDefinition(h).GetImport().Module.IsNil)) problems.Add("zxing.dll: native import");
}
// The guard (Guard.cs) is a second program, so it is looked at, too: it may wait for Pier and start it again, and nothing else.
string guard = Path.Combine(folder, "Pier.Guard.exe"); string[] guards = { "kernel32!OpenProcess", "kernel32!WaitForMultipleObjects", "kernel32!SetProcessWorkingSetSize", "kernel32!CreateProcessW" }; if (!File.Exists(guard)) problems.Add("Pier.Guard.exe is missing"); else
{
    using var other = new PEReader(File.OpenRead(guard)); var om = other.GetMetadataReader(); foreach (var h in om.AssemblyReferences) if (om.GetString(om.GetAssemblyReference(h).Name) != "mscorlib") problems.Add("Pier.Guard.exe: library " + om.GetString(om.GetAssemblyReference(h).Name)); // the network is in System.dll
    foreach (var h in om.MethodDefinitions) { var imp = om.GetMethodDefinition(h).GetImport(); if (imp.Module.IsNil) continue; string name = om.GetString(om.GetModuleReference(imp.Module).Name) + "!" + om.GetString(imp.Name); if (!guards.Contains(name)) problems.Add("Pier.Guard.exe: native import " + name); }
}
foreach (var r in md.AssemblyReferences) { var a = md.GetAssemblyReference(r); string n = md.GetString(a.Name); if (!known.Contains(n) && !microsoft.Contains(Convert.ToHexString(md.GetBlobBytes(a.PublicKeyOrToken)))) problems.Add("library " + n); }
if (problems.Count > 0)
{
    foreach (var p in problems.Distinct()) Console.Error.WriteLine("PrivacyCheck : error PIER001: not allowed: " + p);
    return 1;
}
Console.WriteLine($"PrivacyCheck: OK ({md.TypeReferences.Count} type references, {imports} native imports checked)");
return 0;

// Where the instructions of a method name something (a function, a type, a field). Looking through the bare bytes finds a function's number by chance in other instructions, too. An instruction that isn't known stops the check.
static IEnumerable<int> Named(byte[] code)
{
    for (int i = 0; i < code.Length;)
    {
        ushort value = code[i++]; if (value == 0xFE) value = (ushort)(0xFE00 | code[i++]); var kind = Ops.All[value].OperandType;
        if (kind is OperandType.InlineMethod or OperandType.InlineTok or OperandType.InlineField or OperandType.InlineType or OperandType.InlineSig) yield return i;
        i += kind switch { OperandType.InlineNone => 0, OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1, OperandType.InlineVar => 2, OperandType.InlineI8 or OperandType.InlineR => 8, OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(code, i), _ => 4 };
    }
}
static UserStringHandle MetadataTokens_FirstUserString() => System.Reflection.Metadata.Ecma335.MetadataTokens.UserStringHandle(1);
static class Ops { public static readonly Dictionary<ushort, OpCode> All = typeof(OpCodes).GetFields().Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => (ushort)o.Value); }
