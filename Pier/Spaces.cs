using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Pier;

/// <summary>
/// The list of workspaces (Windows' virtual desktops) for the top bar. Made only while the bar shows them. Windows keeps the list in the registry, in a place Microsoft
/// doesn't document, and wakes Pier when it changes: nothing is asked at intervals. If the place is gone or looks different, the list is empty and the bar shows nothing.
/// </summary>
internal sealed class Spaces : IDisposable
{
    internal sealed record Space(Guid Id, string Name);
    private const string Root = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops";
    private readonly News.Watch? _list, _session;
    /// <summary>From left to right. The name is empty if the user gave none.</summary>
    public List<Space> All { get; private set; } = new();
    /// <summary>The place of the one in use, or -1.</summary>
    public int At { get; private set; } = -1;
    public event Action? Changed;

    /// <param name="posing">For pictures and measurements: made-up ones, nothing of the user's is read.</param>
    public Spaces(Dispatcher ui, bool posing)
    {
        if (posing) { All = Enumerable.Range(0, 4).Select(_ => new Space(Guid.NewGuid(), "")).ToList(); At = 1; return; }
        _list = new News.Watch(() => Registry.CurrentUser.OpenSubKey(Root), ui, Look); if (Workspace.InSession) _session = new News.Watch(() => Registry.CurrentUser.OpenSubKey(Workspace.Session), ui, Look); Read();
    }
    private void Look() { if (Read()) Changed?.Invoke(); }
    private bool Read()
    {
        var all = new List<Space>(); Guid now = default;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(Root);
            if (k?.GetValue("VirtualDesktopIDs") is byte[] { Length: > 0 } ids && ids.Length % 16 == 0)
                for (int i = 0; i < ids.Length; i += 16) { var id = new Guid(ids.AsSpan(i, 16)); using var one = k.OpenSubKey($@"Desktops\{id:B}"); all.Add(new Space(id, Signals.Plain(one?.GetValue("Name") as string ?? ""))); }
            now = Workspace.Current();
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException) { all.Clear(); }
        int at = all.FindIndex(s => s.Id == now); if (at == At && all.SequenceEqual(All)) return false; All = all; At = at; return true;
    }
    /// <summary>The user clicked one. Windows has no function for going there, so Pier presses the shortcut for it, once for each step.</summary>
    /// <param name="own">The window that was clicked. It takes the keyboard if a program that runs as administrator has it, because Windows lets nobody press keys there.</param>
    public void Go(Guid id, IntPtr own)
    {
        Look(); int to = All.FindIndex(s => s.Id == id); if (_list == null || At < 0 || to < 0 || to == At) return;
        if (!Native.Reachable(Native.GetForegroundWindow())) Native.SetForegroundWindow(own); Native.PressWorkspace(to - At);
    }
    internal string NameOf(int i) => All[i].Name.Length > 0 ? All[i].Name : L.T("Workspace {0}", i + 1);
    public void Dispose() { _list?.Dispose(); _session?.Dispose(); }
}

public sealed partial class TopBarWindow
{
    private const int MostSpaces = 9; private const double Dot = 6, LongDot = 16;
    private readonly StackPanel _spaces = new() { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed }; private readonly List<(Spaces.Space Of, Border Mark)> _marks = new();

    /// <summary>One mark for each workspace, with the one in use filled. With only one there is nothing to show. Of very many, those around the one in use.</summary>
    internal void ShowSpaces()
    {
        if (_app.Spaces is not { } s || s.All.Count < 2 || s.At < 0) { _spaces.Visibility = Visibility.Collapsed; _spaces.Children.Clear(); _marks.Clear(); return; }
        bool numbers = _app.Settings.BarSpaces == "numbers"; int from = Math.Clamp(s.At - MostSpaces / 2, 0, Math.Max(0, s.All.Count - MostSpaces)); var want = s.All.Skip(from).Take(MostSpaces).ToList(); bool anew = !want.SequenceEqual(_marks.Select(m => m.Of)) || numbers && _from != from; _from = from;
        if (anew)
        {
            _spaces.Children.Clear(); _marks.Clear();
            foreach (var one in want)
            {
                var mark = new Border { VerticalAlignment = VerticalAlignment.Center };
                if (numbers) { var t = Ui.Label("", 11.5); t.Text = (from + _marks.Count + 1).ToString(); t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 0, 0, 1); /* on one line with the other texts */ mark.Child = t; mark.MinWidth = 17; mark.Height = 17; mark.CornerRadius = new CornerRadius(4); }
                else { mark.Width = mark.Height = Dot; mark.CornerRadius = new CornerRadius(Dot / 2); mark.Themed(Border.BackgroundProperty, "Text"); }
                var b = Ui.Button(mark, () => _app.Spaces?.Go(one.Id, _hwnd), new Thickness(numbers ? 2 : 4, 2, numbers ? 2 : 4, 2)); _spaces.Children.Add(b); _marks.Add((one, mark));
            }
        }
        bool moves = !anew && _spaces.IsVisible && SystemParameters.ClientAreaAnimation && !Power.Read().Saver;
        for (int i = 0; i < _marks.Count; i++)
        {
            bool on = from + i == s.At; var mark = _marks[i].Mark; mark.Opacity = on ? 1 : numbers ? 0.55 : 0.4; string name = s.NameOf(from + i); var b = (Border)_spaces.Children[i]; b.ToolTip = name; AutomationProperties.SetName(b, on ? L.T("{0}, in use", name) : name);
            if (numbers) { if (on) mark.SetResourceReference(Border.BackgroundProperty, "Hover"); else mark.Background = null; ((TextBlock)mark.Child).FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal; continue; }
            double wide = on ? LongDot : Dot; if (mark.Width == wide) continue; // one grows as the other shrinks, so what stands beside them doesn't move
            double was = mark.Width; mark.Width = wide; if (moves) mark.BeginAnimation(WidthProperty, new DoubleAnimation(was, wide, TimeSpan.FromMilliseconds(170)) { FillBehavior = FillBehavior.Stop }.Paced()); else mark.BeginAnimation(WidthProperty, null);
        }
        _spaces.Visibility = Visibility.Visible;
    }
    private int _from;
}
