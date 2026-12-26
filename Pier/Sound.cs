using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Pier;

/// <summary>
/// How loud the low to the high notes are that this PC plays just now, for the little bars beside a song. Windows hands over the mix that goes to the speakers, never a microphone; four numbers are made
/// of it, and the sound itself is gone after a few milliseconds. It exists only while the bars can be seen moving, and Windows wakes it only when there is sound.
/// </summary>
internal sealed class Sound : IDisposable
{
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumerator { void A(); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice? device); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice { [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object? o); }
    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IClient
    {
        [PreserveSig] int Initialize(int mode, uint flags, long buffer, long period, [MarshalAs(UnmanagedType.LPArray)] byte[] format /* otherwise .NET hands over a SAFEARRAY, and Windows reads past its end */, IntPtr session); void B(); void C(); void D(); void E(); void F(); void G();
        [PreserveSig] int Start(); [PreserveSig] int Stop(); [PreserveSig] int Reset(); [PreserveSig] int SetEventHandle(IntPtr h); [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? o);
    }
    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICapture { [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, IntPtr position, IntPtr time); [PreserveSig] int ReleaseBuffer(uint frames); [PreserveSig] int GetNextPacketSize(out uint frames); }

    private const int Rate = 16000; private readonly ManualResetEvent _stop = new(false); private readonly Action<double[]> _heard; private readonly int _block; private int _waiting;
    /// <param name="heard">Called on a thread of its own with four numbers from 0 to 1. The next ones come only after Next was called.</param>
    public Sound(Action<double[]> heard, int perSecond)
    {
        _heard = heard; _block = Rate / perSecond; new Thread(() => { try { Listen(); } catch (Exception e) when (e is COMException or InvalidCastException or ObjectDisposedException) { } finally { _stop.Dispose(); } }) { IsBackground = true, Name = "Pier bars" }.Start();
    }
    public void Next() => Volatile.Write(ref _waiting, 0);

    private void Listen()
    {
        var list = (IEnumerator)new Audio.Enumerator(); /* shared with Audio, so never released here */ object? client = null, capture = null; using var ready = new AutoResetEvent(false);
        try
        {
            var id = typeof(IClient).GUID; if (list.GetDefaultAudioEndpoint(0 /* speakers, not a microphone */, 1, out var device) != 0 || device == null || device.Activate(ref id, 23, IntPtr.Zero, out client) != 0 || client is not IClient c) return;
            var f = new byte[18]; BitConverter.TryWriteBytes(f.AsSpan(0), (short)1); BitConverter.TryWriteBytes(f.AsSpan(2), (short)1); BitConverter.TryWriteBytes(f.AsSpan(4), Rate); BitConverter.TryWriteBytes(f.AsSpan(8), Rate * 2); BitConverter.TryWriteBytes(f.AsSpan(12), (short)2); BitConverter.TryWriteBytes(f.AsSpan(14), (short)16); // Windows makes one quiet channel of whatever is played
            if (c.Initialize(0, 0x88060000 /* what is played, by event, converted */, 2_000_000, 0, f, IntPtr.Zero) != 0 || c.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle()) != 0) return;
            id = typeof(ICapture).GUID; if (c.GetService(ref id, out capture) != 0 || capture is not ICapture from || c.Start() != 0) return;
            var bands = new Bands(); var part = new short[Rate / 10]; int many = 0; var wait = new WaitHandle[] { _stop, ready };
            while (WaitHandle.WaitAny(wait) == 1)
            {
                while (true)
                {
                    int hr = from.GetNextPacketSize(out uint n); if (hr < 0) return; /* the speakers are gone; whoever made this makes a new one for the others */ if (n == 0) break;
                    if (from.GetBuffer(out var data, out n, out uint flags, IntPtr.Zero, IntPtr.Zero) != 0) break;
                    for (uint done = 0; done < n;) { int take = (int)Math.Min(n - done, part.Length); if ((flags & 2) != 0) Array.Clear(part, 0, take); else Marshal.Copy(data + (nint)done * 2, part, 0, take); bands.Add(part.AsSpan(0, take)); done += (uint)take; }
                    many += (int)n; from.ReleaseBuffer(n);
                }
                if (many < _block) continue; many = 0; var now = bands.Take(); if (Interlocked.Exchange(ref _waiting, 1) == 0) _heard(now);
            }
            c.Stop();
        }
        finally { if (capture != null) Marshal.ReleaseComObject(capture); if (client != null) Marshal.ReleaseComObject(client); }
    }
    public void Dispose() { try { _stop.Set(); } catch (ObjectDisposedException) { } }

    /// <summary>The arithmetic, without Windows: four bands, each compared with its own loudest moment of late, so that the bars move the same way whether the music is loud or soft.</summary>
    internal sealed class Bands
    {
        private static readonly double[] Cut = { 1 - Math.Exp(-2 * Math.PI * 180 / Rate), 1 - Math.Exp(-2 * Math.PI * 700 / Rate), 1 - Math.Exp(-2 * Math.PI * 2500 / Rate) };
        private double _a, _b, _c; private readonly double[] _sum = new double[4], _top = { 0.004, 0.004, 0.004, 0.004 }, _now = new double[4]; private int _n;
        public void Add(ReadOnlySpan<short> s)
        {
            foreach (short v in s) { double x = v / 32768.0; _a += Cut[0] * (x - _a); _b += Cut[1] * (x - _b); _c += Cut[2] * (x - _c); double p = _b - _a, q = _c - _b, r = x - _c; _sum[0] += _a * _a; _sum[1] += p * p; _sum[2] += q * q; _sum[3] += r * r; }
            _n += s.Length;
        }
        public double[] Take()
        {
            var all = new double[4]; double least = Math.Max(0.004, 0.12 * Math.Max(Math.Max(_top[0], _top[1]), Math.Max(_top[2], _top[3]))); /* what spills over from a loud band isn't music */ for (int i = 0; i < 4; i++) { double v = _n == 0 ? 0 : Math.Sqrt(_sum[i] / _n); _top[i] = Math.Max(least, Math.Max(v, _top[i] * 0.992)); double to = Math.Pow(Math.Min(1, v / _top[i]), 1.3); _now[i] = to > _now[i] ? _now[i] + (to - _now[i]) * 0.7 : _now[i] + (to - _now[i]) * 0.35; _sum[i] = 0; all[i] = _now[i]; }
            _n = 0; return all;
        }
    }
}
