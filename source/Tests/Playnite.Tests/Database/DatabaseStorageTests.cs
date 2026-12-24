using LiteDB;
using Moq;
using NUnit.Framework;
using Playnite.Common;
using Playnite.Database;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace Playnite.Tests.Database
{
    [TestFixture]
    public class DatabaseStorageTests
    {
        // Fails one time while changed pages are written to the file, works again after that.
        // Only pages written after the header count, because LiteDB doesn't repair the file if the header was not written before the failure.
        // It writes pages of a transaction in no particular order, so that can happen with any change of the library.
        private class FailingDisk : StorageFile, IDiskService
        {
            private bool headerWritten;
            public int PagesUntilFailure { get; set; } = -1;
            public int ReadsUntilFailure { get; set; } = -1;
            public bool FailJournal { get; set; }
            public int Transactions { get; private set; }
            public int WritesAfterFailure { get; private set; }
            public bool Failed { get; private set; }

            public FailingDisk(string path) : base(path)
            {
            }

            public override byte[] ReadPage(uint pageID)
            {
                if (ReadsUntilFailure >= 0 && ReadsUntilFailure-- == 0)
                {
                    Failed = true;
                    throw new IOException("Disk is not available.");
                }

                return base.ReadPage(pageID);
            }

            public override void WritePage(uint pageID, byte[] buffer)
            {
                WritesAfterFailure += Failed ? 1 : 0;
                if (!Failed && headerWritten && PagesUntilFailure-- == 0)
                {
                    Failed = true;
                    throw new IOException("Disk is not available.");
                }

                base.WritePage(pageID, buffer);
                headerWritten = headerWritten || pageID == 0;
            }

            // Journal is the first thing that is written, this is where it ends if the disk is full.
            public new void WriteJournal(ICollection<byte[]> pages, uint lastPageID)
            {
                headerWritten = false;
                if (FailJournal)
                {
                    throw new IOException("There is not enough space on the disk.");
                }

                Transactions++;
                base.WriteJournal(pages, lastPageID);
            }
        }

        // Opens file of a collection again, this time with a disk that can fail.
        private static FailingDisk UseFailingDisk<T>(ItemCollection<T> collection, string file) where T : DatabaseObject
        {
            FieldInfo getField(string name) => typeof(ItemCollection<T>).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            var cacheSize = (int)typeof(LiteEngine).GetField("_cacheSize", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(collection.liteDb.Engine);
            collection.liteDb.Dispose();
            var disk = new FailingDisk(file);
            var db = new LiteDatabase(disk, (BsonMapper)getField("mapper").GetValue(collection), null, null, cacheSize, null);
            getField("storageFile").SetValue(collection, disk);
            getField("<liteDb>k__BackingField").SetValue(collection, db);
            getField("liteCollection").SetValue(collection, db.GetCollection<T>());
            return disk;
        }

        public class ItemWithProblem : DatabaseObject
        {
            private string data;
            public static Guid ProblemId { get; set; }

            public string Data
            {
                get => Id == ProblemId && data == "bad" ? throw new Exception("Can't be stored.") : data;
                set => data = value;
            }

            public override void CopyDiffTo(object target)
            {
                base.CopyDiffTo(target);
                ((ItemWithProblem)target).Data = Data;
            }
        }

        private static List<T> GetStored<T>(string path) where T : DatabaseObject
        {
            using (var col = new ItemCollection<T>(path, null))
            {
                return col.ToList();
            }
        }

        private static void CreateLibrary(string path, int gameCount)
        {
            using (var db = new GameDatabase(path))
            {
                db.OpenDatabase();
                var genre = db.Genres.Add("Genre");
                db.Games.Add(Enumerable.Range(0, gameCount).Select(a => new Game($"Game {a}") { GenreIds = new List<Guid> { genre.Id } }));
            }
        }

        [Test]
        public void BulkChangesAreStoredTest()
        {
            using (var temp = TempDirectory.Create())
            {
                var path = Path.Combine(temp.TempPath, "db");
                var items = Enumerable.Range(0, 450).Select(a => new Genre($"Genre {a}")).ToList();
                using (var col = new ItemCollection<Genre>(path, null))
                {
                    col.Add(items);
                    var updates = new List<ItemUpdateEvent<Genre>>();
                    var updateEvents = 0;
                    col.ItemUpdated += (_, args) =>
                    {
                        updateEvents++;
                        updates.AddRange(args.UpdatedItems);
                    };

                    items.ForEach(a => a.Name += " changed");
                    col.Update(items);
                    Assert.AreEqual(1, updateEvents);
                    Assert.AreEqual(450, updates.Count);
                    for (var i = 0; i < items.Count; i++)
                    {
                        Assert.AreEqual($"Genre {i}", updates[i].OldData.Name);
                        Assert.AreSame(items[i], updates[i].NewData);
                    }

                    col.Update(new List<Genre>());
                    Assert.AreEqual(1, updateEvents);
                    col.Remove(items.Take(230));
                    Assert.AreEqual(220, col.Count);
                }

                CollectionAssert.AreEquivalent(items.Skip(230).Select(a => a.Name), GetStored<Genre>(path).Select(a => a.Name));
            }
        }

        [Test]
        public void SameItemTwiceInOneUpdateTest()
        {
            using (var temp = TempDirectory.Create())
            using (var col = new ItemCollection<Genre>(Path.Combine(temp.TempPath, "db"), null))
            {
                var item = new Genre("original");
                col.Add(item);
                var updates = new List<ItemUpdateEvent<Genre>>();
                col.ItemUpdated += (_, args) => updates.AddRange(args.UpdatedItems);
                col.Update(new List<Genre> { new Genre("first") { Id = item.Id }, new Genre("second") { Id = item.Id } });
                CollectionAssert.AreEqual(new[] { "original", "first" }, updates.Select(a => a.OldData.Name));
                Assert.AreEqual("second", item.Name);
            }
        }

        [Test]
        public void InvalidBulkChangesTest()
        {
            using (var temp = TempDirectory.Create())
            {
                var path = Path.Combine(temp.TempPath, "db");
                using (var col = new ItemCollection<Genre>(path, null))
                {
                    var item = new Genre("existing");
                    col.Add(item);
                    Assert.Throws<Exception>(() => col.Add(new List<Genre> { item, new Genre("new") }));
                    Assert.Throws<Exception>(() => col.Update(new List<Genre> { new Genre("unknown") }));
                    Assert.Throws<Exception>(() => col.Update(new Genre("unknown")));
                    Assert.Throws<Exception>(() => col.Remove(new List<Genre> { new Genre("unknown"), item }));
                    CollectionAssert.AreEqual(new[] { "existing" }, col.Select(a => a.Name));
                }

                CollectionAssert.AreEqual(new[] { "existing" }, GetStored<Genre>(path).Select(a => a.Name));
            }
        }

        // Libraries were lost with bigger transactions, see comment for ItemCollection.WriteStorage.
        [Test]
        public void EveryItemHasOwnTransactionTest()
        {
            using (var temp = TempDirectory.Create())
            {
                var path = Path.Combine(temp.TempPath, "db");
                using (var col = new ItemCollection<Genre>(path, null))
                {
                    var disk = UseFailingDisk(col, path + ".db");
                    var items = Enumerable.Range(0, 20).Select(a => new Genre($"Genre {a}")).ToList();
                    col.Add(items);
                    Assert.AreEqual(20, disk.Transactions);

                    col.Add(Enumerable.Range(20, 20).Select(a => $"Genre {a}").ToList()).ToList();
                    Assert.AreEqual(40, disk.Transactions);

                    col.Update(items.Select(a => new Genre("changed") { Id = a.Id }).ToList());
                    Assert.AreEqual(60, disk.Transactions);

                    col.Remove(items);
                    Assert.AreEqual(80, disk.Transactions);
                }
            }
        }

        [Test]
        public void FailedAddTest()
        {
            using (var temp = TempDirectory.Create())
            {
                var path = Path.Combine(temp.TempPath, "db");
                List<string> loaded;
                using (var col = new ItemCollection<ItemWithProblem>(path, null))
                {
                    var items = Enumerable.Range(0, 250).Select(a => new ItemWithProblem { Name = a.ToString(), Data = "bad" }).ToList();
                    ItemWithProblem.ProblemId = items[230].Id;
                    try
                    {
                        Assert.Catch(() => col.Add(items));
                    }
                    finally
                    {
                        ItemWithProblem.ProblemId = Guid.Empty;
                    }

                    loaded = col.Select(a => a.Name).ToList();
                    Assert.IsTrue(loaded.Count < 231);
                    // This is what the next import does
                    var missing = items.Where(a => col[a.Id] == null).Select(a => new ItemWithProblem { Name = a.Name, Data = "good" }).ToList();
                    col.Add(missing);
                    loaded.AddRange(missing.Select(a => a.Name));
                }

                CollectionAssert.AreEquivalent(Enumerable.Range(0, 250).Select(a => a.ToString()), loaded);
                CollectionAssert.AreEquivalent(loaded, GetStored<ItemWithProblem>(path).Select(a => a.Name));
            }
        }

        // Pages become empty when descriptions get shorter. LiteDB is not able to bring those back, so the game that is being saved
        // can be lost, but it must not affect any other.
        [Test]
        public void DiskFailureDoesntDamageLibraryTest([Values] bool shorterDescription, [Values(0, 1, 5, 20, 60, 150)] int pagesUntilFailure)
        {
            using (var temp = TempDirectory.Create())
            {
                var random = new Random(pagesUntilFailure);
                var games = Enumerable.Range(0, 400).Select(a => new Game($"Game {a}") { Notes = "old", Description = new string('a', random.Next(200, 6000)) }).ToList();
                var descriptions = games.ToDictionary(a => a.Id, a => a.Description);
                using (var db = new GameDatabase(temp.TempPath))
                {
                    db.OpenDatabase();
                    db.Games.Add(games);
                    var disk = UseFailingDisk((GamesCollection)db.Games, Path.Combine(temp.TempPath, "games.db"));
                    disk.PagesUntilFailure = pagesUntilFailure;
                    var toUpdate = games.Where((_, i) => i % 2 == 0).ToList();
                    foreach (var game in toUpdate)
                    {
                        game.Notes = "new";
                        game.Description = shorterDescription ? null : game.Description + new string('b', 700);
                    }

                    Assert.Throws<IOException>(() => db.Games.Update(toUpdate));
                    Assert.IsTrue(disk.Failed);

                    // Disk works again, but the file has to be repaired first. Original error is needed to recognize the issue.
                    var actions = new Action[]
                    {
                        () => db.Games.Update(games[0]),
                        () => db.Games.Update(toUpdate),
                        () => db.Games.Add(new Game("new")),
                        () => db.Games.Add(new List<Game> { new Game("new") }),
                        () => db.Games.Remove(games[1].Id),
                        () => db.Games.Remove(new List<Game> { games[2], games[3] })
                    };

                    foreach (var action in actions)
                    {
                        var error = Assert.Throws<IOException>(() => action());
                        StringAssert.Contains(nameof(LiteDB), error.StackTrace);
                    }

                    Assert.AreEqual(0, disk.WritesAfterFailure);
                    Assert.AreEqual(400, db.Games.Count);
                }

                using (var db = new GameDatabase(temp.TempPath))
                {
                    db.OpenDatabase();
                    var missing = games.Where(a => db.Games[a.Id] == null).ToList();
                    Assert.LessOrEqual(missing.Count, shorterDescription ? 1 : 0);
                    // Everything before the failure is saved and nothing after it.
                    var saved = games.Where((_, i) => i % 2 == 0).Except(missing).Select(a => db.Games[a.Id].Notes).ToList();
                    CollectionAssert.AreEqual(saved.OrderBy(a => a == "new" ? 0 : 1), saved);
                    CollectionAssert.Contains(saved, "old");
                    foreach (var game in db.Games)
                    {
                        var original = games.First(a => a.Id == game.Id);
                        Assert.AreEqual(game.Notes == "new" ? original.Description : descriptions[game.Id], game.Description);
                    }

                    db.Games.Update(db.Games.First());
                    Assert.AreEqual(games.Count - missing.Count, db.Games.Count);
                }
            }
        }

        // Kept items are in the middle of the index and the first page of it is empty. Everything would be lost if the pages
        // on both sides were emptied in one transaction, because LiteDB is not able to restore them.
        [Test]
        public void InterruptedRemovalKeepsOtherItemsTest([Values(0, 5, 20, 50, 80)] int pagesUntilFailure)
        {
            List<ItemWithProblem> create(int count, int firstId)
            {
                return Enumerable.Range(firstId, count).
                    Select(a => new ItemWithProblem { Id = new Guid(a, 0, 0, new byte[8]), Name = a.ToString(), Data = new string('a', 500) }).
                    ToList();
            }

            using (var temp = TempDirectory.Create())
            {
                var path = Path.Combine(temp.TempPath, "db");
                var first = create(60, 1000);
                var low = create(60, 1);
                var kept = create(100, 2000);
                var high = create(60, 3000);
                using (var col = new ItemCollection<ItemWithProblem>(path, null))
                {
                    col.Add(first);
                    col.Add(low);
                    col.Add(kept);
                    col.Add(high);
                    first.ForEach(a => col.Remove(a));

                    var disk = UseFailingDisk(col, path + ".db");
                    disk.PagesUntilFailure = pagesUntilFailure;
                    Assert.Throws<IOException>(() => col.Remove(low.Concat(high)));
                    Assert.IsTrue(disk.Failed);
                }

                CollectionAssert.IsSubsetOf(kept.Select(a => a.Id), GetStored<ItemWithProblem>(path).Select(a => a.Id));
            }
        }

        // LiteDB changes pages in its cache first. Those must not be saved with the next item if the change was not finished.
        [Test]
        public void FailedReadDoesntDamageOtherItemsTest()
        {
            using (var temp = TempDirectory.Create())
            {
                var original = Path.Combine(temp.TempPath, "original");
                var items = Enumerable.Range(0, 60).Select(a => new ItemWithProblem { Name = a.ToString(), Data = new string('a', 300 + a * 150) }).ToList();
                using (var col = new ItemCollection<ItemWithProblem>(original, null))
                {
                    col.Add(items);
                    // Leaves unused pages in the file, those are read again when some item gets longer.
                    col.Remove(items.Where((_, i) => i % 3 == 0));
                }

                items.RemoveAll(a => int.Parse(a.Name) % 3 == 0);
                var failures = 0;
                for (int i = 0; i < 80; i++)
                {
                    var path = Path.Combine(temp.TempPath, i.ToString());
                    File.Copy(original + ".db", path + ".db");
                    var saved = new HashSet<Guid>();
                    using (var col = new ItemCollection<ItemWithProblem>(path, null))
                    {
                        var disk = UseFailingDisk(col, path + ".db");
                        disk.ReadsUntilFailure = i;
                        foreach (var item in items.Take(12))
                        {
                            try
                            {
                                col.Update(new ItemWithProblem { Id = item.Id, Name = item.Name, Data = item.Data + new string('b', 9000) });
                                saved.Add(item.Id);
                            }
                            catch (IOException)
                            {
                                failures++;
                            }
                        }

                        Assert.IsTrue(disk.Failed);
                    }

                    Assert.GreaterOrEqual(saved.Count, 11, $"read {i}");
                    var stored = GetStored<ItemWithProblem>(path).ToDictionary(a => a.Id, a => a.Data);
                    CollectionAssert.AreEquivalent(items.Select(a => a.Id), stored.Keys, $"read {i}");
                    foreach (var item in items)
                    {
                        Assert.AreEqual(item.Data + (saved.Contains(item.Id) ? new string('b', 9000) : null), stored[item.Id], $"read {i}");
                    }
                }

                Assert.Greater(failures, 20);
            }
        }

        // File can't be made shorter while another program has it mapped to memory, but the change is already saved at that time.
        [Test]
        public void ChangesAreSavedWhenJournalCantBeRemovedTest()
        {
            using (var temp = TempDirectory.Create())
            {
                var path = Path.Combine(temp.TempPath, "db");
                var items = Enumerable.Range(0, 50).Select(a => new Genre($"Genre {a}")).ToList();
                using (var col = new ItemCollection<Genre>(path, null))
                {
                    col.Add(items);
                    var file = typeof(ItemCollection<Genre>).GetField("storageFile", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(col);
                    var stream = (FileStream)typeof(FileDiskService).GetField("_stream", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(file);
                    var length = stream.Length;
                    using (var map = MemoryMappedFile.CreateFromFile(stream, null, 0, MemoryMappedFileAccess.Read, null, HandleInheritability.None, true))
                    using (map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read))
                    {
                        col.Update(new Genre("changed") { Id = items[0].Id });
                        Assert.Greater(stream.Length, length);
                        col.Add(new List<Genre> { new Genre("new"), new Genre("new") });
                        Assert.Greater(stream.Length, length);
                    }

                    col.Update(new Genre("changed") { Id = items[1].Id });
                    Assert.AreEqual(52, col.Count);
                }

                var stored = GetStored<Genre>(path).Select(a => a.Name).ToList();
                CollectionAssert.AreEquivalent(items.Select(a => a.Name).Concat(new[] { "new", "new" }), stored);
                Assert.AreEqual(2, stored.Count(a => a == "changed"));
            }
        }

        // File is not touched if the journal can't be written, so there's no reason to refuse changes after there's a space on the disk again.
        [Test]
        public void ChangesAreSavedAfterFullDiskTest()
        {
            using (var temp = TempDirectory.Create())
            {
                var path = Path.Combine(temp.TempPath, "db");
                var items = Enumerable.Range(0, 50).Select(a => new Genre($"Genre {a}")).ToList();
                using (var col = new ItemCollection<Genre>(path, null))
                {
                    col.Add(items);
                    var disk = UseFailingDisk(col, path + ".db");
                    disk.FailJournal = true;
                    Assert.Throws<IOException>(() => col.Update(new Genre("changed") { Id = items[0].Id }));
                    Assert.Throws<IOException>(() => col.Update(items.Select(a => new Genre("changed") { Id = a.Id }).ToList()));
                    Assert.Throws<IOException>(() => col.Add(new List<Genre> { new Genre("new") }));
                    Assert.Throws<IOException>(() => col.Remove(items));
                    CollectionAssert.AreEquivalent(Enumerable.Range(0, 50).Select(a => $"Genre {a}"), col.Select(a => a.Name));

                    disk.FailJournal = false;
                    col.Update(items.Take(10).Select(a => new Genre("changed") { Id = a.Id }).ToList());
                    col.Add(new Genre("new"));
                    col.Remove(items.Skip(40));
                    Assert.AreEqual(41, col.Count);
                }

                var stored = GetStored<Genre>(path).Select(a => a.Name).ToList();
                CollectionAssert.AreEquivalent(items.Take(40).Select(a => a.Name).Concat(new[] { "new" }), stored);
                Assert.AreEqual(10, stored.Count(a => a == "changed"));
            }
        }

        [Test]
        public void PicturesAreRemovedAfterSuccessfulChangeTest([Values] bool bulk, [Values] bool remove)
        {
            using (var temp = TempDirectory.Create())
            using (var db = new GameDatabase(temp.TempPath))
            {
                db.OpenDatabase();
                var source = Path.Combine(temp.TempPath, "source.png");
                File.WriteAllText(source, "test");
                var games = Enumerable.Range(0, 5).Select(a => new Game($"Game {a}")).ToList();
                foreach (var game in games)
                {
                    game.CoverImage = db.AddFile(source, game.Id, true, CancellationToken.None);
                    game.Icon = db.AddFile(source, game.Id, true, CancellationToken.None);
                    game.BackgroundImage = db.AddFile(source, game.Id, true, CancellationToken.None);
                }

                db.Games.Add(games);
                void change()
                {
                    if (remove)
                    {
                        if (bulk)
                        {
                            db.Games.Remove(games.ToList());
                        }
                        else
                        {
                            db.Games.Remove(games[0]);
                        }
                    }
                    else
                    {
                        var changed = games.Select(a => a.GetClone()).ToList();
                        changed.ForEach(a => a.CoverImage = null);
                        if (bulk)
                        {
                            db.Games.Update(changed);
                        }
                        else
                        {
                            db.Games.Update(changed[0]);
                        }
                    }
                }

                var covers = games.Select(a => db.GetFullFilePath(a.CoverImage)).ToList();
                var icons = games.Select(a => db.GetFullFilePath(a.Icon)).ToList();
                var disk = UseFailingDisk((GamesCollection)db.Games, Path.Combine(temp.TempPath, "games.db"));
                disk.FailJournal = true;
                Assert.Throws<IOException>(change);
                Assert.IsTrue(covers.Concat(icons).All(File.Exists));
                Assert.IsTrue(games.All(a => !a.CoverImage.IsNullOrEmpty()));

                disk.FailJournal = false;
                change();
                Assert.AreEqual(bulk ? 0 : 4, covers.Count(File.Exists));
                Assert.AreEqual(remove ? (bulk ? 0 : 4) : 5, icons.Count(File.Exists));
            }
        }

        [Test]
        public void MalformedPictureAddressTest([Values] bool bulk, [Values] bool remove)
        {
            const string address = "http://";
            using (var temp = TempDirectory.Create())
            using (var db = new GameDatabase(temp.TempPath))
            {
                db.OpenDatabase();
                var source = Path.Combine(temp.TempPath, "source.png");
                File.WriteAllText(source, "test");
                var games = Enumerable.Range(0, 2).Select(a => new Game($"Game {a}")).ToList();
                games[0].Icon = address;
                games[0].CoverImage = address;
                games[1].CoverImage = db.AddFile(source, games[1].Id, true, CancellationToken.None);
                var cover = db.GetFullFilePath(games[1].CoverImage);
                db.Games.Add(games);

                var changed = games.Select(a => new Game(a.Name) { Id = a.Id }).ToList();
                if (bulk)
                {
                    Assert.DoesNotThrow(() => { if (remove) { db.Games.Remove(games); } else { db.Games.Update(changed); } });
                }
                else
                {
                    changed.ForEach(a => Assert.DoesNotThrow(() => { if (remove) { db.Games.Remove(a.Id); } else { db.Games.Update(a); } }));
                }

                Assert.IsFalse(File.Exists(cover));
                Assert.AreEqual(remove ? 0 : 2, db.Games.Count);
                Assert.IsTrue(db.Games.All(a => a.Icon == null && a.CoverImage == null));
            }
        }

        [Test]
        public void RemovalWithUnknownGameChangesNothingTest()
        {
            using (var temp = TempDirectory.Create())
            {
                CreateLibrary(temp.TempPath, 3);
                using (var db = new GameDatabase(temp.TempPath))
                {
                    db.OpenDatabase();
                    Assert.Throws<Exception>(() => db.Games.Remove(db.Games.Concat(new[] { new Game("unknown") }).ToList()));
                    Assert.AreEqual(3, db.Games.Count);
                }

                using (var db = new GameDatabase(temp.TempPath))
                {
                    db.OpenDatabase();
                    Assert.AreEqual(3, db.Games.Count);
                }
            }
        }

        [Test]
        public void BadItemStopsUpdateTest()
        {
            using (var temp = TempDirectory.Create())
            {
                var path = Path.Combine(temp.TempPath, "db");
                var items = Enumerable.Range(0, 10).Select(a => new ItemWithProblem { Name = a.ToString(), Data = "old" }).ToList();
                using (var col = new ItemCollection<ItemWithProblem>(path, null))
                {
                    col.Add(items);
                    ItemWithProblem.ProblemId = items[7].Id;
                    try
                    {
                        Assert.Catch(() => col.Update(items.Select(a => new ItemWithProblem { Id = a.Id, Name = a.Name, Data = a == items[7] ? "bad" : "new" }).ToList()));
                    }
                    finally
                    {
                        ItemWithProblem.ProblemId = Guid.Empty;
                    }

                    // Loaded items have to match the stored ones.
                    CollectionAssert.AreEqual(items.Select((_, i) => i < 7 ? "new" : "old"), items.Select(a => a.Data));

                    // Failed transaction must not affect later changes.
                    items[9].Data = "newest";
                    col.Update(items[9]);
                }

                var stored = GetStored<ItemWithProblem>(path).ToDictionary(a => a.Name, a => a.Data);
                Assert.AreEqual(10, stored.Count);
                Assert.IsTrue(Enumerable.Range(0, 9).All(a => stored[a.ToString()] == (a < 7 ? "new" : "old")));
                Assert.AreEqual("newest", stored["9"]);
            }
        }

        [Test]
        public void PreloadTest()
        {
            using (var temp = TempDirectory.Create())
            {
                CreateLibrary(temp.TempPath, 300);
                using (var db = GameDatabase.CreateAndPreload(temp.TempPath))
                {
                    var opened = 0;
                    db.DatabaseOpened += (_, __) => opened++;
                    WaitForPreload(db);
                    Assert.IsFalse(db.IsOpen);
                    Assert.AreEqual(0, db.Games.Count);
                    Assert.AreEqual(0, db.Genres.Count);
                    Assert.AreEqual(0, db.UsedGenres.Count);

                    db.SetDatabasePath(temp.TempPath);
                    db.OpenDatabase();
                    Assert.AreEqual(1, opened);
                    Assert.AreEqual(300, db.Games.Count);
                    Assert.AreEqual(1, db.UsedGenres.Count);

                    var game = db.Games.First();
                    game.Name = "changed";
                    db.Games.Update(game);
                    db.Games.Add(new Game("added"));
                }

                using (var db = new GameDatabase(temp.TempPath))
                {
                    db.OpenDatabase();
                    Assert.AreEqual(301, db.Games.Count);
                    Assert.AreEqual(1, db.Games.Count(a => a.Name == "changed"));
                    Assert.AreEqual(1, db.Games.Count(a => a.Name == "added"));
                }
            }
        }

        [Test]
        public void PreloadOfNewLibraryTest()
        {
            using (var temp = TempDirectory.Create())
            {
                var path = Path.Combine(temp.TempPath, "library");
                using (var db = GameDatabase.CreateAndPreload(path))
                {
                    WaitForPreload(db);
                    DirectoryAssert.DoesNotExist(path);
                    db.OpenDatabase();
                    Assert.IsTrue(db.Platforms.Count > 0);
                }
            }
        }

        [Test]
        public void PreloadIsNotUsedForOtherPathTest()
        {
            using (var temp = TempDirectory.Create())
            {
                var original = Path.Combine(temp.TempPath, "original");
                var other = Path.Combine(temp.TempPath, "other");
                CreateLibrary(original, 5);
                CreateLibrary(other, 7);
                using (var db = GameDatabase.CreateAndPreload(original))
                {
                    db.SetDatabasePath(other);
                    db.OpenDatabase();
                    Assert.AreEqual(7, db.Games.Count);

                    // Files of the original library must not stay locked.
                    Directory.Delete(original, true);
                }
            }
        }

        [Test]
        public void UnusedPreloadReleasesFilesTest()
        {
            using (var temp = TempDirectory.Create())
            {
                CreateLibrary(temp.TempPath, 5);
                GameDatabase.CreateAndPreload(temp.TempPath).Dispose();
                using (var db = new GameDatabase(temp.TempPath))
                {
                    db.OpenDatabase();
                    Assert.AreEqual(5, db.Games.Count);
                }
            }
        }

        [Test]
        public void PreloadDoesntTouchDamagedFilesTest()
        {
            using (var temp = TempDirectory.Create())
            {
                CreateLibrary(temp.TempPath, 300);
                var gamesFile = Path.Combine(temp.TempPath, "games.db");
                var data = File.ReadAllBytes(gamesFile);
                // Damage content of some data pages, but not the header.
                for (var i = data.Length / 2; i < data.Length / 2 + 20000; i++)
                {
                    data[i] = 0xFF;
                }

                File.WriteAllBytes(gamesFile, data);
                using (var db = GameDatabase.CreateAndPreload(temp.TempPath))
                {
                    WaitForPreload(db);
                    CollectionAssert.AreEqual(data, File.ReadAllBytes(gamesFile));
                    FileAssert.DoesNotExist(gamesFile + ".backup");

                    // Repair is still done by regular opening.
                    db.OpenDatabase();
                    Assert.IsTrue(db.IsOpen);
                    Assert.AreEqual(1, db.Genres.Count);
                }
            }
        }

        private static void WaitForPreload(GameDatabase db)
        {
            var task = (Task)typeof(GameDatabase).
                GetField("preloadTask", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).
                GetValue(db);
            Assert.IsTrue(task.Wait(20000));
        }

        private static Mock<LibraryPlugin> CreateLibraryPlugin(Func<IEnumerable<GameMetadata>> getGames)
        {
            var plugin = new Mock<LibraryPlugin>(MockBehavior.Loose, null);
            plugin.Setup(a => a.Id).Returns(Guid.NewGuid());
            plugin.Setup(a => a.GetGames(It.IsAny<LibraryGetGamesArgs>())).Returns(getGames);
            return plugin;
        }

        [Test]
        public void ImportedGamesAreCompleteWhenAddedTest()
        {
            var plugin = CreateLibraryPlugin(() => new List<GameMetadata>
            {
                new GameMetadata { GameId = "1", Name = "not played" },
                new GameMetadata { GameId = "2", Name = "played", Playtime = 10 },
                new GameMetadata { GameId = "2", Name = "played again", Playtime = 10 },
                new GameMetadata { GameId = null, Name = "no id" },
                new GameMetadata { GameId = null, Name = "no id again" }
            });

            using (var temp = TempDirectory.Create())
            using (var db = new GameDatabase(temp.TempPath))
            {
                db.OpenDatabase();
                var added = new List<Game>();
                var updates = 0;
                db.Games.ItemCollectionChanged += (_, args) => added.AddRange(args.AddedItems);
                db.Games.ItemUpdated += (_, args) => updates++;
                var imported = db.ImportGames(plugin.Object, CancellationToken.None, PlaytimeImportMode.Always);

                var statuses = db.GetCompletionStatusSettings();
                CollectionAssert.AreEqual(new[] { "not played", "played", "no id" }, imported.Select(a => a.Name));
                CollectionAssert.AreEqual(imported, added);
                Assert.AreEqual(0, updates);
                CollectionAssert.AreEqual(new[] { statuses.DefaultStatus, statuses.PlayedStatus, statuses.DefaultStatus }, imported.Select(a => a.CompletionStatusId));
                Assert.AreNotEqual(Guid.Empty, statuses.DefaultStatus);

                Assert.AreEqual(0, db.ImportGames(plugin.Object, CancellationToken.None, PlaytimeImportMode.Always).Count);
                Assert.AreEqual(3, db.Games.Count);
            }
        }

        [Test]
        public void GamesReturnedBeforeLibraryFailsAreImportedTest()
        {
            IEnumerable<GameMetadata> getGames()
            {
                yield return new GameMetadata { GameId = "1", Name = "first" };
                throw new InvalidOperationException("Library failed.");
            }

            using (var temp = TempDirectory.Create())
            using (var db = new GameDatabase(temp.TempPath))
            {
                db.OpenDatabase();
                Assert.Throws<InvalidOperationException>(() =>
                    db.ImportGames(CreateLibraryPlugin(getGames).Object, CancellationToken.None, PlaytimeImportMode.Always));
                CollectionAssert.AreEqual(new[] { "first" }, db.Games.Select(a => a.Name));
            }
        }

        [Test]
        public void ChangesDuringLibraryDownloadAreNotDelayedTest()
        {
            using (var temp = TempDirectory.Create())
            using (var db = new GameDatabase(temp.TempPath))
            {
                db.OpenDatabase();
                var game = new Game("existing");
                db.Games.Add(game);
                var updates = 0;
                db.Games.ItemUpdated += (_, __) => updates++;
                var updatesDuringDownload = 0;
                db.ImportGames(CreateLibraryPlugin(() =>
                {
                    db.Games.Update(game);
                    updatesDuringDownload = updates;
                    return null;
                }).Object, CancellationToken.None, PlaytimeImportMode.Always);
                Assert.AreEqual(1, updatesDuringDownload);
            }
        }
    }
}
