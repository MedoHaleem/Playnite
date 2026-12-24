using Playnite.Common;
using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace Playnite.FullscreenApp
{
    public class ProgramEntry
    {
        [STAThread]
        public static void Main(string[] args)
        {
            var cmdLine = CmdLineOptions.Parse(args);
            if (!cmdLine.UserDataDir.IsNullOrWhiteSpace())
            {
                try
                {
                    cmdLine.UserDataDir = cmdLine.UserDataDir.TrimEnd(new char[] { '/', '\\', '"' });
                    FileSystem.CreateDirectory(cmdLine.UserDataDir, false);
                    PlaynitePaths.UpdateUserDataDir(cmdLine.UserDataDir);
                }
                catch (Exception e)
                {
                    MessageBox.Show(
                        $"Failed to initialize in specified user data folder:\n{e.Message}",
                        "Startup Error",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                    return;
                }
            }

            // Another instance only passes its arguments to the running one and profile from that would replace a useful one.
            var isFirstInstance = Process.GetProcesses().Where(a => PlayniteApplication.IsProcessPlayniteProcess(a)).Count() == 1;
            if ((isFirstInstance && !cmdLine.Shutdown) || cmdLine.MasterInstance)
            {
                FileSystem.CreateDirectory(PlaynitePaths.JitProfilesPath);
                ProfileOptimization.SetProfileRoot(PlaynitePaths.JitProfilesPath);
                ProfileOptimization.StartProfile("fullscreen");
            }

            if (Computer.WindowsVersion == WindowsVersion.Win7 || Computer.WindowsVersion == WindowsVersion.Win8)
            {
                MessageBox.Show(
                     "Windows 7 and Windows 8 are no longer supported. Please update your operating system or downgrade to older Playnite version.",
                     "Startup Error",
                     MessageBoxButton.OK,
                     MessageBoxImage.Error);
                return;
            }

            if (PlaynitePaths.ProgramPath.Contains(@"temp\rar$", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(
                    "Playnite is not allowed to run from temporary extracted archive.\rInstall/Extract application properly before starting it.",
                    "Startup Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return;
            }
            else if (PlaynitePaths.ProgramPath.Contains("#"))
            {
                MessageBox.Show(
                    "Playnite is unable to run from current directory due to illegal character '#' in the path. Please use different directory.",
                    "Startup Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return;
            }

            // Takes a while and nothing until the first log message needs it.
            var loggerConfiguration = Task.Run(() => PlayniteSettings.ConfigureLogger());
            SplashScreen splash = null;
            if (cmdLine.Start.IsNullOrEmpty() && !cmdLine.HideSplashScreen && isFirstInstance)
            {
                splash = new SplashScreen("SplashScreen.png");
                splash.Show(false);
            }

            loggerConfiguration.GetAwaiter().GetResult();
            LogManager.GetLogger().Info($"App arguments: '{string.Join(",", args)}'");
            var app = new FullscreenApplication(() => new App(), splash, cmdLine);
            app.Run();
        }
    }
}
