using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.IO;
using System.IO.Compression;
using System.Threading;
using NUnit.Framework;
using Playnite.Common;
using Playnite.Settings;
using Playnite;

namespace Playnite.Tests
{
    [TestFixture]
    public class ArchiveTests
    {
        [Test]
        public void GetArchiveFilesTest()
        {
            var files = Archive.GetArchiveFiles(Path.Combine(PlayniteTests.ResourcesPath, "TestZip.zip"));
            Assert.AreEqual(14, files.Count);
            files = Archive.GetArchiveFiles(Path.Combine(PlayniteTests.ResourcesPath, "Test7zip.7z"));
            Assert.AreEqual(14, files.Count);
        }

        [Test]
        public void GetEntryStreamTest()
        {
            var entry = Archive.GetEntryStream(Path.Combine(PlayniteTests.ResourcesPath, "TestZip.zip"), "Archive.cs");
            using (entry.Item2)
            using (entry.Item1)
            using (var reader = new StreamReader(entry.Item1))
            {
                var text = reader.ReadToEnd();
                StringAssert.StartsWith("using System", text);
            }

            entry = Archive.GetEntryStream(Path.Combine(PlayniteTests.ResourcesPath, "Test7zip.7z"), "Archive.cs");
            using (entry.Item2)
            using (entry.Item1)
            {
                Assert.AreEqual("37E74AE8", FileSystem.GetCRC32(entry.Item1));
            }
        }

        [Test]
        public void CreateEntryFromDirectoryTest()
        {
            using (var temp = TempDirectory.Create())
            {
                var source = Path.Combine(temp.TempPath, "source");
                Directory.CreateDirectory(Path.Combine(source, "sub"));
                var content = new byte[100000];
                foreach (var file in new[] { "image.JPG", "data.json", @"sub\video.mp4", @"sub\noextension" })
                {
                    File.WriteAllBytes(Path.Combine(source, file), content);
                }

                var archivePath = Path.Combine(temp.TempPath, "test.zip");
                using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
                {
                    archive.CreateEntryFromDirectory(source, "root", CancellationToken.None);
                }

                using (var archive = ZipFile.OpenRead(archivePath))
                {
                    var sizes = archive.Entries.ToDictionary(a => a.Name, a => a.CompressedLength);
                    Assert.GreaterOrEqual(sizes["image.JPG"], content.Length);
                    Assert.GreaterOrEqual(sizes["video.mp4"], content.Length);
                    Assert.Less(sizes["data.json"], 1000);
                    Assert.Less(sizes["noextension"], 1000);
                }

                var target = Path.Combine(temp.TempPath, "target");
                ZipFile.ExtractToDirectory(archivePath, target);
                foreach (var file in new[] { "image.JPG", "data.json", @"sub\video.mp4", @"sub\noextension" })
                {
                    CollectionAssert.AreEqual(content, File.ReadAllBytes(Path.Combine(target, "root", file)));
                }

                Assert.AreEqual(4, Archive.GetArchiveFiles(archivePath).Count);
            }
        }
    }
}
