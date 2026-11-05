using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Playnite.Database;
using Playnite.SDK.Models;
using Playnite;
using Moq;
using NUnit.Framework;
using Playnite.Settings;
using Playnite.Common;
using System.Threading;

namespace Playnite.Tests.Database
{
    public class TestGameDatabase : GameDatabase
    {
        public TestGameDatabase() : base()
        {
            Game.DatabaseReference = this;
        }

        public TestGameDatabase(string path) : base(path)
        {
            Game.DatabaseReference = this;
        }

        public void ClearRegions()
        {
            Regions.Select(a => a.Id).ToList().ForEach(a => Regions.Remove(a));
            Assert.AreEqual(0, Regions.Count);
        }

        public void ClearPlatforms()
        {
            Platforms.Select(a => a.Id).ToList().ForEach(a => Platforms.Remove(a));
            Assert.AreEqual(0, Platforms.Count);
        }
    }

    [TestFixture]
    public class GameDatabaseTests
    {
        [OneTimeSetUp]
        public void Init()
        {
            // Some test are reading resources, which cannot be access until pack:// namespace is initialized
            // http://stackoverflow.com/questions/6005398/uriformatexception-invalid-uri-invalid-port-specified
            string s = System.IO.Packaging.PackUriHelper.UriSchemePack;
        }

        [Test]
        public void GetFullDbPathTest()
        {
            var appData = Environment.ExpandEnvironmentVariables("%AppData%");
            var progPath = PlaynitePaths.ProgramPath;
            Assert.AreEqual(Path.Combine(appData, @"playnite\games"), GameDatabase.GetFullDbPath(@"%AppData%\playnite\games"));
            Assert.AreEqual(Path.Combine(progPath, "games"), GameDatabase.GetFullDbPath(@"{PlayniteDir}\games"));
            Assert.AreEqual(@"c:\test\games", GameDatabase.GetFullDbPath(@"c:\test\games"));
            Assert.AreEqual(Path.Combine(Environment.CurrentDirectory, @"games"), GameDatabase.GetFullDbPath("games"));
        }

        [Test]
        public void ListUpdateTest()
        {
            using (var temp = TempDirectory.Create())
            using (var db = new GameDatabase(temp.TempPath))
            {
                db.OpenDatabase();
                db.Games.Add(new Game()
                {
                    GameId = "testid",
                    Name = "Test Game"
                });

                db.Games.Add(new Game()
                {
                    GameId = "testid2",
                    Name = "Test Game 2"
                });

                Assert.AreEqual(2, db.Games.Count);

                var games = db.Games.ToList();
                games[1].Name = "Changed Name";
                db.Games.Update(games[1]);

                games = db.Games.ToList();
                Assert.AreEqual("Changed Name", games[1].Name);

                db.Games.Remove(games[1]);
                Assert.AreEqual(1, db.Games.Count);
            }
        }

        [Test]
        public void DeleteGameImageCleanupTest()
        {
            using (var temp = TempDirectory.Create())
            using (var db = new GameDatabase(temp.TempPath))
            {
                db.OpenDatabase();
                var game = new Game("Test");
                db.Games.Add(game);
                game.Icon = db.AddFile(PlayniteTests.GenerateFakeFile(), game.Id, true, CancellationToken.None);
                game.BackgroundImage = db.AddFile(PlayniteTests.GenerateFakeFile(), game.Id, true, CancellationToken.None);
                game.CoverImage = db.AddFile(PlayniteTests.GenerateFakeFile(), game.Id, true, CancellationToken.None);

                Assert.IsNotEmpty(game.Icon);
                Assert.IsNotEmpty(game.BackgroundImage);
                Assert.IsNotEmpty(game.CoverImage);

                var files = Directory.GetFiles(db.GetFileStoragePath(game.Id));
                Assert.AreEqual(3, files.Count());

                db.Games.Remove(game);
                files = Directory.GetFiles(db.GetFileStoragePath(game.Id));
                Assert.AreEqual(0, files.Count());
            }
        }

        [Test]
        public void FieldsInUseTests()
        {
            using (var temp = TempDirectory.Create())
            using (var db = new GameDatabase(temp.TempPath))
            {
                db.OpenDatabase();
                GameDatabase.GenerateSampleData(db);

                var eventCount = 0;
                db.AgeRatingsInUseUpdated += (_, __) => eventCount++;
                db.CategoriesInUseUpdated += (_, __) => eventCount++;
                db.DevelopersInUseUpdated += (_, __) => eventCount++;
                db.FeaturesInUseUpdated += (_, __) => eventCount++;
                db.GenresInUseUpdated += (_, __) => eventCount++;
                db.PlatformsInUseUpdated += (_, __) => eventCount++;
                db.PublishersInUseUpdated += (_, __) => eventCount++;
                db.RegionsInUseUpdated += (_, __) => eventCount++;
                db.SeriesInUseUpdated += (_, __) => eventCount++;
                db.SourcesInUseUpdated += (_, __) => eventCount++;
                db.TagsInUseUpdated += (_, __) => eventCount++;

                Assert.AreEqual(1, db.UsedAgeRatings.Count);
                Assert.AreEqual(1, db.UsedCategories.Count);
                Assert.AreEqual(1, db.UsedDevelopers.Count);
                Assert.AreEqual(1, db.UsedFeastures.Count);
                Assert.AreEqual(1, db.UsedGenres.Count);
                Assert.AreEqual(1, db.UsedPlatforms.Count);
                Assert.AreEqual(1, db.UsedPublishers.Count);
                Assert.AreEqual(1, db.UsedRegions.Count);
                Assert.AreEqual(1, db.UsedSeries.Count);
                Assert.AreEqual(1, db.UsedSources.Count);
                Assert.AreEqual(1, db.UsedTags.Count);

                var addedCat = db.Categories.Add("new category");
                var addedCat2 = db.Categories.Add("new category2");
                Assert.AreEqual(1, db.UsedCategories.Count);

                var game = db.Games.First();
                game.CategoryIds.Add(addedCat.Id);
                db.Games.Update(game);
                Assert.AreEqual(2, db.UsedCategories.Count);
                db.Categories.Remove(addedCat);
                Assert.AreEqual(1, db.UsedCategories.Count);

                var newGame = new Game("test");
                newGame.CategoryIds = new List<Guid> { addedCat.Id, addedCat2.Id };
                db.Games.Add(newGame);
                Assert.AreEqual(2, db.UsedCategories.Count);
            }
        }

        [Test]
        public void UsedItemsLoadedOnOpenTest()
        {
            using (var temp = TempDirectory.Create())
            {
                var platform = new Platform("platform");
                var genre = new Genre("genre");
                var developer = new Company("developer");
                var publisher = new Company("publisher");
                var unusedCompany = new Company("unused company");
                var tag1 = new Tag("tag1");
                var tag2 = new Tag("tag2");
                var unusedTag = new Tag("unused tag");
                var category = new Category("category");
                var series = new Series("series");
                var ageRating = new AgeRating("age rating");
                var region = new Region("region");
                var source = new GameSource("source");
                var feature = new GameFeature("feature");
                var completionStatus = new CompletionStatus("status");
                var missingId = Guid.NewGuid();

                using (var db = new GameDatabase(temp.TempPath))
                {
                    db.OpenDatabase();
                    db.Platforms.Add(platform);
                    db.Genres.Add(genre);
                    db.Companies.Add(new List<Company> { developer, publisher, unusedCompany });
                    db.Tags.Add(new List<Tag> { tag1, tag2, unusedTag });
                    db.Categories.Add(category);
                    db.Series.Add(series);
                    db.AgeRatings.Add(ageRating);
                    db.Regions.Add(region);
                    db.Sources.Add(source);
                    db.Features.Add(feature);
                    db.CompletionStatuses.Add(completionStatus);

                    db.Games.Add(new Game("game1")
                    {
                        PlatformIds = new List<Guid> { platform.Id, missingId },
                        GenreIds = new List<Guid> { genre.Id },
                        DeveloperIds = new List<Guid> { developer.Id },
                        PublisherIds = new List<Guid> { publisher.Id, missingId },
                        TagIds = new List<Guid> { tag1.Id, missingId },
                        CategoryIds = new List<Guid> { category.Id },
                        SeriesIds = new List<Guid> { series.Id },
                        AgeRatingIds = new List<Guid> { ageRating.Id },
                        RegionIds = new List<Guid> { region.Id },
                        SourceId = source.Id,
                        FeatureIds = new List<Guid> { feature.Id },
                        CompletionStatusId = completionStatus.Id
                    });

                    db.Games.Add(new Game("game2")
                    {
                        PlatformIds = new List<Guid> { platform.Id },
                        DeveloperIds = new List<Guid> { developer.Id, missingId },
                        TagIds = new List<Guid> { tag2.Id, tag1.Id },
                        SourceId = missingId,
                        CompletionStatusId = missingId
                    });

                    db.Games.Add(new Game("game3"));
                }

                using (var db = new GameDatabase(temp.TempPath))
                {
                    db.OpenDatabase();
                    CollectionAssert.AreEquivalent(new[] { platform.Id }, db.UsedPlatforms);
                    CollectionAssert.AreEquivalent(new[] { genre.Id }, db.UsedGenres);
                    CollectionAssert.AreEquivalent(new[] { developer.Id }, db.UsedDevelopers);
                    CollectionAssert.AreEquivalent(new[] { publisher.Id }, db.UsedPublishers);
                    CollectionAssert.AreEquivalent(new[] { tag1.Id, tag2.Id }, db.UsedTags);
                    CollectionAssert.AreEquivalent(new[] { category.Id }, db.UsedCategories);
                    CollectionAssert.AreEquivalent(new[] { series.Id }, db.UsedSeries);
                    CollectionAssert.AreEquivalent(new[] { ageRating.Id }, db.UsedAgeRatings);
                    CollectionAssert.AreEquivalent(new[] { region.Id }, db.UsedRegions);
                    CollectionAssert.AreEquivalent(new[] { source.Id }, db.UsedSources);
                    CollectionAssert.AreEquivalent(new[] { feature.Id }, db.UsedFeastures);
                    CollectionAssert.AreEquivalent(new[] { completionStatus.Id }, db.UsedCompletionStatuses);
                }
            }
        }

        [Test]
        public void GameImportPlatformTest()
        {
            using (var temp = TempDirectory.Create())
            using (var db = new TestGameDatabase(temp.TempPath))
            {
                db.OpenDatabase();
                db.ClearPlatforms();

                // Import based on specificication id, should use spec
                var imported = db.ImportGame(new GameMetadata
                {
                    Platforms = new HashSet<MetadataProperty> { new MetadataSpecProperty("pc_windows") }
                }, Guid.Empty);

                Assert.AreEqual("pc_windows", db.Platforms.First().SpecificationId);
                Assert.AreEqual("pc_windows", imported.Platforms[0].SpecificationId);
                Assert.AreEqual("PC (Windows)", imported.Platforms[0].Name);

                // Import based on specification name, should use spec
                db.ClearPlatforms();
                imported = db.ImportGame(new GameMetadata
                {
                    Platforms = new HashSet<MetadataProperty> { new MetadataSpecProperty("PC (Windows)") }
                }, Guid.Empty);

                Assert.AreEqual("pc_windows", db.Platforms.First().SpecificationId);
                Assert.AreEqual("pc_windows", imported.Platforms[0].SpecificationId);
                Assert.AreEqual("PC (Windows)", imported.Platforms[0].Name);

                // Field name matching test
                imported = db.ImportGame(new GameMetadata
                {
                    Platforms = new HashSet<MetadataProperty> { new MetadataNameProperty("PC(Windows)") }
                }, Guid.Empty);

                Assert.AreEqual("pc_windows", imported.Platforms[0].SpecificationId);
                Assert.AreEqual("PC (Windows)", imported.Platforms[0].Name);
                Assert.AreEqual(1, db.Platforms.Count);

                // Import based on existing name
                var plat = db.Platforms.First();
                plat.Name = "PC (Windows) 1";
                db.Platforms.Update(plat);
                imported = db.ImportGame(new GameMetadata
                {
                    Platforms = new HashSet<MetadataProperty> { new MetadataNameProperty("PC (Windows) 1") }
                }, Guid.Empty);

                Assert.AreEqual("pc_windows", imported.Platforms[0].SpecificationId);
                Assert.AreEqual("PC (Windows) 1", imported.Platforms[0].Name);
                Assert.AreEqual(1, db.Platforms.Count);

                // Import of uknown platform
                imported = db.ImportGame(new GameMetadata
                {
                    Platforms = new HashSet<MetadataProperty> { new MetadataNameProperty("test") }
                }, Guid.Empty);

                Assert.AreEqual(null, imported.Platforms[0].SpecificationId);
                Assert.AreEqual("test", imported.Platforms[0].Name);
                Assert.AreEqual(2, db.Platforms.Count);
            }
        }

        [Test]
        public void GameImportRegionTest()
        {
            using (var temp = TempDirectory.Create())
            using (var db = new TestGameDatabase(temp.TempPath))
            {
                db.OpenDatabase();
                db.ClearRegions();

                // Import based on specificication id, should use spec
                var imported = db.ImportGame(new GameMetadata
                {
                    Regions = new HashSet<MetadataProperty> { new MetadataSpecProperty("world") }
                }, Guid.Empty);

                Assert.AreEqual("world", db.Regions.First().SpecificationId);
                Assert.AreEqual("world", imported.Regions[0].SpecificationId);
                Assert.AreEqual("World", imported.Regions[0].Name);

                // Import based on specification name, should use spec
                db.ClearRegions();
                imported = db.ImportGame(new GameMetadata
                {
                    Regions = new HashSet<MetadataProperty> { new MetadataSpecProperty("World") }
                }, Guid.Empty);

                Assert.AreEqual("world", db.Regions.First().SpecificationId);
                Assert.AreEqual("world", imported.Regions[0].SpecificationId);
                Assert.AreEqual("World", imported.Regions[0].Name);

                // Field name matching test
                imported = db.ImportGame(new GameMetadata
                {
                    Regions = new HashSet<MetadataProperty> { new MetadataNameProperty("Wo rld") }
                }, Guid.Empty);

                Assert.AreEqual("world", imported.Regions[0].SpecificationId);
                Assert.AreEqual("World", imported.Regions[0].Name);
                Assert.AreEqual(1, db.Regions.Count);

                // Import based on existing name
                var region = db.Regions.First();
                region.Name = "World 1";
                db.Regions.Update(region);
                imported = db.ImportGame(new GameMetadata
                {
                    Regions = new HashSet<MetadataProperty> { new MetadataNameProperty("World 1") }
                }, Guid.Empty);

                Assert.AreEqual("world", imported.Regions[0].SpecificationId);
                Assert.AreEqual("World 1", imported.Regions[0].Name);
                Assert.AreEqual(1, db.Regions.Count);

                // Import of uknown Region
                imported = db.ImportGame(new GameMetadata
                {
                    Regions = new HashSet<MetadataProperty> { new MetadataNameProperty("test") }
                }, Guid.Empty);

                Assert.AreEqual(null, imported.Regions[0].SpecificationId);
                Assert.AreEqual("test", imported.Regions[0].Name);
                Assert.AreEqual(2, db.Regions.Count);
            }
        }

        [Test]
        public void GetImportedRomFilesTest()
        {
            using (var db = new GameDbTestWrapper())
            {
            }
        }

        [Test]
        public void GetImportedRomFilesVariableTest()
        {
            using (var db = new GameDbTestWrapper())
            {
            }
        }
    }
}
