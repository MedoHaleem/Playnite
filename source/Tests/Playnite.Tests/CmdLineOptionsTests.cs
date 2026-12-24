using CommandLine;
using NUnit.Framework;
using Playnite.Common;

namespace Playnite.Tests
{
    [TestFixture]
    public class CmdLineOptionsTests
    {
        [Test]
        public void ParseTest()
        {
            // Parser is not used at all without arguments, default values have to be the same.
            var parsed = ((Parsed<CmdLineOptions>)Parser.Default.ParseArguments<CmdLineOptions>(new[] { "Playnite.DesktopApp.exe" })).Value;
            Assert.AreEqual(Serialization.ToJson(parsed), Serialization.ToJson(CmdLineOptions.Parse(new string[0])));

            var options = CmdLineOptions.Parse(new[] { "--start", "test id", "--startclosedtotray", "--userdatadir", @"c:\test" });
            Assert.AreEqual("test id", options.Start);
            Assert.IsTrue(options.StartClosedToTray);
            Assert.AreEqual(@"c:\test", options.UserDataDir);
            Assert.IsFalse(options.MasterInstance);
        }
    }
}
