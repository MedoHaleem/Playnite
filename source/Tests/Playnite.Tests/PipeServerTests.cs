using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Threading;

namespace Playnite.Tests
{
    [TestFixture]
    public class PipeServerTests
    {
        private SynchronizationContext originalContext;
        private string endpoint;

        [SetUp]
        public void SetUp()
        {
            originalContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
            endpoint = $"net.pipe://localhost/PlayniteTests_{Guid.NewGuid()}";
        }

        [TearDown]
        public void TearDown()
        {
            SynchronizationContext.SetSynchronizationContext(originalContext);
        }

        [Test]
        public void AsyncStartTest()
        {
            var service = new PipeService();
            var received = new List<CommandExecutedEventArgs>();
            using (var executed = new ManualResetEventSlim())
            {
                service.CommandExecuted += (_, e) =>
                {
                    received.Add(e);
                    executed.Set();
                };

                var server = new PipeServer(endpoint);
                Assert.IsTrue(server.StartServerAsync(service).Wait(20000));
                using (var client = new PipeClient(endpoint))
                {
                    client.InvokeCommand(CmdlineCommand.Start, "test");
                }

                Assert.IsTrue(executed.Wait(20000));
                Assert.AreEqual(CmdlineCommand.Start, received[0].Command);
                CollectionAssert.AreEqual(new[] { "test" }, received[0].Args);
                server.StopServer();
            }
        }

        [Test]
        public void StopWhileStartingTest()
        {
            var server = new PipeServer(endpoint);
            server.StartServerAsync(new PipeService());
            server.StopServer();

            // Endpoint has to be free again.
            var nextServer = new PipeServer(endpoint);
            nextServer.StartServer(new PipeService());
            nextServer.StopServer();
        }
    }
}
