using Newtonsoft.Json.Linq;
using Playnite;
using Playnite.Common;
using Playnite.Controllers;
using Playnite.Database;
using Playnite.DesktopApp;
using Playnite.Plugins;
using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Drawing.Imaging;
using System.Windows.Threading;

// PlayniteBench.exe run  <data|more|start|app> <workDir> <outFile> [profile=<op>] [only=<part>] [pictures]   starts itself on a hidden desktop and waits
// PlayniteBench.exe data|more|start|app                                     does the measuring
// Parts of the app script: scroll, select, filter, group, update, search, menu, panels, switch. More: import, log, settings (MoreBench.cs).
// workDir contains "library" (a COPY of a library), "userdata", "config.template.json" and optionally "addons" (<add-on>/Localization).
static class Program
{
    struct Result { public string Name; public double Ms, Mb; public int Gc2; }
    static readonly List<Result> results = new List<Result>();
    public static string ProfileOp, OutFile, Only;
    // Pictures of the window as a proof that it still looks the same. Not taken in runs that are about time.
    public static bool Pictures;
    static Sampler sampler;

    [STAThread]
    static int Main(string[] args)
    {
        if (args[0] == "run")
            return HiddenDesktop.Run(Assembly.GetExecutingAssembly().Location, string.Join(" ", args.Skip(1).Select(a => $"\"{a}\"")), 75000);

        OutFile = args[2];
        ProfileOp = args.FirstOrDefault(a => a.StartsWith("profile="))?.Substring(8);
        Pictures = args.Contains("pictures");
        File.Delete(OutFile + ".error.txt");
        Only = args.FirstOrDefault(a => a.StartsWith("only="))?.Substring(5);
        AppDomain.CurrentDomain.UnhandledException += (s, e) => { File.WriteAllText(OutFile + ".error.txt", e.ExceptionObject.ToString()); Process.GetCurrentProcess().Kill(); };
        AppDomain.MonitoringIsEnabled = true;
        try
        {
            var userData = Path.Combine(args[1], "userdata");
            PlaynitePaths.UpdateUserDataDir(userData);
            // Every run starts with the same settings and without "closed unexpectedly" question from the previous one.
            File.Delete(PlaynitePaths.SafeStartupFlagFile);
            File.Copy(Path.Combine(args[1], "config.template.json"), Path.Combine(userData, "config.json"), true);
            // The same thing that Playnite does, startup depends on it a lot.
            // Methods are matched by build, so every build needs its own profile. The first run after build is therefore always slower.
            var profiles = Path.Combine(PlaynitePaths.ProgramPath, "JITProfiles.bench");
            FileSystem.CreateDirectory(profiles);
            System.Runtime.ProfileOptimization.SetProfileRoot(profiles);
            System.Runtime.ProfileOptimization.StartProfile(args[0] == "data" || args[0] == "more" ? "data" : "desktop");
            if (args[0] == "resources") { ResourceCheck.Run(OutFile, args[3], args[4], args.Contains("index")); return 0; }
            if (args[0] == "data" || args[0] == "more") DataBench.Run(Path.Combine(args[1], "library"), args[0] == "more");
            else AppBench.Run(Path.Combine(args[1], "library"), args[0] == "start");
            Save();
            return 0;
        }
        catch (Exception e) { Save(); File.WriteAllText(OutFile + ".error.txt", e.ToString()); return 1; }
    }

    public static void Save() => File.WriteAllLines(OutFile, results.Select(a => FormattableString.Invariant($"{a.Name}\t{a.Ms:0.000}\t{a.Mb:0.000}\t{a.Gc2}")));

    public static void Pump(DispatcherPriority priority = DispatcherPriority.ContextIdle) =>
        Dispatcher.CurrentDispatcher.Invoke(() => { }, priority);

    public static void Record(string name, double ms, double mb = 0, int gc2 = 0) => results.Add(new Result { Name = name, Ms = ms, Mb = mb, Gc2 = gc2 });

    // Time from starting the action until UI thread has nothing left to do.
    public static void Measure(string name, Action action, bool pump = true)
    {
        var profile = ProfileOp != null && name.StartsWith(ProfileOp);
        if (profile) { sampler = sampler ?? new Sampler(Thread.CurrentThread); }
        var gc = GC.CollectionCount(2); var mem = AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize;
        if (profile) StartSampling();
        var sw = Stopwatch.StartNew();
        action();
        // Everything visible is on the screen after this. Work with lower priority (tiles outside of the screen) follows.
        if (pump) Pump(DispatcherPriority.Loaded);
        var visible = sw.Elapsed.TotalMilliseconds;
        if (pump) Pump();
        sw.Stop();
        if (profile) StopSampling();
        if (pump) Record("visible:" + name, visible);
        Record(name, sw.Elapsed.TotalMilliseconds, (AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize - mem) / 1048576.0, GC.CollectionCount(2) - gc);
    }

    static bool sampling;
    public static void StartSampling() { sampler = sampler ?? new Sampler(Thread.CurrentThread); if (!sampling) { sampling = true; sampler.Start(); } }
    // One sampler collects all repeats of an operation.
    public static void StopSampling() { sampling = false; sampler.Stop(); sampler.Reset(); sampler.Write(OutFile + ".profile.txt"); }
}

static class DataBench
{
    static PlayniteSettings NewSettings(GroupableField group, SortOrder sort = SortOrder.Name)
    {
        var s = new PlayniteSettings { FuzzyMatchingInNameFilter = true };
        s.ViewSettings.GroupingOrder = group; s.ViewSettings.SortingOrder = sort;
        return s;
    }

    static void SetGameDatabase(GameDatabase db)
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        typeof(Game).GetProperty("DatabaseReference", flags)?.SetValue(null, db);
        typeof(Game).GetField("DatabaseReference", flags)?.SetValue(null, db);
    }

    static GameDatabase Open(string path)
    {
        var db = new GameDatabase(path);
        SetGameDatabase(db);
        db.OpenDatabase();
        return db;
    }

    public static void Run(string library, bool more)
    {
        typeof(Playnite.SDK.Data.Serialization).GetMethod("Init", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public).Invoke(null, new object[] { new DataSerializer() });
        if (more)
        {
            PlayniteSettings.ConfigureLogger();
            var opened = Open(library);
            MoreBench.Data(opened, NewSettings(GroupableField.None)); opened.Dispose();
            return;
        }

        for (int i = 0; i < 4; i++)
        {
            GameDatabase temp = null;
            Program.Measure("db.open", () => temp = Open(library), false);
            temp.Dispose();
        }

        var db = Open(library);
        Program.Record("info.games", db.Games.Count);
        var ext = new ExtensionFactory(db, new GameControllerFactory(db), null);
        var games = db.Games.OrderBy(a => a.Id).ToList();

        for (int i = 0; i < 5; i++)
        {
            foreach (var g in new[] { GroupableField.None, GroupableField.ReleaseYear, GroupableField.Genre, GroupableField.Tag })
            {
                DesktopCollectionView v = null;
                Program.Measure("view.create." + g, () => v = new DesktopCollectionView(db, NewSettings(g), ext), false);
                v.Dispose();
            }
        }

        var settings = NewSettings(GroupableField.ReleaseYear);
        var view = new DesktopCollectionView(db, settings, ext);
        for (int i = 0; i < 5; i++)
        {
            foreach (var g in new[] { GroupableField.Genre, GroupableField.ReleaseYear })
                Program.Measure("view.group." + g, () => settings.ViewSettings.GroupingOrder = g, false);
            foreach (var s in new[] { SortOrder.Playtime, SortOrder.LastActivity, SortOrder.Genres, SortOrder.Name })
                Program.Measure("view.sort." + s, () => settings.ViewSettings.SortingOrder = s, false);
            foreach (var text in new[] { "a", "as", "ass", "assa", "assassin", "" })
                Program.Measure("filter.name." + (text == "" ? "(clear)" : text), () => settings.FilterSettings.Name = text, false);
            Program.Measure("filter.installed.on", () => settings.FilterSettings.IsInstalled = true, false);
            Program.Measure("filter.installed.off", () => settings.FilterSettings.IsInstalled = false, false);
            var genre = db.Genres.First().Id;
            Program.Measure("filter.genre.on", () => settings.FilterSettings.Genre = new Playnite.IdItemFilterItemProperties(genre), false);
            Program.Measure("filter.genre.off", () => settings.FilterSettings.Genre = null, false);
        }

        // Changing something that isn't visible in the view, like the time a game was modified.
        for (int i = 0; i < 20; i++)
        {
            var g = games[i * 37 % games.Count]; g.Notes = "bench " + i;
            Program.Measure("update.one", () => db.Games.Update(g), false);
        }

        for (int i = 0; i < 3; i++)
        {
            var some = games.Skip(i * 200).Take(200).ToList();
            foreach (var g in some) g.Version = "bench " + i;
            Program.Measure("update.200.oneByOne", () => { foreach (var g in some) db.Games.Update(g); }, false);
            foreach (var g in some) g.Version = "bench b" + i;
            Program.Measure("update.200.buffered", () => { using (db.BufferedUpdate()) foreach (var g in some) db.Games.Update(g); }, false);
            foreach (var g in some) g.ReleaseDate = new ReleaseDate(1990 + i);
            Program.Measure("update.200.changesGroup", () => { using (db.BufferedUpdate()) foreach (var g in some) db.Games.Update(g); }, false);
        }

        for (int i = 0; i < 5; i++)
        {
            DatabaseFilter f = null; DatabaseExplorer e = null;
            Program.Measure("filterPanel.data", () => f = new DatabaseFilter(db, ext, settings, settings.FilterSettings), false);
            Program.Measure("explorer.data", () => e = new DatabaseExplorer(db, ext, settings, null), false);
        }

        // Covers the way the grid loads them: from disk, scaled down to the item size, without the cache.
        var props = new BitmapLoadProperties(197, 0, new DpiScale(1, 1), ImageLoadScaling.BitmapDotNet);
        var covers = games.Where(a => !a.CoverImage.IsNullOrEmpty()).Take(300).Select(a => db.GetFullFilePath(a.CoverImage)).Where(File.Exists).ToList();
        foreach (var c in covers) File.ReadAllBytes(c); // Disk cache, this is not a disk benchmark.
        for (int i = 0; i < 3; i++)
            Program.Measure("covers.decode.300", () => { foreach (var c in covers) BitmapExtensions.BitmapFromFile(c, props); }, false);

        view.Dispose(); db.Dispose();
    }
}

class BenchApplication : DesktopApplication
{
    readonly string library;
    public BenchApplication(string library) : base(() => new App(), null, new CmdLineOptions { SkipLibUpdate = true, HideSplashScreen = true, MasterInstance = true }) { this.library = library; }

    // Same as DesktopApplication.Startup without the parts that touch the system: registry, web browser, tray icon, updates.
    public override bool Startup()
    {
        AppBench.Mark("startup.2.appCreated");
        InstantiateApp();
        Database.SetDatabasePath(library);
        // Translations of installed add-ons are a part of what every resource lookup has to go through. Their code is not loaded.
        var addons = Path.Combine(Path.GetDirectoryName(library), "addons");
        if (Directory.Exists(addons)) foreach (var dir in Directory.GetDirectories(addons)) Playnite.Localization.LoadAddonLocalization(dir);
        AppBench.Mark("startup.3.modelsCreated");
        typeof(DesktopApplication).GetMethod("OpenMainViewAsync", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(this, new object[] { false });
        AppBench.Mark("startup.4.libraryOpened");
        if (Program.ProfileOp == "uiReady") Program.StartSampling();
        CurrentNative.Dispatcher.BeginInvoke(new Action(() =>
        {
            AppBench.Mark("startup.5.uiReady");
            if (Program.ProfileOp == "startup" || Program.ProfileOp == "uiReady") Program.StopSampling();
            try { if (!AppBench.StartupOnly) AppBench.Script(this); }
            catch (Exception e) { File.WriteAllText(Program.OutFile + ".error.txt", e.ToString()); }
            Program.Save();
            // Saves the profile, older builds do that only when they are closed normally.
            if (AppBench.StartupOnly) System.Runtime.ProfileOptimization.StartProfile(null);
            Database.Dispose();
            Process.GetCurrentProcess().Kill();
        }), DispatcherPriority.ContextIdle);
        return true;
    }
}

static class AppBench
{
    public static bool StartupOnly;
    static double last;
    public static void Mark(string name)
    {
        var now = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
        Program.Record(name, now - last); last = now;
        if (name.StartsWith("startup.5")) Program.Record("startup.total", now);
    }

    // Application resources are normally looked up in the exe, which is this benchmark here.
    public static void SetResourceAssembly(Assembly assembly)
    {
        typeof(Application).GetField("_resourceAssembly", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, assembly);
        typeof(System.Windows.Navigation.BaseUriHelper).GetProperty("ResourceAssembly", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, assembly);
    }

    public static void Run(string library, bool startupOnly)
    {
        StartupOnly = startupOnly;
        SetResourceAssembly(typeof(App).Assembly);
        PlayniteSettings.ConfigureLogger();
        Mark("startup.1.process");
        if (Program.ProfileOp == "startup") Program.StartSampling();
        new BenchApplication(library).Run();
    }

    static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var c in Find<T>(child)) yield return c;
        }
    }

    // Lets image loading, animations and timers finish so that they don't end up in the next measurement.
    static void Settle(int ms = 350)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(ms), DispatcherPriority.ContextIdle, (s, e) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame); timer.Stop();
    }

    // Proof that the window still looks the same: number of elements, tiles and a picture of the whole window.
    static void Snapshot(Window window, string name)
    {
        Program.Record($"info.{name}.elements", Find<FrameworkElement>(window).Count());
        Program.Record($"info.{name}.tiles", Find<Playnite.DesktopApp.Controls.GameListItem>(window).Count());
        var list = Find<ListBox>(window).Where(a => a.IsVisible && a.Items.Count > 10).OrderByDescending(a => a.ActualHeight * a.ActualWidth).First();
        var bottoms = Find<Playnite.DesktopApp.Controls.GameListItem>(list).Where(a => a.IsVisible).Select(a => a.TransformToAncestor(list).Transform(new Point(0, a.ActualHeight)).Y / list.ActualHeight).ToList();
        Program.Record($"info.{name}.tilesOnScreen", bottoms.Count(a => a > 0 && a < 1.15));
        Program.Record($"info.{name}.tilesBelow", bottoms.Count(a => a >= 1.15));
        Program.Record($"info.{name}.tilesHiddenAbove", bottoms.Count(a => a <= 0));
        Program.Record($"info.{name}.builtPages", bottoms.Max());
        if (!Program.Pictures) return;
        var content = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var bmp = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(content);
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp));
        using (var f = File.Create(Program.OutFile + "." + name + ".png")) png.Save(f);
    }

    public static void Script(BenchApplication app)
    {
        var model = app.MainModel; var settings = app.AppSettings; var view = settings.ViewSettings; var window = model.Window.Window;
        Program.Record("info.dictionaries", Application.Current.Resources.MergedDictionaries.Count);
        Program.Record("info.window", window.ActualWidth * 10000 + window.ActualHeight);
        Program.Record("info.entries", model.GamesView.CollectionView.Count);
        Program.Record("info.renderTier", RenderCapability.Tier >> 16);
        Settle(1500);
        Snapshot(window, "start");

        List<GamesCollectionViewEntry> Entries() => model.GamesView.CollectionView.Cast<GamesCollectionViewEntry>().ToList();
        ListBox GameList() => Find<ListBox>(window).Where(a => a.IsVisible && a.Items.Count > 100).OrderByDescending(a => a.ActualHeight * a.ActualWidth).First();

        void Scroll(string name, int count, double pages)
        {
            var viewer = Find<ScrollViewer>(GameList()).First();
            if (viewer.VerticalOffset != 0) { viewer.ScrollToVerticalOffset(0); Settle(); }
            for (int i = 0; i < count; i++)
            {
                var offset = viewer.VerticalOffset + viewer.ViewportHeight * pages;
                Program.Measure(name, () => viewer.ScrollToVerticalOffset(offset));
                if (pages >= 1) Settle(60);
            }
        }

        bool Part(string name) => Program.Only == null || Program.Only.Split(',').Contains(name);
        if (Part("scroll"))
        {
            Scroll("grid.scroll.page", 25, 1);
            Scroll("grid.scroll.step", 60, 0.12);
        }

        var list = Entries();
        for (int i = 0; i < 12 && Part("select"); i++)
        {
            var entry = list[i * 3];
            Program.Measure("grid.select", () => model.SelectedGames = new List<GamesCollectionViewEntry> { entry }); Settle(80);
        }

        for (int i = 0; i < 4; i++)
        {
            foreach (var text in new[] { "a", "ass", "assassin", "" })
            {
                if (!Part("filter")) break;
                Program.Measure("grid.filter." + (text == "" ? "(clear)" : text), () => settings.FilterSettings.Name = text); Settle(80);
                if (i == 3 && text == "a") { Settle(1000); Snapshot(window, "filter"); }
            }

            if (!Part("group")) continue;
            Program.Measure("grid.group.Genre", () => view.GroupingOrder = GroupableField.Genre); Settle(150);
            if (i == 3) { Settle(1000); Snapshot(window, "genre"); }
            Program.Measure("grid.group.ReleaseYear", () => view.GroupingOrder = GroupableField.ReleaseYear); Settle(150);
            Program.Measure("grid.sort.Playtime", () => view.SortingOrder = SortOrder.Playtime); Settle(150);
            if (i == 3) { Settle(1000); Snapshot(window, "playtime"); }
            if (i == 2) Scroll("grid.scroll.afterSort", 6, 1);
            if (i == 3)
            {
                var viewer = Find<ScrollViewer>(GameList()).First();
                viewer.ScrollToVerticalOffset(viewer.ExtentHeight / 2); Settle(1000);
                Program.Record("info.middle.offsetBefore", viewer.VerticalOffset);
                Program.Measure("grid.refresh.middle", () => model.GamesView.CollectionView.Refresh()); Settle(1000);
                Program.Record("info.middle.offsetAfter", viewer.VerticalOffset);
                Snapshot(window, "middle");
                viewer.ScrollToVerticalOffset(0); Settle();
            }
            Program.Measure("grid.sort.Name", () => view.SortingOrder = SortOrder.Name); Settle(150);
        }

        var games = app.Database.Games.OrderBy(a => a.Id).ToList();
        for (int i = 0; i < 15 && Part("update"); i++)
        {
            var g = games[i * 37 % games.Count]; g.Notes = "bench " + i;
            Program.Measure("grid.update.one", () => app.Database.Games.Update(g)); Settle(30);
        }

        for (int i = 0; i < 2 && Part("update"); i++)
        {
            var some = games.Skip(i * 200).Take(200).ToList();
            foreach (var g in some) g.Version = "bench " + i;
            Program.Measure("grid.update.200", () => { using (app.Database.BufferedUpdate()) foreach (var g in some) app.Database.Games.Update(g); }); Settle(150);
        }

        if (Part("search")) MoreBench.Search(app);
        if (Part("menu")) MoreBench.Menu(app, window, Entries(), Settle);

        for (int i = 0; i < 3 && Part("panels"); i++)
        {
            Program.Measure("panel.filter.open", () => settings.FilterPanelVisible = true); Settle(200);
            Program.Measure("panel.filter.close", () => settings.FilterPanelVisible = false); Settle(100);
            Program.Measure("panel.explorer.open", () => settings.ExplorerPanelVisible = true); Settle(200);
            Program.Measure("panel.explorer.close", () => settings.ExplorerPanelVisible = false); Settle(100);
        }

        for (int i = 0; i < 3 && Part("switch"); i++)
        {
            Program.Measure("switch.Details", () => view.GamesViewType = DesktopView.Details); Settle();
            if (i == 0)
            {
                MoreBench.Browse(app, Entries(), Settle);
                Scroll("details.scroll.page", 20, 1);
                list = Entries();
                for (int n = 0; n < 15; n++)
                {
                    var entry = list[n * 5];
                    Program.Measure("details.select", () => model.SelectedGames = new List<GamesCollectionViewEntry> { entry }); Settle(250);
                }
            }

            Program.Measure("switch.List", () => view.GamesViewType = DesktopView.List); Settle();
            if (i == 0) Scroll("list.scroll.page", 20, 1);
            Program.Measure("switch.Grid", () => view.GamesViewType = DesktopView.Grid); Settle();
        }
    }
}
