using NUnit.Framework;
using Playnite.Common;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace Playnite.Tests
{
    [TestFixture]
    public class ProcessMonitorTests
    {
        private static Process StartProcess(string path)
        {
            // Waits for input that never comes.
            return Process.Start(new ProcessStartInfo(path, "/k")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true
            });
        }

        private static void Stop(Process process, string path = null)
        {
            process.Kill();
            process.WaitForExit(5000);
            process.Dispose();
            // The file can stay locked for a moment after the process ends.
            if (path != null)
            {
                SpinWait.SpinUntil(() =>
                {
                    try
                    {
                        File.Delete(path);
                        return true;
                    }
                    catch (UnauthorizedAccessException)
                    {
                        Thread.Sleep(20);
                        return false;
                    }
                }, 5000);
            }
        }

        private static string CopyExecutable(string directory, string name)
        {
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, name);
            File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), path);
            return path;
        }

        private static void TestMonitor(string directory, Func<int> getProcess)
        {
            Assert.AreEqual(0, getProcess());
            var launcherPath = CopyExecutable(directory, "playniteTestLauncher.exe");
            var launcher = StartProcess(launcherPath);
            var gamePath = CopyExecutable(Path.Combine(directory, "bin"), "playniteTestGame.exe");
            Process game = null;
            try
            {
                Assert.AreEqual(launcher.Id, getProcess());
                Assert.AreEqual(launcher.Id, getProcess());

                // Launcher starts the game and exits
                game = StartProcess(gamePath);
                Assert.AreEqual(launcher.Id, getProcess());
                Stop(launcher);
                launcher = null;
                Assert.AreEqual(game.Id, getProcess());
                Assert.AreEqual(game.Id, getProcess());
                Stop(game);
                game = null;
                Assert.AreEqual(0, getProcess());

                // Restart
                game = StartProcess(gamePath);
                Assert.AreEqual(game.Id, getProcess());
            }
            finally
            {
                if (launcher != null)
                {
                    Stop(launcher, launcherPath);
                }

                if (game != null)
                {
                    Stop(game, gamePath);
                }
            }
        }

        [Test]
        public void MonitorDirectoryTest()
        {
            using (var temp = TempDirectory.Create())
            {
                var directory = Path.Combine(temp.TempPath, "game");
                Directory.CreateDirectory(directory);
                // Process from similarly named directory is not a part of the game
                var otherPath = CopyExecutable(Path.Combine(temp.TempPath, "game 2"), "playniteTestOther.exe");
                var other = StartProcess(otherPath);
                try
                {
                    var monitor = new MonitorDirectory(directory);
                    Assert.IsTrue(monitor.IsTrackable());
                    TestMonitor(directory, monitor.IsProcessRunning);
                }
                finally
                {
                    Stop(other, otherPath);
                }
            }
        }

        [Test]
        public void MonitorProcessNameTest()
        {
            using (var temp = TempDirectory.Create())
            {
                var monitor = new MonitorProcessName("playniteTestNamed");
                Assert.AreEqual(0, monitor.IsProcessRunning());
                var path = CopyExecutable(temp.TempPath, "playniteTestNamed.exe");
                for (var i = 0; i < 2; i++)
                {
                    var process = StartProcess(path);
                    try
                    {
                        Assert.AreEqual(process.Id, monitor.IsProcessRunning());
                        Assert.AreEqual(process.Id, monitor.IsProcessRunning());
                    }
                    finally
                    {
                        Stop(process, i == 1 ? path : null);
                    }

                    Assert.AreEqual(0, monitor.IsProcessRunning());
                }
            }
        }

        [Test]
        public void ReusedProcessIdTest()
        {
            var monitor = new MonitorLastProcess();
            using (var current = Process.GetCurrentProcess())
            {
                Assert.AreEqual(current.Id, monitor.Find(a => a.Id == current.Id));
                // The process is running, but doesn't meet the condition anymore
                Assert.AreEqual(0, monitor.Find(a => false));
                Assert.AreEqual(current.Id, monitor.Find(a => a.Id == current.Id));
            }

            // Known process is found without going through the other ones
            var checks = 0;
            monitor.Find(a => { checks++; return true; });
            Assert.AreEqual(1, checks);
        }
    }
}
