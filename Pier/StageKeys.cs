using System;
using System.Collections.Generic;
using System.Linq;

namespace Pier;

/// <summary>
/// Keys for the pictures of Stage Manager: held keys and 1 to 9 bring one to the front, counted from the top. They are ordinary
/// shortcut keys, which Windows reports one by one, so nothing has to watch which keys are held: that is why the numbers are always shown.
/// </summary>
internal static class StageKeys
{
    public static readonly string[] All = { "", "Alt", "Ctrl+Alt", "Ctrl+Shift", "Alt+Shift" };
    private const string Front = "stagekey:", Beside = "stagebeside:";
    private static readonly List<int> _taken = new();
    /// <summary>The numbers whose keys belong to another program, or to one of the user's own shortcuts.</summary>
    public static IReadOnlyList<int> Taken => _taken;

    /// <summary>What to register: an action for each key.</summary>
    public static IEnumerable<(string Action, uint Mods, uint Key)> For(Settings s) => s.Stage ? Chosen(s) : Enumerable.Empty<(string, uint, uint)>();
    /// <summary>The same, also while Stage Manager is off.</summary>
    public static IEnumerable<(string Action, uint Mods, uint Key)> Chosen(Settings s)
    {
        if (s.StageKeys.Length == 0 || !Actions.Parse(s.StageKeys + "+D1", out uint mods, out _)) yield break;
        for (uint i = 1; i <= 9; i++) { yield return (Front + i, mods, 0x30 + i); if (s.StageKeysBeside) yield return (Beside + i, 1 | 2 | 4, 0x30 + i); }
    }
    public static void Clear() => _taken.Clear();
    public static void Failed(string action) { if (action[^1] - '0' is var n && !_taken.Contains(n)) _taken.Add(n); }

    /// <summary>True if this was one of these keys.</summary>
    public static bool Press(App app, string action)
    {
        bool beside = action.StartsWith(Beside, StringComparison.Ordinal); if (!beside && !action.StartsWith(Front, StringComparison.Ordinal)) return false;
        app.StageHere()?.Pick(action[^1] - '1', beside); return true;
    }
}
