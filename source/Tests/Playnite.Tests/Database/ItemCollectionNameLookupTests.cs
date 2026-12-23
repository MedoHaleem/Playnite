using NUnit.Framework;
using Playnite.Common;
using Playnite.Database;
using Playnite.SDK.Models;
using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace Playnite.Tests.Database
{
    [TestFixture]
    public class ItemCollectionNameLookupTests
    {
        private TempDirectory tempDirectory;
        private GameDatabase database;

        [SetUp]
        public void Setup()
        {
            tempDirectory = TempDirectory.Create();
            database = new TestGameDatabase(tempDirectory.TempPath);
            database.OpenDatabase();
        }

        [TearDown]
        public void Teardown()
        {
            database.Dispose();
            tempDirectory.Dispose();
        }

        private Tag Add(string name) => database.Tags.Add(new MetadataNameProperty(name));

        [Test]
        public void IgnoredCharactersMatchOriginalRegex()
        {
            var regex = new Regex(@"[\s-]");
            for (int i = char.MinValue; i <= char.MaxValue; i++)
            {
                var text = "a" + (char)i + "b";
                Assert.AreEqual(regex.Replace(text, ""), GameFieldComparer.Normalize(text), $"Character {i}");
            }

            Assert.AreEqual("", GameFieldComparer.Normalize(" - "));
            Assert.AreEqual("coop", GameFieldComparer.Normalize("-co - op "));
        }

        [Test]
        public void EquivalentNamesReuseItem()
        {
            var tag = Add("Co-op");
            Assert.AreSame(tag, Add("Co-op"));
            Assert.AreSame(tag, Add("CO OP"));
            Assert.AreSame(tag, ((ItemCollection<Tag>)database.Tags).GetOrGenerate(new MetadataNameProperty("coop")));
            Assert.AreEqual(1, database.Tags.Count);
        }

        [Test]
        public void RenamedItemIsNotFoundByOldName()
        {
            var tag = Add("Old");
            Assert.AreSame(tag, Add("Old"));
            tag.Name = "New";
            database.Tags.Update(tag);
            Assert.AreSame(tag, Add("New"));
            Assert.AreNotSame(tag, Add("Old"));
            Assert.AreEqual(2, database.Tags.Count);
        }

        [Test]
        public void RemovedItemIsNotFound()
        {
            var tag = Add("Tag");
            Assert.AreSame(tag, Add("Tag"));
            database.Tags.Remove(tag);
            var newTag = Add("Tag");
            Assert.AreNotSame(tag, newTag);
            Assert.AreSame(newTag, database.Tags.Single());
        }

        [Test]
        public void DuplicateNamesReturnSameItemAsFullSearch()
        {
            for (int i = 0; i < 50; i++)
            {
                database.Tags.Add(new Tag("Duplicate"));
                var expected = database.Tags.First(a => GameFieldComparer.StringEquals(a.Name, "duplicate"));
                Assert.AreSame(expected, Add("duplicate"));
            }
        }

        [Test]
        public void EmptyNamesAndUnsupportedCollectionsThrow()
        {
            Assert.Throws<ArgumentNullException>(() => Add(null));
            Assert.Throws<ArgumentNullException>(() => Add(string.Empty));
            Assert.Throws<NotSupportedException>(() => database.Games.Add(new MetadataNameProperty("Game")));
        }

        [Test]
        public void UnsupportedCollectionsThrowEvenIfNameExists()
        {
            database.Games.Add(new Game("Game"));
            database.Emulators.Add(new Emulator("Emulator"));
            Assert.Throws<NotSupportedException>(() => database.Games.Add(new MetadataNameProperty("Game")));
            Assert.Throws<NotSupportedException>(() => database.Emulators.Add(new MetadataNameProperty("Emulator")));
        }
    }
}
