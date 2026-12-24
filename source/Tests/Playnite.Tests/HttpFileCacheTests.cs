using NUnit.Framework;
using Playnite.Common;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Playnite.Tests
{
    [TestFixture]
    public class HttpFileCacheTests
    {
        private sealed class TestServer : IDisposable
        {
            private readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            public readonly ManualResetEventSlim SlowFile = new ManualResetEventSlim(false);
            public readonly ConcurrentQueue<string> Requests = new ConcurrentQueue<string>();
            public string Address => $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";

            public TestServer()
            {
                listener.Start();
                Task.Run(async () =>
                {
                    while (true)
                    {
                        var client = await listener.AcceptTcpClientAsync();
                        _ = Task.Run(() => Respond(client));
                    }
                });
            }

            private void Respond(TcpClient client)
            {
                using (client)
                using (var stream = client.GetStream())
                using (var reader = new StreamReader(stream))
                {
                    var file = reader.ReadLine().Split(' ')[1].TrimStart('/');
                    while (!string.IsNullOrEmpty(reader.ReadLine()))
                    {
                    }

                    Requests.Enqueue(file);
                    if (file.StartsWith("slow"))
                    {
                        SlowFile.Wait(10000);
                    }

                    var status = file.StartsWith("missing") ? "404 Not Found" : "200 OK";
                    var response = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: {file.Length}\r\nConnection: close\r\n\r\n{file}");
                    stream.Write(response, 0, response.Length);
                }
            }

            public void Dispose()
            {
                SlowFile.Set();
                listener.Stop();
            }
        }

        private string originalDirectory;

        [SetUp]
        public void SetUp()
        {
            originalDirectory = HttpFileCache.CacheDirectory;
        }

        [TearDown]
        public void TearDown()
        {
            HttpFileCache.CacheDirectory = originalDirectory;
        }

        [Test]
        public void FilesAreCachedTest()
        {
            using (var temp = TempDirectory.Create())
            using (var server = new TestServer())
            {
                HttpFileCache.CacheDirectory = temp.TempPath;
                var file = HttpFileCache.GetWebFile(server.Address + "image.png");
                Assert.AreEqual("image.png", File.ReadAllText(file));
                Assert.AreEqual(file, HttpFileCache.GetWebFile(server.Address + "image.png"));
                Assert.AreEqual(1, server.Requests.Count);

                // Empty file from failed download
                File.WriteAllText(file, string.Empty);
                Assert.AreEqual("image.png", File.ReadAllText(HttpFileCache.GetWebFile(server.Address + "image.png")));
                Assert.AreEqual(2, server.Requests.Count);

                HttpFileCache.ClearCache(server.Address + "image.png");
                FileAssert.DoesNotExist(file);
                Assert.AreEqual(string.Empty, HttpFileCache.GetWebFile(server.Address + "missing.png"));
                CollectionAssert.IsEmpty(Directory.GetFiles(temp.TempPath));
            }
        }

        [Test]
        public void SlowServerDoesNotBlockOthersTest()
        {
            using (var temp = TempDirectory.Create())
            using (var server = new TestServer())
            using (var otherServer = new TestServer())
            {
                HttpFileCache.CacheDirectory = temp.TempPath;
                HttpFileCache.GetWebFile(server.Address + "cached.png");
                var slowFiles = new[]
                {
                    Task.Run(() => HttpFileCache.GetWebFile(server.Address + "slow.png")),
                    Task.Run(() => HttpFileCache.GetWebFile(server.Address + "slow.png"))
                };

                Assert.IsTrue(SpinWait.SpinUntil(() => server.Requests.Count == 2, 5000));
                Assert.IsTrue(Task.Run(() => HttpFileCache.GetWebFile(otherServer.Address + "image.png")).Wait(5000));
                Assert.IsTrue(Task.Run(() => HttpFileCache.GetWebFile(server.Address + "cached.png")).Wait(5000));
                Assert.IsFalse(slowFiles[0].IsCompleted || slowFiles[1].IsCompleted);

                // Only one file is downloaded from a server, more of them could wait for a connection until they time out.
                var waitingFile = Task.Run(() => HttpFileCache.GetWebFile(server.Address + "image.png"));
                Assert.IsFalse(waitingFile.Wait(300));
                Assert.AreEqual(2, server.Requests.Count);
                server.SlowFile.Set();
                Assert.IsTrue(Task.WaitAll(slowFiles, 5000));
                Assert.IsTrue(waitingFile.Wait(5000));
                Assert.AreEqual("slow.png", File.ReadAllText(slowFiles[0].Result));
                Assert.AreEqual(slowFiles[0].Result, slowFiles[1].Result);
                Assert.AreEqual(1, System.Linq.Enumerable.Count(server.Requests, a => a == "slow.png"));
            }
        }
    }
}
