using Playnite;
using Playnite.Common;
using Playnite.Database;
using Playnite.DesktopApp.Controls;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using Playnite.ViewModels;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

// Things that the first two rounds didn't measure: library import, logging, settings, search, game menu and going through games quickly.
static class MoreBench
{
    class BenchLibrary : LibraryPlugin
    {
        readonly Guid id; public List<GameMetadata> Result;
        public BenchLibrary(Guid id) : base(null) { this.id = id; Properties = new LibraryPluginProperties(); }
        public override Guid Id => id;
        public override string Name => "Bench";
        public override IEnumerable<GameMetadata> GetGames(LibraryGetGamesArgs args) => Result;
    }

    static GameMetadata Known(Game g) => new GameMetadata { GameId = g.GameId, Name = g.Name, IsInstalled = g.IsInstalled, InstallDirectory = g.InstallDirectory, Source = new MetadataNameProperty("Bench") };

    // Runs without a window, after opening the library.
    public static void Data(GameDatabase db, PlayniteSettings settings)
    {
        // Every library update asks for all games again, nearly always nothing is new.
        var biggest = db.Games.Where(a => a.PluginId != Guid.Empty).GroupBy(a => a.PluginId).OrderByDescending(a => a.Count()).First();
        var library = new BenchLibrary(biggest.Key) { Result = biggest.Select(Known).ToList() };
        Program.Record("info.import.games", library.Result.Count);
        for (int i = 0; i < 4; i++)
            Program.Measure("import.nothingNew", () => db.ImportGames(library, CancellationToken.None, PlaytimeImportMode.Always), false);

        for (int i = 0; i < 3; i++)
        {
            var added = new BenchLibrary(Guid.NewGuid())
            {
                Result = Enumerable.Range(0, 200).Select(n => new GameMetadata
                {
                    GameId = "bench" + n, Name = "Bench game " + n, Source = new MetadataNameProperty("Bench"),
                    Genres = new HashSet<MetadataProperty> { new MetadataNameProperty("Action"), new MetadataNameProperty("Bench genre " + n % 7) },
                    Tags = new HashSet<MetadataProperty> { new MetadataNameProperty("Bench tag " + n % 50), new MetadataNameProperty("Bench tag " + n % 11) }
                }).ToList()
            };
            List<Game> games = null;
            Program.Measure("import.200new", () => games = db.ImportGames(added, CancellationToken.None, PlaytimeImportMode.Always), false);
            Program.Measure("remove.200", () => db.Games.Remove(games), false);
        }

        var logger = Playnite.SDK.LogManager.GetLogger();
        for (int i = 0; i < 5; i++)
            Program.Measure("log.200lines", () => { for (int n = 0; n < 200; n++) logger.Debug("Benchmark line with a usual length for a log message " + n); }, false);

        var clone = db.Games.OrderBy(a => a.Id).Take(500).ToList();
        for (int i = 0; i < 5; i++)
            Program.Measure("games.clone.500", () => { foreach (var g in clone) g.GetClone(); }, false);
        for (int i = 0; i < 5; i++)
            Program.Measure("settings.save", () => settings.SaveSettings(), false);
    }

    // Runs in the application with the window open.
    public static void Search(BenchApplication app)
    {
        var context = new DefaultSearchContext(app.MainModel, new List<SearchSupport>(), true);
        var filter = new GameSearchFilterSettings { Hidden = true, Uninstalled = true };
        foreach (var warm in new[] { true, false })
            for (int i = 0; i < (warm ? 1 : 6); i++)
                foreach (var text in new[] { "a", "wit", "assassin", "the legend of zelda", "qzxv" })
                {
                    int found = 0;
                    var args = new GetSearchResultsArgs();
                    typeof(GetSearchResultsArgs).GetProperty("SearchTerm").SetValue(args, text);
                    typeof(GetSearchResultsArgs).GetProperty("GameFilterSettings").SetValue(args, filter);
                    if (warm) found = context.GetSearchResults(args).Count();
                    else Program.Measure("search." + text.Replace(' ', '_'), () => found = context.GetSearchResults(args).Count(), false);
                    if (warm) Program.Record("info.search." + text.Replace(' ', '_'), found);
                }
    }

    public static void Menu(BenchApplication app, Window window, List<GamesCollectionViewEntry> entries, Action<int> settle)
    {
        // On the hidden desktop each popup of any WPF app, even an empty one, waits up to 175 ms for the render thread
        // in the first 10 seconds after the start. That has nothing to do with Playnite.
        var start = System.Diagnostics.Process.GetCurrentProcess().StartTime;
        while ((DateTime.Now - start).TotalSeconds < 13) settle(200);
        for (int i = 0; i < 12; i++)
        {
            var menu = new GameMenu(app.MainModel) { DataContext = entries[i * 7], ShowStartSection = true, PlacementTarget = window };
            Program.Measure("menu.game.open", () => menu.IsOpen = true); settle(120);
            if (i == 0) Program.Record("info.menu.items", menu.Items.Count);
            Program.Measure("menu.game.close", () => menu.IsOpen = false); settle(60);
        }
    }

    // Holding the down arrow: the next game is selected before the previous one had time to finish.
    public static void Browse(BenchApplication app, List<GamesCollectionViewEntry> entries, Action<int> settle)
    {
        for (int run = 0; run < 3; run++)
        {
            for (int i = 0; i < 40; i++)
            {
                var entry = entries[(300 + run * 120 + i * 2) % entries.Count];
                Program.Measure("browse.next", () => app.MainModel.SelectedGames = new List<GamesCollectionViewEntry> { entry });
                settle(35);
            }

            settle(800);
        }
    }
}
