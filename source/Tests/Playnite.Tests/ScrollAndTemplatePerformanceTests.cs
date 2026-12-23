using NUnit.Framework;
using Playnite.Behaviors;
using Playnite.Common;
using Playnite.Database;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.Tests.Database;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Playnite.Tests
{
    [TestFixture]
    public class ScrollAndTemplatePerformanceTests
    {
        [Test]
        public void ComputeSmoothScrollStep_ConvergesMonotonicallyWithoutOvershoot_Test()
        {
            // Positive delta
            double current = 0.0;
            const double targetPos = 500.0;
            const double duration = 0.25;
            for (int i = 0; i < 120; i++)
            {
                double next = ScrollViewerBehaviours.ComputeSmoothScrollStep(current, targetPos, 1.0 / 60.0, duration);
                Assert.GreaterOrEqual(next, current, "Positive scroll step moved backwards.");
                Assert.LessOrEqual(next, targetPos, "Positive scroll step overshot target.");
                current = next;
                if (current == targetPos)
                {
                    break;
                }
            }
            Assert.AreEqual(targetPos, current);

            // Negative delta
            current = 800.0;
            const double targetNeg = 150.0;
            for (int i = 0; i < 120; i++)
            {
                double next = ScrollViewerBehaviours.ComputeSmoothScrollStep(current, targetNeg, 1.0 / 120.0, duration);
                Assert.LessOrEqual(next, current, "Negative scroll step moved backwards.");
                Assert.GreaterOrEqual(next, targetNeg, "Negative scroll step overshot target.");
                current = next;
                if (current == targetNeg)
                {
                    break;
                }
            }
            Assert.AreEqual(targetNeg, current);

            // Snap within 0.5px and zero/negative duration
            Assert.AreEqual(100.0, ScrollViewerBehaviours.ComputeSmoothScrollStep(99.6, 100.0, 0.016, 0.25));
            Assert.AreEqual(250.0, ScrollViewerBehaviours.ComputeSmoothScrollStep(10.0, 250.0, 0.016, 0.0));
            Assert.AreEqual(250.0, ScrollViewerBehaviours.ComputeSmoothScrollStep(10.0, 250.0, 0.016, -0.1));
        }

        [Test]
        public void ScrollVelocityTracker_ComputesResetsAndHandlesEdgeCases_Test()
        {
            var tracker = new ScrollVelocityTracker();
            Assert.AreEqual(0.0, tracker.VelocityPixelsPerSecond);
            Assert.AreEqual(0, tracker.ScrollDirection);

            // Positive scroll
            var v1 = tracker.RecordScroll(120.0, 0.04);
            Assert.AreEqual(3000.0, v1, 1e-6);
            Assert.AreEqual(3000.0, tracker.VelocityPixelsPerSecond, 1e-6);
            Assert.AreEqual(1, tracker.ScrollDirection);

            // Negative scroll
            var v2 = tracker.RecordScroll(-200.0, 0.05);
            Assert.AreEqual(-4000.0, v2, 1e-6);
            Assert.AreEqual(-4000.0, tracker.VelocityPixelsPerSecond, 1e-6);
            Assert.AreEqual(-1, tracker.ScrollDirection);

            // Non-positive elapsed time should not divide by zero or clobber velocity
            var vNonPos = tracker.RecordScroll(-50.0, 0.0);
            Assert.AreEqual(-4000.0, vNonPos, 1e-6);
            Assert.AreEqual(-1, tracker.ScrollDirection);

            // Idle gap (> 0.25s) resets velocity
            var vIdle = tracker.RecordScroll(100.0, 0.30);
            Assert.AreEqual(0.0, vIdle);
            Assert.AreEqual(0.0, tracker.VelocityPixelsPerSecond);
            Assert.AreEqual(0, tracker.ScrollDirection);

            // Zero delta resets velocity and direction
            tracker.RecordScroll(100.0, 0.02);
            Assert.AreEqual(5000.0, tracker.VelocityPixelsPerSecond, 1e-6);
            var vZero = tracker.RecordScroll(0.0, 0.02);
            Assert.AreEqual(0.0, vZero);
            Assert.AreEqual(0.0, tracker.VelocityPixelsPerSecond);
            Assert.AreEqual(0, tracker.ScrollDirection);

            // Explicit Reset()
            tracker.RecordScroll(60.0, 0.02);
            tracker.Reset();
            Assert.AreEqual(0.0, tracker.VelocityPixelsPerSecond);
            Assert.AreEqual(0, tracker.ScrollDirection);
        }

        [Test]
        public void GamesCollectionViewEntry_CachesCollectionWrappersAndInvalidatesCorrectly_Test()
        {
            using var temp = TempDirectory.Create();
            using var db = new TestGameDatabase(temp.TempPath);
            db.OpenDatabase();

            var tag1 = db.Tags.Add("Tag1");
            var tag2 = db.Tags.Add("Tag2");
            var genre1 = db.Genres.Add("Genre1");
            var platform1 = db.Platforms.Add("Platform1");
            var dev1 = db.Companies.Add("Dev1");
            var pub1 = db.Companies.Add("Pub1");
            var cat1 = db.Categories.Add("Cat1");
            var feat1 = db.Features.Add("Feat1");
            var age1 = db.AgeRatings.Add("Age1");
            var series1 = db.Series.Add("Series1");
            var region1 = db.Regions.Add("Region1");

            var game = new Game("Cached Game")
            {
                TagIds = new List<Guid> { tag1.Id },
                GenreIds = new List<Guid> { genre1.Id },
                PlatformIds = new List<Guid> { platform1.Id },
                DeveloperIds = new List<Guid> { dev1.Id },
                PublisherIds = new List<Guid> { pub1.Id },
                CategoryIds = new List<Guid> { cat1.Id },
                FeatureIds = new List<Guid> { feat1.Id },
                AgeRatingIds = new List<Guid> { age1.Id },
                SeriesIds = new List<Guid> { series1.Id },
                RegionIds = new List<Guid> { region1.Id },
                Roms = new ObservableCollection<GameRom> { new GameRom("Disc 1", "game1.iso") }
            };
            db.Games.Add(game);

            var settings = new PlayniteSettings();
            using var entry = new GamesCollectionViewEntry(game, null, settings);

            // Repeated accesses must return the exact same cached reference
            var tagsA = entry.Tags;
            var genresA = entry.Genres;
            var platformsA = entry.Platforms;
            var devsA = entry.Developers;
            var pubsA = entry.Publishers;
            var catsA = entry.Categories;
            var featsA = entry.Features;
            var agesA = entry.AgeRatings;
            var seriesA = entry.Series;
            var regionsA = entry.Regions;

            Assert.AreSame(tagsA, entry.Tags);
            Assert.AreSame(genresA, entry.Genres);
            Assert.AreSame(platformsA, entry.Platforms);
            Assert.AreSame(devsA, entry.Developers);
            Assert.AreSame(pubsA, entry.Publishers);
            Assert.AreSame(catsA, entry.Categories);
            Assert.AreSame(featsA, entry.Features);
            Assert.AreSame(agesA, entry.AgeRatings);
            Assert.AreSame(seriesA, entry.Series);
            Assert.AreSame(regionsA, entry.Regions);
            Assert.AreEqual("game1.iso", entry.RomList);

            // Invalidate via TagIds change
            game.TagIds = new List<Guid> { tag1.Id, tag2.Id };
            var tagsB = entry.Tags;
            Assert.AreNotSame(tagsA, tagsB);
            Assert.AreEqual(2, tagsB.Count);
            Assert.AreSame(tagsB, entry.Tags);
            // Unrelated caches remain intact
            Assert.AreSame(genresA, entry.Genres);

            // Invalidate via OnPropertyChanged("Tags")
            entry.OnPropertyChanged(nameof(Game.Tags));
            var tagsC = entry.Tags;
            Assert.AreNotSame(tagsB, tagsC);
            Assert.AreSame(tagsC, entry.Tags);

            // Invalidate via OnPropertyChanged("TagIds")
            entry.OnPropertyChanged(nameof(Game.TagIds));
            var tagsD = entry.Tags;
            Assert.AreNotSame(tagsC, tagsD);
            Assert.AreSame(tagsD, entry.Tags);

            // In-place Game.Roms mutations must be immediately reflected by RomList without calling OnPropertyChanged manually.
            game.Roms.Add(new GameRom("Disc 2", "game2.iso"));
            Assert.AreEqual("game1.iso, game2.iso", entry.RomList);

            // Replacing Roms collection is also reflected immediately.
            game.Roms = new ObservableCollection<GameRom> { new GameRom("Disc 3", "game3.iso") };
            Assert.AreEqual("game3.iso", entry.RomList);

            // Clear all 10 caches on string.Empty
            var cachedBeforeClear = new object[]
            {
                entry.Tags, entry.Genres, entry.Platforms, entry.Developers, entry.Publishers,
                entry.Categories, entry.Features, entry.AgeRatings, entry.Series, entry.Regions
            };

            entry.OnPropertyChanged(string.Empty);

            Assert.AreNotSame(cachedBeforeClear[0], entry.Tags);
            Assert.AreNotSame(cachedBeforeClear[1], entry.Genres);
            Assert.AreNotSame(cachedBeforeClear[2], entry.Platforms);
            Assert.AreNotSame(cachedBeforeClear[3], entry.Developers);
            Assert.AreNotSame(cachedBeforeClear[4], entry.Publishers);
            Assert.AreNotSame(cachedBeforeClear[5], entry.Categories);
            Assert.AreNotSame(cachedBeforeClear[6], entry.Features);
            Assert.AreNotSame(cachedBeforeClear[7], entry.AgeRatings);
            Assert.AreNotSame(cachedBeforeClear[8], entry.Series);
            Assert.AreNotSame(cachedBeforeClear[9], entry.Regions);

            // Further in-place mutation still reflects immediately.
            game.Roms.Add(new GameRom("Disc 4", "game4.iso"));
            Assert.AreEqual("game3.iso, game4.iso", entry.RomList);
        }

        [Test]
        public void GamesCollectionViewEntry_CachedListsReflectChangesWithoutNotifications_Test()
        {
            using var temp = TempDirectory.Create();
            using var db = new TestGameDatabase(temp.TempPath);
            db.OpenDatabase();
            var game = new Game("Game");
            db.Games.Add(game);
            using var entry = new GamesCollectionViewEntry(game, null, new PlayniteSettings());

            void testList<T>(IItemCollection<T> collection, Action<List<Guid>> assignIds, Func<List<Guid>> getIds, Func<ComparableDbItemList<T>> getList) where T : DatabaseObject
            {
                var name = typeof(T).Name;
                string list() => string.Join(", ", getList().Select(a => a.Name));
                var itemA = collection.Add("A");
                var itemB = collection.Add("B");
                var itemC = collection.Add("C");
                assignIds(new List<Guid> { itemB.Id, itemA.Id });
                Assert.AreEqual("A, B", list(), name);

                // Extensions can modify assigned list directly and just call update on the game afterwards.
                getIds().Add(itemC.Id);
                db.Games.Update(game);
                Assert.AreEqual("A, B, C", list(), name);

                // Same count, different item.
                getIds()[getIds().IndexOf(itemC.Id)] = collection.Add("D").Id;
                Assert.AreEqual("A, B, D", list(), name);

                // Lists are sorted by name.
                itemA.Name = "Z";
                collection.Update(itemA);
                Assert.AreEqual("B, D, Z", list(), name);

                // Removes the item from all games that use it.
                collection.Remove(itemB.Id);
                Assert.AreEqual("D, Z", list(), name);

                var notInDbYet = Activator.CreateInstance<T>();
                notInDbYet.Name = "E";
                getIds().Add(notInDbYet.Id);
                Assert.AreEqual("D, Z", list(), name);
                collection.Add(notInDbYet);
                Assert.AreEqual("D, E, Z", list(), name);

                Assert.AreSame(getList(), getList(), name);
                getIds().Clear();
                Assert.AreEqual("", list(), name);
                assignIds(null);
                Assert.AreEqual("", list(), name);
            }

            testList(db.Tags, a => game.TagIds = a, () => game.TagIds, () => entry.Tags);
            testList(db.Features, a => game.FeatureIds = a, () => game.FeatureIds, () => entry.Features);
            testList(db.Genres, a => game.GenreIds = a, () => game.GenreIds, () => entry.Genres);
            testList(db.Companies, a => game.DeveloperIds = a, () => game.DeveloperIds, () => entry.Developers);
            testList(db.Companies, a => game.PublisherIds = a, () => game.PublisherIds, () => entry.Publishers);
            testList(db.Categories, a => game.CategoryIds = a, () => game.CategoryIds, () => entry.Categories);
            testList(db.AgeRatings, a => game.AgeRatingIds = a, () => game.AgeRatingIds, () => entry.AgeRatings);
            testList(db.Series, a => game.SeriesIds = a, () => game.SeriesIds, () => entry.Series);
            testList(db.Regions, a => game.RegionIds = a, () => game.RegionIds, () => entry.Regions);
            testList(db.Platforms, a => game.PlatformIds = a, () => game.PlatformIds, () => entry.Platforms);
        }
    }
}
