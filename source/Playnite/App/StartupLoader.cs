using Playnite.Common;
using Playnite.SDK;
using System;
using System.IO;
using System.Threading.Tasks;

namespace Playnite
{
    /// <summary>
    /// Loads data needed during application startup in background, while UI thread is busy with other things.
    /// Logger has to be configured before this is used.
    /// </summary>
    public class StartupLoader
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private readonly ApplicationMode mode;
        private readonly Task<PlayniteSettings> settingsTask;
        private string themeId;
        private Task<ThemeManifest> themeTask;
        private Task<ThemeXamlFiles> themeFilesTask;

        /// <summary>
        /// Starts loading of settings. Has to be called from UI thread.
        /// </summary>
        public StartupLoader(ApplicationMode mode)
        {
            this.mode = mode;
            // Settings need this too. The first use of screen information decides which thread raises system events for the whole
            // process and add-ons may depend on that being the UI thread.
            Computer.GetGetPrimaryScreenIndex();
            settingsTask = Task.Run(() =>
            {
                var settings = PlayniteSettings.LoadSettings();
                // Settings can be changed by UI thread as soon as this task ends.
                themeId = mode == ApplicationMode.Desktop ? settings.Theme : settings.Fullscreen.Theme;
                return settings;
            });
        }

        /// <summary>
        /// Starts loading of a custom theme from the settings. Has to be called from UI thread after WPF application is created.
        /// </summary>
        public void LoadTheme()
        {
            // Themes are going to be changed when the queue is processed.
            if (File.Exists(PlaynitePaths.ExtensionQueueFilePath))
            {
                return;
            }

            ThemeXamlFiles.InitializeControls();
            themeTask = Task.Run(async () =>
            {
                await settingsTask.ConfigureAwait(false);
                return ThemeManager.IsDefaultTheme(themeId) ? null : ThemeManager.GetTheme(mode, themeId);
            });

            themeFilesTask = Task.Run(async () =>
            {
                var theme = await themeTask.ConfigureAwait(false);
                return theme == null ? null : new ThemeXamlFiles(ThemeManager.GetThemeXamlFiles(theme, mode));
            });
        }

        public PlayniteSettings GetSettings()
        {
            return settingsTask.GetAwaiter().GetResult();
        }

        /// <summary>
        /// Gets theme by its ID, null if there's no such theme.
        /// </summary>
        public ThemeManifest GetTheme(string themeId)
        {
            var theme = GetResult(themeTask);
            return theme != null && theme.Id == themeId ? theme : ThemeManager.GetTheme(mode, themeId);
        }

        /// <summary>
        /// Gets files of a theme returned by <see cref="GetTheme"/>, null if they were not loaded.
        /// </summary>
        public ThemeXamlFiles GetThemeFiles(ThemeManifest theme)
        {
            return theme != null && ReferenceEquals(theme, GetResult(themeTask)) ? GetResult(themeFilesTask) : null;
        }

        private static T GetResult<T>(Task<T> task) where T : class
        {
            try
            {
                return task?.GetAwaiter().GetResult();
            }
            catch (Exception e)
            {
                // Everything is loaded again on UI thread in this case.
                logger.Error(e, "Failed to load startup data in background.");
                return null;
            }
        }
    }
}
