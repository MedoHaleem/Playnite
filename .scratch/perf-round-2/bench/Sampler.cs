using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;

// Small sampling profiler: stops the UI thread about once per millisecond and records its stack.
class Sampler
{
    readonly Thread target;
    readonly Dictionary<string, int> inclusive = new Dictionary<string, int>();
    readonly Dictionary<string, int> leaf = new Dictionary<string, int>();
    readonly Dictionary<string, int> paths = new Dictionary<string, int>();
    readonly Dictionary<string, int> leafPaths = new Dictionary<string, int>();
    // First of these on the stack tells what WPF is doing.
    static readonly HashSet<string> Interesting = new HashSet<string>
    {
        "SW.FrameworkElement.FindResourceInternal", "SW.FrameworkElement.FindImplicitStyleResource", "SW.ResourceDictionary.GetValue", "SW.Data.BindingExpression.AttachToContext", "SW.Data.BindingExpression.Activate", "SW.Data.BindingExpressionBase.Attach",
        "SW.FrameworkTemplate.LoadContent", "SW.FrameworkElement.OnAncestorChangedInternal", "SW.StyleHelper.DoTemplateInvalidations", "SW.StyleHelper.DoStyleInvalidations", "SW.UIElement.Arrange", "SW.UIElement.Measure", "SW.Media.MediaContext.Render",
        "SW.UIElement.InvalidateVisual", "SW.FrameworkElement.ChangeLogicalParent", "SW.Media.Visual.FireOnVisualParentChanged", "SW.Controls.ItemContainerGenerator.PrepareItemContainer", "SW.FrameworkElement.RaiseLoadedEvent", "SW.BroadcastEventHelper.BroadcastUnloadedEvent", "SW.BroadcastEventHelper.BroadcastLoadedEvent",
    };
    readonly Dictionary<string, int> work = new Dictionary<string, int>();
    readonly Dictionary<MethodBase, string> names = new Dictionary<MethodBase, string>();
    volatile bool stop; Thread thread; int samples, idle, missed;

    public Sampler(Thread target) { this.target = target; }
    [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    public void Start() { timeBeginPeriod(1); thread = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.Highest }; thread.Start(); }
    public void Stop() { stop = true; thread.Join(); }
    public void Reset() { stop = false; }

    void Loop()
    {
        while (!stop)
        {
            StackTrace trace = null;
            var done = new ManualResetEventSlim(); var ready = new ManualResetEventSlim();
            // Walking the stack can deadlock on a lock that the stopped thread holds, this lets it go after a while.
            var guard = new Thread(() => { ready.Set(); if (!done.Wait(200)) { try { target.Resume(); } catch { } } }) { IsBackground = true, Priority = ThreadPriority.Highest };
            guard.Start(); ready.Wait();
            try { target.Suspend(); trace = new StackTrace(target, false); } catch { missed++; }
            finally { try { target.Resume(); } catch { } done.Set(); }
            guard.Join();
            if (trace != null) Add(trace);
            Thread.Sleep(1);
        }
    }

    string Name(MethodBase m)
    {
        if (!names.TryGetValue(m, out var name))
            names[m] = name = (m.DeclaringType?.FullName ?? "?").Replace("System.Windows.", "SW.") + "." + m.Name;
        return name;
    }

    static void Inc(Dictionary<string, int> map, string key) { map.TryGetValue(key, out var n); map[key] = n + 1; }

    void Add(StackTrace trace)
    {
        var frames = (trace.GetFrames() ?? new StackFrame[0]).Select(a => a.GetMethod()).Where(a => a != null).Select(Name).ToList();
        if (frames.Count == 0) return;
        samples++;
        if (frames[0].Contains("GetMessage") || frames[0].Contains("MsgWait")) { idle++; return; }
        Inc(leaf, frames[0]);
        Inc(leafPaths, string.Join(" < ", frames.Take(7)));
        foreach (var f in frames.Distinct()) Inc(inclusive, f);
        var own = frames.Where(a => a.StartsWith("Playnite.") || a.StartsWith("LiteDB") || a.StartsWith("WpfToolkit") || a.StartsWith("Newtonsoft")).Take(5).ToList();
        var wpf = frames.FirstOrDefault(a => Interesting.Contains(a));
        if (wpf != null) Inc(work, wpf);
        Inc(paths, own.Count == 0 ? "(WPF only) " + frames[Math.Min(3, frames.Count - 1)] : string.Join(" < ", own));
    }

    public void Write(string file)
    {
        var busy = Math.Max(1, samples - idle);
        using (var w = new StreamWriter(file))
        {
            w.WriteLine($"samples {samples}, idle {idle}, busy {busy}, missed {missed}");
            void Section(string title, IEnumerable<KeyValuePair<string, int>> rows)
            {
                w.WriteLine(); w.WriteLine("== " + title);
                foreach (var r in rows) w.WriteLine($"{100.0 * r.Value / busy,6:0.0}% {r.Key}");
            }
            Section("inclusive, own code", inclusive.Where(a => a.Key.StartsWith("Playnite") || a.Key.StartsWith("LiteDB") || a.Key.StartsWith("WpfToolkit")).OrderByDescending(a => a.Value).Take(70));
            Section("inclusive, all", inclusive.OrderByDescending(a => a.Value).Take(110));
            Section("what WPF is doing", work.OrderByDescending(a => a.Value));
            Section("leaf", leaf.OrderByDescending(a => a.Value).Take(45));
            Section("leaf with callers", leafPaths.OrderByDescending(a => a.Value).Take(40));
            Section("nearest own frames", paths.OrderByDescending(a => a.Value).Take(45));
        }
    }
}
