using NUnit.Framework;
using Playnite.Common;
using Playnite.Controllers;
using Playnite.Database;
using Playnite.Plugins;
using Playnite.SDK.Models;
using Playnite.Tests.Database;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading;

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
    }
}
