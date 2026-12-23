using NUnit.Framework;
using Playnite.Common;
using Playnite.Controllers;
using Playnite.Database;
using Playnite.Plugins;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.Tests.Database;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Windows.Data;

namespace Playnite.DesktopApp.Tests
{
    [TestFixture]
    [Apartment(ApartmentState.STA)]
    public class DesktopCollectionViewTests
    {
        private TempDirectory tempDirectory;
        private GameDatabase database;
        private ExtensionFactory extensions;
        private PlayniteSettings settings;
        private DesktopCollectionView view;

        private Tag tagA;
        private Tag tagB;
        private Tag tagC;
        private Game gameAB;
        private Game gameC;

        [SetUp]
        public void Setup()
        {
            tempDirectory = TempDirectory.Create();
            database = new TestGameDatabase(tempDirectory.TempPath);
            database.OpenDatabase();
            tagA = database.Tags.Add("Tag A");
            tagB = database.Tags.Add("Tag B");
            tagC = database.Tags.Add("Tag C");
            gameAB = new Game("Game AB") { TagIds = new List<Guid> { tagA.Id, tagB.Id } };
            gameC = new Game("Game C") { TagIds = new List<Guid> { tagC.Id } };
            database.Games.Add(new List<Game> { gameAB, gameC });

            extensions = new ExtensionFactory(database, new GameControllerFactory(), null);
            settings = new PlayniteSettings();
        }

        [TearDown]
        public void Teardown()
        {
            view?.Dispose();
            view = null;
            extensions.Dispose();
            database.Dispose();
            tempDirectory.Dispose();
        }

        private DesktopCollectionView CreateView(GroupableField grouping)
        {
            settings.ViewSettings.GroupingOrder = grouping;
            view = new DesktopCollectionView(database, settings, extensions);
            return view;
        }

        private List<GamesCollectionViewEntry> EntriesOf(Guid gameId)
        {
            return view.Items.Where(a => a.Game.Id == gameId).ToList();
        }

        /// <summary>
        /// Captures the re-sort nudges (Move notifications) the view raises on Items while running the action.
        /// The WPF ListCollectionView sits first in the Items.CollectionChanged chain and rejects the
        /// (0, 0) nudge for any entry not at index 0, which would stop later handlers from seeing it,
        /// so the default view is detached from Items before capturing. Call this last in a test.
        /// </summary>
        private List<GamesCollectionViewEntry> CaptureMovedEntries(Action action)
        {
            var moved = new List<GamesCollectionViewEntry>();
            NotifyCollectionChangedEventHandler handler = (s, e) =>
            {
                if (e.Action == NotifyCollectionChangedAction.Move)
                {
                    moved.AddRange(e.NewItems.Cast<GamesCollectionViewEntry>());
                }
            };

            view.CollectionView.DetachFromSourceCollection();
            view.Items.CollectionChanged += handler;
            try
            {
                action();
            }
            finally
            {
                view.Items.CollectionChanged -= handler;
            }

            return moved;
        }

        [Test]
        public void DeletedTagIsNotUsedForSorting()
        {
            settings.ViewSettings.SortingOrder = SortOrder.Tags;
            settings.ViewSettings.SortingOrderDirection = SortOrderDirection.Ascending;
            gameAB.TagIds = new List<Guid> { tagA.Id, tagC.Id };
            gameC.TagIds = new List<Guid> { tagB.Id };
            CreateView(GroupableField.None);
            string games() => string.Join(", ", view.CollectionView.Cast<GamesCollectionViewEntry>().Select(a => $"{a.Name}: {string.Join("+", a.Tags.Select(b => b.Name))}"));
            Assert.AreEqual("Game AB: Tag A+Tag C, Game C: Tag B", games());

            database.Tags.Remove(tagA);
            view.CollectionView.Refresh();
            Assert.AreEqual("Game C: Tag B, Game AB: Tag C", games());
        }

        private void AddGamesForSorting()
        {
            var random = new Random(1);
            var names = new[] { "co-op", "Coop", "CO-OP 2", "chata", "Cyril", "Éternal", "Eternal", "Zelda", "ångström", "Doom 10", "Doom 2", "Doom™", null, "" };
            string pickName() => names[random.Next(names.Length)];
            List<Guid> pickIds(List<Guid> ids) => random.Next(4) == 0 ? null : ids.OrderBy(a => random.Next()).Take(random.Next(0, 4)).ToList();
            T create<T>(int id) where T : DatabaseObject, new() => new T { Name = id == 0 ? null : pickName() };

            var tags = Enumerable.Range(0, 12).Select(create<Tag>).ToList();
            var genres = Enumerable.Range(0, 12).Select(create<Genre>).ToList();
            var companies = Enumerable.Range(0, 12).Select(create<Company>).ToList();
            var platforms = Enumerable.Range(0, 5).Select(create<Platform>).ToList();
            var sources = Enumerable.Range(0, 5).Select(create<GameSource>).ToList();
            database.Tags.Add(tags);
            database.Genres.Add(genres);
            database.Companies.Add(companies);
            database.Platforms.Add(platforms);
            database.Sources.Add(sources);
            database.Games.Add(Enumerable.Range(0, 150).Select(a => new Game(pickName())
            {
                SortingName = random.Next(4) == 0 ? pickName() : null,
                TagIds = pickIds(tags.Select(b => b.Id).ToList()),
                GenreIds = pickIds(genres.Select(b => b.Id).ToList()),
                DeveloperIds = pickIds(companies.Select(b => b.Id).ToList()),
                PlatformIds = pickIds(platforms.Select(b => b.Id).ToList()),
                SourceId = random.Next(3) == 0 ? Guid.Empty : sources[random.Next(sources.Count)].Id,
                Version = pickName(),
                InstallDirectory = pickName(),
                IsInstalled = random.Next(2) == 0,
                Favorite = random.Next(2) == 0,
                Playtime = (ulong)random.Next(5),
                UserScore = random.Next(3) == 0 ? (int?)null : random.Next(100),
                InstallSize = random.Next(3) == 0 ? (ulong?)null : (ulong)random.Next(3),
                LastActivity = random.Next(3) == 0 ? (DateTime?)null : new DateTime(2020, 1, 1).AddDays(random.Next(20)),
                ReleaseDate = random.Next(3) == 0 ? (ReleaseDate?)null : new ReleaseDate(2000 + random.Next(4))
            }).ToList());
        }

        [TestCase("en-US")]
        [TestCase("cs-CZ")]
        [TestCase("sv-SE")]
        public void SortingMatchesSortDescriptions(string culture)
        {
            var originalCulture = Thread.CurrentThread.CurrentCulture;
            Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
            try
            {
                AddGamesForSorting();
                CreateView(GroupableField.Tag);
                var primaryFields = Enum.GetNames(typeof(SortOrder)).Concat(new[]
                {
                    nameof(GamesCollectionViewEntry.Tag),
                    nameof(GamesCollectionViewEntry.Source),
                    nameof(GamesCollectionViewEntry.NameGroup),
                    nameof(GamesCollectionViewEntry.ReleaseYear),
                    nameof(GamesCollectionViewEntry.UserScoreGroup),
                    nameof(GamesCollectionViewEntry.LastActivitySegment),
                    nameof(GamesCollectionViewEntry.InstallationState),
                    nameof(GamesCollectionViewEntry.InstallDriveGroup)
                });

                foreach (var field in primaryFields)
                {
                    foreach (var direction in new[] { ListSortDirection.Ascending, ListSortDirection.Descending })
                    {
                        var descriptions = new List<SortDescription> { new SortDescription(field, direction), new SortDescription("Name", ListSortDirection.Ascending) };
                        var expected = new System.Windows.Data.ListCollectionView(view.Items.ToList());
                        descriptions.ForEach(a => expected.SortDescriptions.Add(a));
                        var actual = new System.Windows.Data.ListCollectionView(view.Items.ToList()) { CustomSort = new GamesCollectionViewEntryComparer(descriptions) };
                        CollectionAssert.AreEqual(expected.Cast<object>().ToList(), actual.Cast<object>().ToList(), $"{field} {direction}");
                    }
                }
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = originalCulture;
            }
        }

        [Test]
        public void SortingHandlesFailingValuesLikeSortDescriptions()
        {
            // Name can't be read from an entry without a game.
            var failingEntry = new GamesCollectionViewEntry(null, null, settings, true);
            var entryAB = new GamesCollectionViewEntry(gameAB, null, settings, true);
            var entryC = new GamesCollectionViewEntry(gameC, null, settings, true);
            Assert.Throws<NullReferenceException>(() => failingEntry.Name.ToString());

            foreach (var direction in new[] { ListSortDirection.Ascending, ListSortDirection.Descending })
            {
                var entries = new List<GamesCollectionViewEntry> { entryC, failingEntry, entryAB };
                var description = new SortDescription("Name", direction);
                var expected = new System.Windows.Data.ListCollectionView(entries);
                expected.SortDescriptions.Add(description);
                var actual = new System.Windows.Data.ListCollectionView(entries) { CustomSort = new GamesCollectionViewEntryComparer(new[] { description }) };
                // Comparing indexes because failing entry can't be converted to string for assert messages.
                CollectionAssert.AreEqual(entries.Select(a => expected.IndexOf(a)), entries.Select(a => actual.IndexOf(a)), direction.ToString());
            }
        }

        [Test]
        public void RefreshSortsByCurrentValues()
        {
            CreateView(GroupableField.None);
            List<string> names() => view.CollectionView.Cast<GamesCollectionViewEntry>().Select(a => a.Name).ToList();
            CollectionAssert.AreEqual(new[] { "Game AB", "Game C" }, names());

            gameAB.Name = "Game D";
            view.CollectionView.Refresh();
            CollectionAssert.AreEqual(new[] { "Game C", "Game D" }, names());

            settings.ViewSettings.SortingOrderDirection = SortOrderDirection.Descending;
            CollectionAssert.AreEqual(new[] { "Game D", "Game C" }, names());

            database.Games.Add(new Game("Game CC"));
            CollectionAssert.AreEqual(new[] { "Game D", "Game CC", "Game C" }, names());
        }

        [Test]
        public void GroupedByTagGameWithTwoTagsHasTwoEntries()
        {
            CreateView(GroupableField.Tag);
            var entries = EntriesOf(gameAB.Id);
            Assert.AreEqual(2, entries.Count);
            CollectionAssert.AreEquivalent(new[] { tagA.Id, tagB.Id }, entries.Select(a => a.Tag.Id));
            Assert.AreEqual(3, view.Items.Count);
        }

        [Test]
        public void UngroupedViewHasOneEntryPerGame()
        {
            CreateView(GroupableField.None);
            Assert.AreEqual(2, view.Items.Count);
            Assert.AreEqual(1, EntriesOf(gameAB.Id).Count);
            Assert.AreEqual(1, EntriesOf(gameC.Id).Count);
        }

        [Test]
        public void UpdatingGameNameNotifiesAllGroupedEntries()
        {
            CreateView(GroupableField.Tag);
            var entries = EntriesOf(gameAB.Id);
            var notified = new HashSet<GamesCollectionViewEntry>();
            foreach (var entry in entries)
            {
                entry.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName == nameof(GamesCollectionViewEntry.Name))
                    {
                        notified.Add((GamesCollectionViewEntry)s);
                    }
                };
            }

            var game = database.Games[gameAB.Id];
            game.Name = "Renamed";
            database.Games.Update(game);

            CollectionAssert.AreEquivalent(entries, notified);
            Assert.IsTrue(entries.All(a => a.Name == "Renamed"));
        }

        [Test]
        public void UpdatingGameResortsEveryGroupedEntry()
        {
            CreateView(GroupableField.Tag);
            var entries = EntriesOf(gameAB.Id);
            var game = database.Games[gameAB.Id];
            var moved = CaptureMovedEntries(() =>
            {
                game.Name = "Renamed";
                database.Games.Update(game);
            });

            CollectionAssert.AreEquivalent(entries, moved);
        }

        [Test]
        public void ChangingTagsRebuildsEntriesToNewTagSet()
        {
            CreateView(GroupableField.Tag);
            var game = database.Games[gameAB.Id];
            game.TagIds = new List<Guid> { tagB.Id, tagC.Id };
            database.Games.Update(game);

            var entries = EntriesOf(gameAB.Id);
            CollectionAssert.AreEquivalent(new[] { tagB.Id, tagC.Id }, entries.Select(a => a.Tag.Id));

            // Entries created by the rebuild keep receiving later updates.
            var moved = CaptureMovedEntries(() =>
            {
                game.Name = "Renamed";
                database.Games.Update(game);
            });

            CollectionAssert.AreEquivalent(entries, moved);
        }

        [Test]
        public void RemovingGameRemovesAllItsEntries()
        {
            CreateView(GroupableField.Tag);
            database.Games.Remove(gameAB.Id);

            Assert.AreEqual(0, EntriesOf(gameAB.Id).Count);
            Assert.AreEqual(1, view.Items.Count);
            Assert.AreEqual(gameC.Id, view.Items[0].Game.Id);
        }

        [Test]
        public void AddingGameAddsItsEntries()
        {
            CreateView(GroupableField.Tag);
            var newGame = new Game("New game") { TagIds = new List<Guid> { tagA.Id, tagC.Id } };
            database.Games.Add(newGame);

            var entries = EntriesOf(newGame.Id);
            CollectionAssert.AreEquivalent(new[] { tagA.Id, tagC.Id }, entries.Select(a => a.Tag.Id));
            Assert.AreEqual(5, view.Items.Count);

            var moved = CaptureMovedEntries(() =>
            {
                newGame.Name = "Renamed";
                database.Games.Update(newGame);
            });

            CollectionAssert.AreEquivalent(entries, moved);
        }

        [Test]
        public void RenamingTagRefreshesAffectedEntries()
        {
            CreateView(GroupableField.Tag);
            var notified = new HashSet<GamesCollectionViewEntry>();
            foreach (var entry in view.Items)
            {
                entry.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName == nameof(GamesCollectionViewEntry.Tag))
                    {
                        notified.Add((GamesCollectionViewEntry)s);
                    }
                };
            }

            var tag = database.Tags[tagA.Id];
            tag.Name = "Tag A renamed";
            database.Tags.Update(tag);

            CollectionAssert.AreEquivalent(EntriesOf(gameAB.Id), notified);
        }

        [Test]
        public void SwitchingGroupingRebuildsEntriesThatReceiveUpdates()
        {
            CreateView(GroupableField.Tag);
            settings.ViewSettings.GroupingOrder = GroupableField.None;

            var entries = EntriesOf(gameAB.Id);
            Assert.AreEqual(1, entries.Count);
            Assert.AreEqual(2, view.Items.Count);

            var game = database.Games[gameAB.Id];
            var moved = CaptureMovedEntries(() =>
            {
                game.Name = "Renamed";
                database.Games.Update(game);
            });

            CollectionAssert.AreEquivalent(entries, moved);
        }

        [TestCase(GroupableField.Category)]
        [TestCase(GroupableField.Genre)]
        [TestCase(GroupableField.Developer)]
        [TestCase(GroupableField.Publisher)]
        [TestCase(GroupableField.Tag)]
        [TestCase(GroupableField.Feature)]
        [TestCase(GroupableField.Platform)]
        [TestCase(GroupableField.Series)]
        [TestCase(GroupableField.AgeRating)]
        [TestCase(GroupableField.Region)]
        public void ShowSelectedGroupsOnlyHidesOtherGroups(GroupableField grouping)
        {
            var game = new Game("Game");
            IdItemFilterItemProperties selectFirst<T>(IItemCollection<T> collection, Action<List<Guid>> assign) where T : DatabaseObject
            {
                var ids = new List<Guid> { collection.Add("Selected").Id, collection.Add("Other").Id };
                assign(ids);
                return new IdItemFilterItemProperties(ids[0]);
            }

            var filter = settings.FilterSettings;
            filter.Category = selectFirst(database.Categories, ids => game.CategoryIds = ids);
            filter.Genre = selectFirst(database.Genres, ids => game.GenreIds = ids);
            filter.Developer = selectFirst(database.Companies, ids => game.DeveloperIds = ids);
            filter.Publisher = selectFirst(database.Companies, ids => game.PublisherIds = ids);
            filter.Tag = selectFirst(database.Tags, ids => game.TagIds = ids);
            filter.Feature = selectFirst(database.Features, ids => game.FeatureIds = ids);
            filter.Platform = selectFirst(database.Platforms, ids => game.PlatformIds = ids);
            filter.Series = selectFirst(database.Series, ids => game.SeriesIds = ids);
            filter.AgeRating = selectFirst(database.AgeRatings, ids => game.AgeRatingIds = ids);
            filter.Region = selectFirst(database.Regions, ids => game.RegionIds = ids);
            database.Games.Add(game);

            CreateView(grouping);
            List<string> groups() => view.CollectionView.Groups.Cast<CollectionViewGroup>().Select(a => a.Name.ToString()).ToList();
            CollectionAssert.AreEqual(new[] { "Other", "Selected" }, groups());

            filter.ShowSelectedGroupsOnly = true;
            CollectionAssert.AreEqual(new[] { "Selected" }, groups());

            settings.ViewSettings.SortingOrderDirection = SortOrderDirection.Descending;
            CollectionAssert.AreEqual(new[] { "Selected" }, groups());

            filter.ShowSelectedGroupsOnly = false;
            CollectionAssert.AreEquivalent(new[] { "Other", "Selected" }, groups());
        }
    }
}
