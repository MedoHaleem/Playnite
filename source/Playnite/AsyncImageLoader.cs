using Playnite.SDK;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Playnite
{
    public static class AsyncImageLoader
    {
        public const double DefaultFastScrollVelocityThreshold = 2400.0;
        private const int FastScrollDebounceMs = 55;
        private const int FastScrollWorkerWaitMs = 60;
        private const int MaxPrefetchQueueSize = 64;
        private const long FrameApplyBudgetMs = 4;

        private static readonly ILogger logger = LogManager.GetLogger();
        private static readonly object queueLock = new object();
        private static readonly Stack<ImageRequest> visibleStack = new Stack<ImageRequest>();
        private static readonly Queue<PrefetchItem> prefetchQueue = new Queue<PrefetchItem>();
        private static readonly HashSet<string> prefetchKeys = new HashSet<string>(StringComparer.Ordinal);
        private static readonly ConcurrentDictionary<int, ImageRequest> activeRequests =
            new ConcurrentDictionary<int, ImageRequest>();
        private static readonly ConditionalWeakTable<Dispatcher, DispatcherBatchQueue> dispatcherQueues =
            new ConditionalWeakTable<Dispatcher, DispatcherBatchQueue>();
        private static readonly Timer fastScrollTimer =
            new Timer(OnFastScrollTimerElapsed, null, Timeout.Infinite, Timeout.Infinite);

        private static int nextRequestId;
        private static bool workersStarted;
        private static volatile bool isFastScrolling;

        public static double FastScrollVelocityThreshold { get; set; } = DefaultFastScrollVelocityThreshold;

        public static bool IsFastScrolling => isFastScrolling;

        internal static Func<string, bool, BitmapLoadProperties, BitmapSource> ImageResolver { get; set; } =
            ImageSourceManager.GetImage;

        internal static bool IsRequestActive(int requestId) => activeRequests.ContainsKey(requestId);

        private static bool IsDispatcherUnavailable(Dispatcher dispatcher) =>
            dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished;

        private static void DrainAbandonedQueue(DispatcherBatchQueue batchQueue)
        {
            while (batchQueue.Pending.TryDequeue(out var abandoned))
            {
                activeRequests.TryRemove(abandoned.Request.Id, out _);
            }
        }

        private sealed class ImageRequest
        {
            public readonly int Id;
            public readonly string Source;
            public readonly BitmapLoadProperties LoadProperties;
            public readonly bool Cached;
            public readonly Action<BitmapSource> OnLoaded;
            public readonly Dispatcher Dispatcher;
            private volatile bool isCancelled;

            public ImageRequest(
                int id,
                string source,
                BitmapLoadProperties loadProperties,
                bool cached,
                Action<BitmapSource> onLoaded,
                Dispatcher dispatcher)
            {
                Id = id;
                Source = source;
                LoadProperties = loadProperties;
                Cached = cached;
                OnLoaded = onLoaded;
                Dispatcher = dispatcher;
            }

            public bool IsCancelled => isCancelled;

            public void Cancel()
            {
                isCancelled = true;
            }
        }

        private readonly struct PrefetchItem
        {
            public readonly string Source;
            public readonly string CacheKey;
            public readonly BitmapLoadProperties LoadProperties;
            public readonly bool Cached;

            public PrefetchItem(string source, string cacheKey, BitmapLoadProperties loadProperties, bool cached)
            {
                Source = source;
                CacheKey = cacheKey;
                LoadProperties = loadProperties;
                Cached = cached;
            }
        }

        private readonly struct CompletedImageResult
        {
            public readonly ImageRequest Request;
            public readonly BitmapSource Bitmap;

            public CompletedImageResult(ImageRequest request, BitmapSource bitmap)
            {
                Request = request;
                Bitmap = bitmap;
            }
        }

        private sealed class DispatcherBatchQueue
        {
            public readonly ConcurrentQueue<CompletedImageResult> Pending = new ConcurrentQueue<CompletedImageResult>();
            public int Scheduled;
        }

        public static void NotifyScrollVelocity(double pixelsPerSecond)
        {
            var absVelocity = Math.Abs(pixelsPerSecond);
            var threshold = FastScrollVelocityThreshold;

            if (absVelocity >= threshold)
            {
                lock (queueLock)
                {
                    isFastScrolling = true;
                }

                fastScrollTimer.Change(FastScrollDebounceMs, Timeout.Infinite);
            }
            else if (absVelocity < threshold * 0.5 && isFastScrolling)
            {
                fastScrollTimer.Change(Timeout.Infinite, Timeout.Infinite);
                ClearFastScrolling();
            }
        }

        private static void OnFastScrollTimerElapsed(object state)
        {
            ClearFastScrolling();
        }

        private static void ClearFastScrolling()
        {
            lock (queueLock)
            {
                if (!isFastScrolling)
                {
                    return;
                }

                isFastScrolling = false;
                Monitor.PulseAll(queueLock);
            }
        }

        public static int RequestImage(
            string source,
            BitmapLoadProperties loadProperties,
            bool cached,
            Action<BitmapSource> onLoaded,
            Dispatcher dispatcher = null)
        {
            var requestId = Interlocked.Increment(ref nextRequestId);
            if (onLoaded == null)
            {
                return requestId;
            }

            var request = new ImageRequest(requestId, source, loadProperties, cached, onLoaded, dispatcher);
            activeRequests[requestId] = request;

            lock (queueLock)
            {
                EnsureWorkersStarted();
                visibleStack.Push(request);
                Monitor.Pulse(queueLock);
            }

            return requestId;
        }

        public static void CancelRequest(int requestId)
        {
            if (activeRequests.TryRemove(requestId, out var request))
            {
                request.Cancel();
            }
        }

        public static void PrefetchImage(string source, BitmapLoadProperties loadProperties, bool cached = true)
        {
            if (source.IsNullOrEmpty())
            {
                return;
            }

            if (ImageSourceManager.TryGetCachedImage(source, loadProperties, out _))
            {
                return;
            }

            var cacheKey = ImageSourceManager.BuildCacheKey(source, loadProperties);
            lock (queueLock)
            {
                EnsureWorkersStarted();
                if (prefetchKeys.Contains(cacheKey))
                {
                    return;
                }

                if (prefetchQueue.Count >= MaxPrefetchQueueSize)
                {
                    var dropped = prefetchQueue.Dequeue();
                    prefetchKeys.Remove(dropped.CacheKey);
                }

                prefetchQueue.Enqueue(new PrefetchItem(source, cacheKey, loadProperties, cached));
                prefetchKeys.Add(cacheKey);
                if (!isFastScrolling && visibleStack.Count == 0)
                {
                    Monitor.Pulse(queueLock);
                }
            }
        }

        public static void ClearPrefetchQueue()
        {
            lock (queueLock)
            {
                prefetchQueue.Clear();
                prefetchKeys.Clear();
            }
        }

        private static void EnsureWorkersStarted()
        {
            if (workersStarted)
            {
                return;
            }

            workersStarted = true;
            int workerCount = Math.Max(2, Math.Min(Environment.ProcessorCount - 1, 6));
            for (int i = 0; i < workerCount; i++)
            {
                var thread = new Thread(WorkerLoop)
                {
                    IsBackground = true,
                    Priority = ThreadPriority.BelowNormal,
                    Name = $"AsyncImageLoader-{i}"
                };
                thread.Start();
            }
        }

        private static void WorkerLoop()
        {
            while (true)
            {
                ImageRequest visibleRequest = null;
                PrefetchItem? prefetchItem = null;

                lock (queueLock)
                {
                    while (true)
                    {
                        DrainCancelledTopLocked();

                        if (visibleStack.Count > 0)
                        {
                            if (isFastScrolling)
                            {
                                Monitor.Wait(queueLock, FastScrollWorkerWaitMs);
                                DrainCancelledTopLocked();
                                if (visibleStack.Count == 0)
                                {
                                    continue;
                                }
                            }

                            visibleRequest = visibleStack.Pop();
                            if (visibleRequest.IsCancelled)
                            {
                                activeRequests.TryRemove(visibleRequest.Id, out _);
                                visibleRequest = null;
                                continue;
                            }

                            break;
                        }

                        if (!isFastScrolling && prefetchQueue.Count > 0)
                        {
                            var item = prefetchQueue.Dequeue();
                            prefetchKeys.Remove(item.CacheKey);
                            prefetchItem = item;
                            break;
                        }

                        Monitor.Wait(queueLock);
                    }
                }

                if (visibleRequest != null)
                {
                    ProcessVisibleRequest(visibleRequest);
                }
                else if (prefetchItem.HasValue)
                {
                    ProcessPrefetchItem(prefetchItem.Value);
                }
            }
        }

        private static void DrainCancelledTopLocked()
        {
            while (visibleStack.Count > 0 && visibleStack.Peek().IsCancelled)
            {
                var cancelled = visibleStack.Pop();
                activeRequests.TryRemove(cancelled.Id, out _);
            }
        }

        private static void ProcessVisibleRequest(ImageRequest request)
        {
            if (request.IsCancelled)
            {
                activeRequests.TryRemove(request.Id, out _);
                return;
            }

            BitmapSource bitmap = null;
            try
            {
                var resolver = ImageResolver ?? ImageSourceManager.GetImage;
                bitmap = resolver(request.Source, request.Cached, request.LoadProperties);
            }
            catch (Exception e)
            {
                logger.Error(e, $"Failed to asynchronously load image {request.Source}");
            }

            if (request.IsCancelled)
            {
                activeRequests.TryRemove(request.Id, out _);
                return;
            }

            if (request.Dispatcher == null)
            {
                activeRequests.TryRemove(request.Id, out _);
                if (!request.IsCancelled)
                {
                    try
                    {
                        request.OnLoaded(bitmap);
                    }
                    catch (Exception e)
                    {
                        logger.Error(e, $"AsyncImageLoader callback failed for {request.Source}");
                    }
                }

                return;
            }

            if (IsDispatcherUnavailable(request.Dispatcher))
            {
                activeRequests.TryRemove(request.Id, out _);
                return;
            }

            var batchQueue = dispatcherQueues.GetValue(request.Dispatcher, _ => new DispatcherBatchQueue());
            if (IsDispatcherUnavailable(request.Dispatcher))
            {
                activeRequests.TryRemove(request.Id, out _);
                DrainAbandonedQueue(batchQueue);
                return;
            }

            batchQueue.Pending.Enqueue(new CompletedImageResult(request, bitmap));
            ScheduleDispatcherDrain(request.Dispatcher, batchQueue);
        }

        private static void ProcessPrefetchItem(PrefetchItem item)
        {
            try
            {
                if (ImageSourceManager.TryGetCachedImage(item.Source, item.LoadProperties, out _))
                {
                    return;
                }

                var resolver = ImageResolver ?? ImageSourceManager.GetImage;
                resolver(item.Source, item.Cached, item.LoadProperties);
            }
            catch (Exception e)
            {
                logger.Debug(e, $"Prefetch image failed for {item.Source}");
            }
        }

        private static void ScheduleDispatcherDrain(Dispatcher dispatcher, DispatcherBatchQueue batchQueue)
        {
            if (IsDispatcherUnavailable(dispatcher))
            {
                DrainAbandonedQueue(batchQueue);
                Interlocked.Exchange(ref batchQueue.Scheduled, 0);
                return;
            }

            if (Interlocked.CompareExchange(ref batchQueue.Scheduled, 1, 0) == 0)
            {
                if (IsDispatcherUnavailable(dispatcher))
                {
                    DrainAbandonedQueue(batchQueue);
                    Interlocked.Exchange(ref batchQueue.Scheduled, 0);
                    return;
                }

                try
                {
                    var op = dispatcher.BeginInvoke(
                        DispatcherPriority.Loaded,
                        new Action(() => DrainDispatcherBatch(dispatcher, batchQueue)));
                    if (op == null || op.Status == DispatcherOperationStatus.Aborted)
                    {
                        DrainAbandonedQueue(batchQueue);
                        Interlocked.Exchange(ref batchQueue.Scheduled, 0);
                    }
                }
                catch (Exception e)
                {
                    DrainAbandonedQueue(batchQueue);
                    Interlocked.Exchange(ref batchQueue.Scheduled, 0);
                    logger.Debug(e, "Failed to schedule dispatcher batch for AsyncImageLoader.");
                }
            }
        }

        private static void DrainDispatcherBatch(Dispatcher dispatcher, DispatcherBatchQueue batchQueue)
        {
            if (IsDispatcherUnavailable(dispatcher))
            {
                DrainAbandonedQueue(batchQueue);
                Interlocked.Exchange(ref batchQueue.Scheduled, 0);
                return;
            }

            var stopwatch = Stopwatch.StartNew();
            bool budgetExceeded = false;

            while (batchQueue.Pending.TryDequeue(out var completed))
            {
                activeRequests.TryRemove(completed.Request.Id, out _);
                if (completed.Request.IsCancelled)
                {
                    continue;
                }

                try
                {
                    completed.Request.OnLoaded(completed.Bitmap);
                }
                catch (Exception e)
                {
                    logger.Error(e, $"AsyncImageLoader UI callback failed for {completed.Request.Source}");
                }

                if (stopwatch.ElapsedMilliseconds >= FrameApplyBudgetMs && !batchQueue.Pending.IsEmpty)
                {
                    budgetExceeded = true;
                    break;
                }
            }

            if (budgetExceeded)
            {
                if (IsDispatcherUnavailable(dispatcher))
                {
                    DrainAbandonedQueue(batchQueue);
                    Interlocked.Exchange(ref batchQueue.Scheduled, 0);
                    return;
                }

                try
                {
                    var op = dispatcher.BeginInvoke(
                        DispatcherPriority.Loaded,
                        new Action(() => DrainDispatcherBatch(dispatcher, batchQueue)));
                    if (op == null || op.Status == DispatcherOperationStatus.Aborted)
                    {
                        DrainAbandonedQueue(batchQueue);
                        Interlocked.Exchange(ref batchQueue.Scheduled, 0);
                    }
                }
                catch (Exception e)
                {
                    DrainAbandonedQueue(batchQueue);
                    Interlocked.Exchange(ref batchQueue.Scheduled, 0);
                    logger.Debug(e, "Failed to reschedule dispatcher batch for AsyncImageLoader.");
                }

                return;
            }

            Interlocked.Exchange(ref batchQueue.Scheduled, 0);
            if (!batchQueue.Pending.IsEmpty)
            {
                ScheduleDispatcherDrain(dispatcher, batchQueue);
            }
        }
    }
}
