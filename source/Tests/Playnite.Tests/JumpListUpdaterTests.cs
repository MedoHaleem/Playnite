using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Shell;

namespace Playnite.Tests
{
    [TestFixture]
    public class JumpListUpdaterTests
    {
        private static List<JumpTask> CreateItems(params string[] titles)
        {
            return titles.Select(a => new JumpTask { Title = a, ApplicationPath = "test" }).ToList();
        }

        [Test]
        public void UpdateTest()
        {
            var applied = new List<string>();
            var fail = false;
            using (var canApply = new ManualResetEventSlim(true))
            using (var isApplying = new ManualResetEventSlim(false))
            {
                var updater = new JumpListUpdater(items =>
                {
                    Assert.AreEqual(ApartmentState.STA, Thread.CurrentThread.GetApartmentState());
                    isApplying.Set();
                    canApply.Wait(10000);
                    lock (applied)
                    {
                        applied.Add(string.Join(",", items.Select(a => a.Title)));
                    }

                    if (fail)
                    {
                        throw new Exception("Test");
                    }
                });

                void waitForUpdates(params string[] expected)
                {
                    SpinWait.SpinUntil(() => { lock (applied) { return applied.Count >= expected.Length; } }, 5000);
                    Thread.Sleep(50);
                    lock (applied)
                    {
                        CollectionAssert.AreEqual(expected, applied);
                    }
                }

                updater.Update(CreateItems("1", "2"));
                waitForUpdates("1,2");
                updater.Update(CreateItems("1", "2"));
                waitForUpdates("1,2");

                // Update is not blocked by the previous one and only the last one from waiting updates is used.
                canApply.Reset();
                isApplying.Reset();
                updater.Update(CreateItems("3"));
                Assert.IsTrue(isApplying.Wait(5000));
                updater.Update(CreateItems("4"));
                updater.Update(CreateItems("5"));
                updater.Update(CreateItems("6"));
                canApply.Set();
                waitForUpdates("1,2", "3", "6");

                // Empty list has to be applied to remove existing items and failed update is repeated.
                fail = true;
                updater.Update(CreateItems());
                waitForUpdates("1,2", "3", "6", "");
                fail = false;
                updater.Update(CreateItems());
                waitForUpdates("1,2", "3", "6", "", "");
                updater.Update(CreateItems());
                waitForUpdates("1,2", "3", "6", "", "");
            }
        }
    }
}
