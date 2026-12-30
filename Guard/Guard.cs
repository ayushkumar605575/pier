// Pier's guard: a tiny second program that sleeps until Pier ends. If Pier ended properly, it does nothing. If Pier was ended by force, it starts "Pier.exe --restore" once, which puts
// the taskbar and the other borrowed Windows settings back, and then ends itself. It reads nothing, writes nothing and has no window. Pier starts it (Settings.Guard, App.Guarding).
// Built with the C# compiler that is part of Windows (C# 5), and for 32 bits, because such a program needs 6 MB instead of the 9 MB of one for 64 bits.
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

[assembly: AssemblyTitle("Pier Guard")]
[assembly: AssemblyProduct("Pier")]

static class Guard
{
    [DllImport("kernel32", ExactSpelling = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32", ExactSpelling = true)] static extern uint WaitForMultipleObjects(uint count, IntPtr[] handles, bool all, uint ms);
    [DllImport("kernel32", ExactSpelling = true)] static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr least, IntPtr most);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Start { public int Size; public IntPtr A; public IntPtr Desktop; public IntPtr Title; public int X, Y, W, H, Cx, Cy, Fill, Flags; public short Show, B; public IntPtr C, In, Out, Err; }
    [StructLayout(LayoutKind.Sequential)] struct Made { public IntPtr Process, Thread; public int Pid, Tid; }
    [DllImport("kernel32", ExactSpelling = true, CharSet = CharSet.Unicode)] static extern bool CreateProcessW(string app, System.Text.StringBuilder line, IntPtr a, IntPtr b, bool inherit, uint flags, IntPtr env, string dir, ref Start start, out Made made);

    /// <summary>PID FOLDER: starts itself once more and ends, so that it doesn't count as a child of Pier: whoever ends Pier "with everything it started" would end it too. wait PID FOLDER: the real work.</summary>
    static int Main(string[] args)
    {
        string own = Assembly.GetExecutingAssembly().Location, dir = Path.GetDirectoryName(own); bool wait = args.Length == 3 && args[0] == "wait"; int pid;
        if (!wait && args.Length != 2 || !int.TryParse(args[args.Length - 2], out pid)) return 1; string data = args[args.Length - 1]; if (data.IndexOf('"') >= 0) return 1;
        if (!wait) return Run(own, "wait " + pid + " \"" + data + "\"", dir) ? 0 : 1;
        IntPtr pier = OpenProcess(0x100000, false, pid); EventWaitHandle done; bool ended = pier == IntPtr.Zero;
        try { done = EventWaitHandle.OpenExisting("Local\\Pier.Guard." + pid); } catch (Exception) { done = null; }
        if (!ended && done == null) return 0; // it has just closed properly
        if (!ended) { SetProcessWorkingSetSize(new IntPtr(-1), new IntPtr(-1), new IntPtr(-1)); if (WaitForMultipleObjects(2, new[] { done.SafeWaitHandle.DangerousGetHandle(), pier }, false, 0xFFFFFFFF) == 0) return 0; } // Pier says so when it has put everything back itself, or doesn't want a guard any more
        return Run(Path.Combine(dir, "Pier.exe"), "--restore --guarded --data \"" + data + "\"", dir) ? 0 : 1;
    }
    static bool Run(string exe, string args, string dir)
    {
        var s = new Start(); s.Size = Marshal.SizeOf(typeof(Start)); Made m; return CreateProcessW(exe, new System.Text.StringBuilder("\"" + exe + "\" " + args), IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, dir, ref s, out m);
    }
}
