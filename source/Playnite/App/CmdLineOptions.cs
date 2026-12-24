using CommandLine;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Playnite
{
    public class CmdLineOptions
    {
        [Option("start")]
        public string Start { get; set; }

        [Option("actionindex")]
        public int? ActionIndex { get; set; }

        [Option("uridata")]
        public string UriData { get; set; }

        [Option("nolibupdate")]
        public bool SkipLibUpdate { get; set; }

        [Option("startdesktop")]
        public bool StartInDesktop { get; set; }

        [Option("startfullscreen")]
        public bool StartInFullscreen { get; set; }

        [Option("forcesoftrender")]
        public bool ForceSoftwareRender { get; set; }

        [Option("forcedefaulttheme")]
        public bool ForceDefaultTheme { get; set; }

        [Option("hidesplashscreen")]
        public bool HideSplashScreen { get; set; }

        [Option("installext")]
        public string InstallExtension { get; set; }

        [Option("clearwebcache")]
        public bool ClearWebCache { get; set; }

        [Option("shutdown")]
        public bool Shutdown { get; set; }

        [Option("safestartup")]
        public bool SafeStartup { get; set; }

        [Option("resetsettings")]
        public bool ResetSettings { get; set; }

        [Option("masterinstance")]
        public bool MasterInstance { get; set; }

        [Option("backup")]
        public string Backup { get; set; }

        [Option("restorebackup")]
        public string RestoreBackup { get; set; }

        [Option("startclosedtotray")]
        public bool StartClosedToTray { get; set; }

        [Option("userdatadir")]
        public string UserDataDir { get; set; }

        [Option("fullscreenwidth")]
        public int FullscreenWidth { get; set; }

        [Option("fullscreenheight")]
        public int FullscreenHeight { get; set; }

        /// <summary>
        /// Gets options from application arguments.
        /// </summary>
        /// <param name="args">Arguments without a path of the application.</param>
        public static CmdLineOptions Parse(string[] args)
        {
            // Playnite is mostly started without any arguments and just initialization of the parser takes a while.
            if (args.Length > 0 && Parser.Default.ParseArguments<CmdLineOptions>(args) is Parsed<CmdLineOptions> options)
            {
                return options.Value;
            }

            return new CmdLineOptions();
        }

        public override string ToString()
        {
            return Parser.Default.FormatCommandLine(this);
        }
    }
}
