using NLog.Config;
using NUnit.Framework;
using Playnite.Common;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace Playnite.Tests
{
    [TestFixture]
    public class LoggingTests
    {
        private static NLog.LogFactory CreateFactory(string directory, int? openFileTimeout = null)
        {
            var config = new LoggingConfiguration();
            var target = PlayniteSettings.CreateLogFileTarget(directory, "test");
            Assert.IsTrue(target.OpenFileCacheTimeout > 0);
            target.OpenFileCacheTimeout = openFileTimeout ?? target.OpenFileCacheTimeout;
            config.LoggingRules.Add(new LoggingRule("*", NLog.LogLevel.Trace, target));
            return new NLog.LogFactory(config);
        }

        private static string ReadLog(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream))
            {
                return reader.ReadToEnd();
            }
        }

        [Test]
        public void MessagesFromMoreProcessesAreWrittenImmediatelyTest()
        {
            using (var temp = TempDirectory.Create())
            {
                var file = Path.Combine(temp.TempPath, "test.log");
                using (var first = CreateFactory(temp.TempPath))
                using (var second = CreateFactory(temp.TempPath))
                {
                    var expected = new List<string>();
                    for (var i = 0; i < 20; i++)
                    {
                        first.GetLogger("first").Info($"message {i}");
                        second.GetLogger("second").Error(new Exception("problem"), $"message {i}");
                        expected.Add($"|INFO |first:message {i}");
                        expected.Add($"|ERROR|second:message {i}");
                        var lines = ReadLog(file).Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries);
                        CollectionAssert.AreEqual(expected, lines.Where(a => a.Contains("message")).Select(a => a.Substring(a.IndexOf('|'))));
                    }
                }
            }
        }

        [Test]
        public void LogIsArchivedWhileMoreProcessesUseItTest()
        {
            using (var temp = TempDirectory.Create())
            {
                using (var first = CreateFactory(temp.TempPath))
                using (var second = CreateFactory(temp.TempPath))
                {
                    var message = new string('a', 100000);
                    for (var i = 0; i < 60; i++)
                    {
                        first.GetLogger("first").Info($"message {i} {message}");
                        second.GetLogger("second").Info($"message {i} {message}");
                    }
                }

                var files = Directory.GetFiles(temp.TempPath).OrderBy(a => a).ToList();
                CollectionAssert.AreEqual(new[] { "test.00000.log", "test.00001.log", "test.log" }, files.Select(Path.GetFileName));
                var content = string.Concat(files.Select(ReadLog));
                for (var i = 0; i < 60; i++)
                {
                    StringAssert.Contains($"first:message {i} ", content);
                    StringAssert.Contains($"second:message {i} ", content);
                }
            }
        }

        [Test]
        public void LogContinuesAfterFileIsDeletedTest()
        {
            using (var temp = TempDirectory.Create())
            using (var factory = CreateFactory(temp.TempPath, 1))
            {
                var file = Path.Combine(temp.TempPath, "test.log");
                factory.GetLogger("test").Info("before");
                File.Delete(file);
                System.Threading.Thread.Sleep(2500);
                factory.GetLogger("test").Info("after");
                StringAssert.Contains("after", ReadLog(file));

                // Unused file is released and can be opened by programs that don't expect others to write to it.
                System.Threading.Thread.Sleep(2500);
                File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose();
            }
        }

        [Test]
        public void LogPackageContainsOpenLogTest()
        {
            using (var temp = TempDirectory.Create())
            {
                var message = Guid.NewGuid().ToString();
                // Logger from other than Playnite assembly, those are using separate file.
                Playnite.SDK.LogManager.GetLogger().Info(message);
                var package = Path.Combine(temp.TempPath, "logs.zip");
                Diagnostic.CreateLogPackage(package);
                using (var archive = ZipFile.OpenRead(package))
                using (var reader = new StreamReader(archive.GetEntry("extensions.log").Open()))
                {
                    StringAssert.Contains(message, reader.ReadToEnd());
                }
            }
        }
    }
}
