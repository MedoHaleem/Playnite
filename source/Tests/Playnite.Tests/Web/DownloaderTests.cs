using NUnit.Framework;
using Playnite.Common;
using Playnite.Common.Web;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Playnite.Tests.Web
{
    [TestFixture]
    public class DownloaderTests
    {
        // Sends parts of a response with a delay before each of them and never sends the rest.
        private sealed class SlowServer : IDisposable
        {
            private readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly ManualResetEventSlim disposed = new ManualResetEventSlim(false);
            public string Address => $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/file.txt";

            public SlowServer(int contentLength, int parts, int delay)
            {
                listener.Start();
                Task.Run(async () =>
                {
                    while (true)
                    {
                        var client = await listener.AcceptTcpClientAsync();
                        new Thread(() => Respond(client, contentLength, parts, delay)) { IsBackground = true }.Start();
                    }
                });
            }

            private void Respond(TcpClient client, int contentLength, int parts, int delay)
            {
                try
                {
                    using (client)
                    using (var stream = client.GetStream())
                    {
                        // Connection can be used for more files
                        while (stream.Read(new byte[10000], 0, 10000) > 0)
                        {
                            if (contentLength > 0)
                            {
                                var header = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {contentLength}\r\n\r\n");
                                stream.Write(header, 0, header.Length);
                                for (int i = 0; i < parts; i++)
                                {
                                    disposed.Wait(delay);
                                    stream.WriteByte((byte)'a');
                                }
                            }

                            if (parts < contentLength || contentLength == 0)
                            {
                                disposed.Wait(20000);
                                return;
                            }
                        }
                    }
                }
                catch (IOException)
                {
                    // Closed by the other side
                }
            }

            public void Dispose()
            {
                disposed.Set();
                listener.Stop();
            }
        }

        private int originalTimeout;
        private TempDirectory temp;
        private string file;

        [SetUp]
        public void SetUp()
        {
            originalTimeout = CustomWebClient.InactivityTimeout;
            CustomWebClient.InactivityTimeout = 500;
            temp = TempDirectory.Create();
            file = Path.Combine(temp.TempPath, "file.txt");
        }

        [TearDown]
        public void TearDown()
        {
            CustomWebClient.InactivityTimeout = originalTimeout;
            temp.Dispose();
        }

        private static void AssertTimeout(Action download)
        {
            var watch = Stopwatch.StartNew();
            var exception = Assert.Catch(() => download());
            exception = (exception as AggregateException)?.InnerException ?? exception;
            Assert.AreEqual(WebExceptionStatus.Timeout, (exception as WebException)?.Status, exception.ToString());
            Assert.Less(watch.ElapsedMilliseconds, 8000);
        }

        [Test]
        public void SilentServerTest([Values(0, 10)] int contentLength)
        {
            var downloader = new Downloader();
            var downloads = new Action<string>[]
            {
                a => downloader.DownloadFile(a, file, CancellationToken.None),
                a => downloader.DownloadString(a, CancellationToken.None),
                a => Task.Run(() => downloader.DownloadFileAsync(a, file + "2", _ => { })).Wait()
            };

            Task.WaitAll(downloads.Select(download => Task.Run(() =>
            {
                using (var server = new SlowServer(contentLength, contentLength / 2, 0))
                {
                    AssertTimeout(() => download(server.Address));
                }
            })).ToArray());
        }

        [Test]
        public void SlowDownloadIsNotInterruptedTest()
        {
            // Takes longer than the timeout, but some data are received all the time.
            using (var server = new SlowServer(6, 6, 200))
            {
                new Downloader().DownloadFile(server.Address, file, CancellationToken.None);
                Assert.AreEqual("aaaaaa", File.ReadAllText(file));
            }
        }

        [Test]
        public void WaitingForConnectionIsNotInterruptedTest()
        {
            using (var server = new SlowServer(4, 4, 100))
            {
                // There's no limit for local servers otherwise. Last files have to wait longer than the timeout.
                ServicePointManager.FindServicePoint(new Uri(server.Address)).ConnectionLimit = 2;
                Task.WaitAll(Enumerable.Range(0, 8).Select(a => Task.Factory.StartNew(
                    () => new Downloader().DownloadFile(server.Address, file + a, CancellationToken.None),
                    TaskCreationOptions.LongRunning)).ToArray());
                Assert.IsTrue(Enumerable.Range(0, 8).All(a => File.ReadAllText(file + a) == "aaaa"));
            }
        }

        // Runs everything in one thread like UI does and that thread can be busy with something else.
        private sealed class BusyContext : SynchronizationContext, IDisposable
        {
            private readonly System.Collections.Concurrent.BlockingCollection<Action> work = new System.Collections.Concurrent.BlockingCollection<Action>();
            private readonly Thread thread;

            public BusyContext()
            {
                thread = new Thread(() =>
                {
                    SetSynchronizationContext(this);
                    foreach (var action in work.GetConsumingEnumerable())
                    {
                        action();
                    }
                });
                thread.IsBackground = true;
                thread.Start();
            }

            public override void Post(SendOrPostCallback d, object state)
            {
                try
                {
                    work.Add(() => d(state));
                }
                catch (InvalidOperationException)
                {
                    // Already disposed.
                }
            }

            public void Dispose()
            {
                work.CompleteAdding();
            }
        }

        [Test]
        public void DownloadIsNotInterruptedByBusyThreadTest()
        {
            using (var context = new BusyContext())
            using (var server = new SlowServer(15, 15, 100))
            {
                var download = new TaskCompletionSource<bool>();
                context.Post(async _ =>
                {
                    try
                    {
                        await new Downloader().DownloadFileAsync(server.Address, file, __ => { });
                        download.SetResult(true);
                    }
                    catch (Exception e)
                    {
                        download.SetException(e);
                    }
                }, null);
                // No progress event gets through during this time.
                context.Post(_ => Thread.Sleep(1200), null);
                download.Task.Wait(10000);
                Assert.AreEqual(new string('a', 15), File.ReadAllText(file));
            }
        }

        [Test]
        public void CanceledDownloadTest()
        {
            CustomWebClient.InactivityTimeout = 20000;
            var downloader = new Downloader();
            using (var server = new SlowServer(10, 5, 0))
            using (var cancel = new CancellationTokenSource(300))
            {
                Assert.DoesNotThrow(() => downloader.DownloadFile(server.Address, file, cancel.Token));
            }

            using (var server = new SlowServer(10, 5, 0))
            using (var cancel = new CancellationTokenSource(300))
            {
                Assert.IsNull(downloader.DownloadString(server.Address, cancel.Token));
            }
        }
    }
}
