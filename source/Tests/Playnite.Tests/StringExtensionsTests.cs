using NUnit.Framework;
using Playnite.Common;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Playnite.Tests
{
    [TestFixture]
    public class StringExtensionsTests
    {
        [TestCase("Middle-earth™: Shadow of War™", "Middle-earth: Shadow of War")]
        [TestCase("Command®   & Conquer™ Red_Alert 3™ : Uprising©:_Best Game", "Command & Conquer Red Alert 3: Uprising: Best Game")]
        [TestCase("Witcher 3, The", "The Witcher 3")]
        [TestCase("Pokemon.Red.[US].[l33th4xor].Test.[22]", "Pokemon Red Test")]
        [TestCase("Pokemon.Red.[US].(l33th 4xor).Test.(22)", "Pokemon Red Test")]
        [TestCase("[PROTOTYPE]™", "[PROTOTYPE]")]
        [TestCase("(PROTOTYPE2)™", "(PROTOTYPE2)")]
        public void NormalizeGameNameTest(string input, string expectedOutput)
        {
            string output = StringExtensions.NormalizeGameName(input);
            Assert.AreEqual(expectedOutput, output);
        }

        private class UpperInvariantComparer : EqualityComparer<char>
        {
            public override bool Equals(char x, char y) => char.ToUpperInvariant(x) == char.ToUpperInvariant(y);
            public override int GetHashCode(char obj) => char.ToUpperInvariant(obj).GetHashCode();
        }

        [Test]
        public void IgnoreCaseSimilarityMatchesCaseInsensitiveComparer()
        {
            var random = new Random(1);
            var chars = "aAbBcC éÉßıİiIǅдД™-1\ud83d\ude00";
            string create(int min) => new string(Enumerable.Range(0, random.Next(min, 20)).Select(a => chars[random.Next(chars.Length)]).ToArray());
            var comparer = new UpperInvariantComparer();
            for (int i = 0; i < 20000; i++)
            {
                var a = create(0);
                var b = create(0);
                Assert.AreEqual(a.GetJaroWinklerSimilarity(b, comparer), a.GetJaroWinklerSimilarityIgnoreCase(b), $"{a} {b}");
                Assert.AreEqual(a.GetLevenshteinDistance(b, comparer), a.GetLevenshteinDistanceIgnoreCase(b), $"{a} {b}");
            }
        }

        [Test]
        public void GetPathWithoutAllExtensionsTest()
        {
            Assert.AreEqual(@"c:\test\SomeFile", StringExtensions.GetPathWithoutAllExtensions(@"c:\test\SomeFile.zip"));
            Assert.AreEqual(@"SomeFile", StringExtensions.GetPathWithoutAllExtensions(@"SomeFile.r888s.42rar.zip1"));
            Assert.AreEqual(@"SomeFile", StringExtensions.GetPathWithoutAllExtensions(@"SomeFile"));
            Assert.AreEqual(@"SomeFile", StringExtensions.GetPathWithoutAllExtensions(@"SomeFile.Test.42rar.zip1"));
            Assert.AreEqual(@"SomeFile.zip1test.aa_aa", StringExtensions.GetPathWithoutAllExtensions(@"SomeFile.zip1test.aa_aa.zip"));
            Assert.AreEqual(@"SomeFile.zip1_test", StringExtensions.GetPathWithoutAllExtensions(@"SomeFile.zip1_test"));
        }

        [Test]
        public void IsHttpUrlTest()
        {
            Assert.IsTrue(@"http://www.playnite.link".IsHttpUrl());
            Assert.IsTrue(@"https://playnite.link".IsHttpUrl());
            Assert.IsTrue(@"HTTP://WWW.PLAYNITE.LINK".IsHttpUrl());
            Assert.IsTrue(@"HTTPS://PLAYNITE.LINK".IsHttpUrl());
            Assert.IsFalse(@"ftp://www.playnite.link".IsHttpUrl());
            Assert.IsFalse(@"www.playnite.link".IsHttpUrl());
        }

        [Test]
        public void IsUriTest()
        {
            Assert.IsTrue(@"http://www.playnite.link".IsUri());
            Assert.IsFalse(@"www.playnite.link".IsUri());
            Assert.IsTrue(@"mailto:someadress@test.cz".IsUri());
            Assert.IsTrue(@"playnite://test/test".IsUri());
            Assert.IsFalse(@"testsstring".IsUri());
            Assert.IsFalse(@"c:\test\aa.txt".IsUri());
        }

        [Test]
        public void IsNullOrWhiteSpaceTest()
        {
            var multiLine = @"

   

";
            Assert.IsTrue(multiLine.IsNullOrWhiteSpace());
        }

        [Test]
        public void TrimEndStringTest()
        {
            Assert.AreEqual("Test ", "Test totrim".TrimEndString("totrim"));
            Assert.AreEqual("Test totrim", "Test totrim".TrimEndString("aaa"));
        }

        [Test]
        public void ToTileCaseTest()
        {
            Assert.AreEqual("Test Is Good", "tEst is gOOD".ToTileCase());
        }

        [Test]
        public void ContainsAnyTest()
        {
            Assert.IsTrue("test[dasd".ContainsAny(new char[] { ']', '[' }));
            Assert.IsFalse("test dasd".ContainsAny(new char[] { ']', '[' }));
        }

        [Test]
        public void GetLineCountTest()
        {
            Assert.AreEqual(0, ((string)null).GetLineCount());
            Assert.AreEqual(1, ("").GetLineCount());
            Assert.AreEqual(2, ("\n").GetLineCount());
            Assert.AreEqual(3, ("line1\nline2\nline3").GetLineCount());
        }

        [Test]
        public void EndWithDirSeparatorTest()
        {
            Assert.AreEqual(@"", "".EndWithDirSeparator());
            Assert.IsNull(((string)null).EndWithDirSeparator());
            Assert.AreEqual(@"test\", "test".EndWithDirSeparator());
            Assert.AreEqual(@"test\", @"test\".EndWithDirSeparator());
            Assert.AreEqual(@"test\", @"test\\\".EndWithDirSeparator());
            Assert.AreEqual(@"test\", @"test/".EndWithDirSeparator());
        }
    }
}
