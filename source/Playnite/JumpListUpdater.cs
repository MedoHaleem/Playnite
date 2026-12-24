using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Shell;

namespace Playnite
{
    /// <summary>
    /// Applies taskbar jump list in background, because Windows takes more than 100 ms to process it.
    /// </summary>
    public class JumpListUpdater
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private readonly object stateLock = new object();
        // Held while Windows processes the list, must not be used by a thread that calls the update.
        private readonly object applyLock = new object();
        private readonly Action<List<JumpTask>> applyAction;
        private string lastItemsKey;
        private int lastUpdateId;

        public JumpListUpdater() : this(ApplyJumpList)
        {
        }

        internal JumpListUpdater(Action<List<JumpTask>> applyAction)
        {
            this.applyAction = applyAction;
        }

        private static void ApplyJumpList(List<JumpTask> items)
        {
            new JumpList(items, false, false).Apply();
        }

        private static string GetItemsKey(List<JumpTask> items)
        {
            return string.Join("\n", items.Select(a =>
                string.Join("\t", a.Title, a.Arguments, a.Description, a.CustomCategory, a.ApplicationPath, a.IconResourcePath)));
        }

        public void Update(List<JumpTask> items)
        {
            int updateId;
            var itemsKey = GetItemsKey(items);
            lock (stateLock)
            {
                if (itemsKey == lastItemsKey)
                {
                    return;
                }

                lastItemsKey = itemsKey;
                updateId = ++lastUpdateId;
            }

            // Windows requires single threaded apartment for this.
            var thread = new Thread(() =>
            {
                lock (applyLock)
                {
                    lock (stateLock)
                    {
                        // There's already a newer list waiting to be applied.
                        if (updateId != lastUpdateId)
                        {
                            return;
                        }
                    }

                    try
                    {
                        applyAction(items);
                    }
                    catch (Exception e)
                    {
                        logger.Error(e, "Failed to set jump list data.");
                        lock (stateLock)
                        {
                            // Try again with the next update, even if the list is the same.
                            if (updateId == lastUpdateId)
                            {
                                lastItemsKey = null;
                            }
                        }
                    }
                }
            })
            {
                IsBackground = true,
                Name = nameof(JumpListUpdater)
            };

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
    }
}
