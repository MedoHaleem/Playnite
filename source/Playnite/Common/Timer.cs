using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Playnite.Common
{
    public class ExecutionTimer : IDisposable
    {
        private static ILogger logger = LogManager.GetLogger();
        private string name;
        private Stopwatch watch = new Stopwatch();

        public ExecutionTimer(string name)
        {
            this.name = name;
            watch.Start();
        }

        public void Dispose()
        {
            watch.Stop();
            logger.Debug($"--- Timer '{name}', {watch.ElapsedMilliseconds} ms to complete.");
        }
    }

    /// <summary>
    /// Times an operation and logs a warning if it takes longer than the threshold.
    /// </summary>
    public class SlowCallbackTimer : IDisposable
    {
        private static ILogger logger = LogManager.GetLogger();
        private readonly string description;
        private readonly long thresholdMs;
        private readonly Stopwatch watch;

        public SlowCallbackTimer(string description, long thresholdMs)
        {
            this.description = description;
            this.thresholdMs = thresholdMs;
            watch = Stopwatch.StartNew();
        }

        public void Dispose()
        {
            watch.Stop();
            var elapsed = watch.ElapsedMilliseconds;
            if (elapsed > thresholdMs)
            {
                logger.Warn($"{description} took {elapsed} ms (threshold {thresholdMs} ms).");
            }
        }
    }
    public class Timer
    {

        public static int HoursToMilliseconds(int hours)
        {
            return MinutesToMilliseconds(hours * 60);
        }

        public static int MinutesToMilliseconds(int minutes)
        {
            return SecondsToMilliseconds(minutes * 60);
        }

        public static int SecondsToMilliseconds(int seconds)
        {
            return seconds * 1000;
        }
    }
}
