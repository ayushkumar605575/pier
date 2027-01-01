using System;
using System.Diagnostics;
using System.Threading;
using System.Windows.Media.Animation;

namespace Pier;

/// <summary>A value on its way to another as if a damped spring pulled it: it can turn round at any moment and goes a little too far.</summary>
internal struct Spring
{
    public double At, To, V;
    /// <summary>One step. True once it rests. With a quickness of 15.5, a whole movement takes about 0.4 seconds.</summary>
    public bool Step(double dt, double damping, double near, double quick = 15.5)
    {
        for (double left = dt; left > 0; left -= 0.004) { double t = Math.Min(left, 0.004); V += (quick * quick * (To - At) - 2 * damping * quick * V) * t; At += V * t; }
        if (Math.Abs(To - At) > near || Math.Abs(V) > near * 20) return false; Rest(); return true;
    }
    public void Rest() { At = To; V = 0; }
}

/// <summary>
/// How much movement may cost: the one place that every animation asks. "Balanced" is Pier as it was made: all movement, drawn by the processor, at the speed of the screen.
/// "Efficient" keeps short, simple movements at 30 frames a second. "Performance" lets the graphics card draw everything, which takes less processor time for what WPF draws (the dock is drawn by Windows in both, see Paint) and some 25 MB more, up to a limit (Watch).
/// More strips in the minimize animation or more columns in Stage Manager don't belong there: Windows draws each one separately, and the movement gets less smooth.
/// Windows' battery saver goes further than Efficient: then nothing moves at all, and whoever moves something asks Power for that itself.
/// </summary>
internal static class Motion
{
    public const string Efficient = "efficient", Balanced = "balanced", Performance = "performance";
    public static readonly (string Key, string Name)[] Modes = { (Efficient, "Efficient"), (Balanced, "Balanced"), (Performance, "Performance") };
    public static string Now { get; private set; } = Balanced;
    public static bool Simple => Now == Efficient;
    public static bool Fine => Now == Performance;

    /// <summary>Which one counts now, by the settings and the charger. True if that is another one than before.</summary>
    public static bool Look(Settings s)
    {
        var p = Power.Read(); string now = p.Saver ? Efficient : s.ModeBattery.Length > 0 && p.HasBattery && !p.Charging ? s.ModeBattery : s.Mode;
        if (now == Now) return false; Now = now; _most = 0; return true;
    }

    /// <summary>The length of a movement, against the usual one.</summary>
    public static double Length => Simple ? 0.65 : 1;
    /// <summary>The most frames a second for a Pacer, or 0 for as many as the screen shows.</summary>
    public static int Rate(int usual = 0) => Simple ? 30 : Fine ? 0 : usual;
    /// <summary>For the movements that WPF draws by itself.</summary>
    public static T Paced<T>(this T a) where T : System.Windows.Media.Animation.Timeline
    {
        if (Simple) { System.Windows.Media.Animation.Timeline.SetDesiredFrameRate(a, 30); if (a.Duration.HasTimeSpan) a.Duration = a.Duration.TimeSpan * Length; } // otherwise they follow the screen by themselves
        return a;
    }

    // ---- the limit of "Performance" --------------------------------------------------------------------------

    private const double MostCpu = 0.5; private const long MostMemory = 120L << 20; public const long MostCard = 200L << 20; private const int Least = 45;
    private static volatile int _most;
    /// <summary>The limit that a Pacer must keep besides its own: 0 for none.</summary>
    public static int Most => Fine ? _most : 0;

    /// <summary>One for each movement. It looks twice a second at what Pier uses, and only while something moves.</summary>
    public struct Watch
    {
        private long _at; private TimeSpan _used; private int _frames;
        /// <summary>After each frame. Above half a processor core there are fewer frames from then on, but never under 45 a second; when there is room again, more.</summary>
        public void Frame()
        {
            if (!Fine) return; long now = Stopwatch.GetTimestamp(); _frames++; if (_at == 0) { Begin(now); return; }
            double s = (now - _at) / (double)Stopwatch.Frequency; if (s < 0.5) return;
            double use = (Environment.CpuUsage.TotalTime - _used).TotalSeconds / s, rate = _frames / s; int most = _most;
            if (use > MostCpu) _most = Math.Max(Least, (int)(rate * MostCpu / use)); else if (most > 0 && use < MostCpu * 0.7) _most = rate < most * 0.8 || most > 240 ? 0 : (int)(most * 1.25); // slower than allowed: the screen shows no more
            Begin(now);
        }
        private void Begin(long now) { _at = now; _used = Environment.CpuUsage.TotalTime; _frames = 0; }
    }

    /// <summary>More than "Performance" may keep. Only asked when a movement has ended.</summary>
    public static bool Heavy { get { if (!Fine) return false; using var p = Process.GetCurrentProcess(); return p.PrivateMemorySize64 > MostMemory; } }
}
