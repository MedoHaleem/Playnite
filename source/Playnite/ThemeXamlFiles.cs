using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Xaml;

namespace Playnite
{
    /// <summary>
    /// Parses XAML files in background. Only parsing can be done outside of UI thread, objects from the files have to be created there.
    /// <see cref="InitializeControls"/> has to be called before the first use.
    /// </summary>
    public class ThemeXamlFiles
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private readonly Dictionary<string, Task<XamlNodeList>> files = new Dictionary<string, Task<XamlNodeList>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Runs static constructors of WPF controls that create templates, which is all of them that need the lock of WPF's XAML schema.
        /// Parser holds that lock while it runs static constructors of controls found in a file. If two threads came across
        /// two of these controls that depend on each other, both threads and later also UI thread would wait forever.
        /// </summary>
        public static void InitializeControls()
        {
            foreach (var type in new[]
            {
                typeof(ItemsControl),
                typeof(ContentPresenter),
                typeof(ListBox),
                typeof(Menu),
                typeof(ScrollViewer),
                typeof(GroupStyle),
                typeof(Validation),
                typeof(DataGrid),
                typeof(DataGridRow),
                typeof(DataGridCellsPresenter),
                typeof(DataGridColumnHeadersPresenter),
                typeof(StatusBar)
            })
            {
                RuntimeHelpers.RunClassConstructor(type.TypeHandle);
            }
        }

        public ThemeXamlFiles(IEnumerable<string> paths)
        {
            var context = System.Windows.Markup.XamlReader.GetWpfSchemaContext();
            var scheduler = new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, Math.Max(1, Math.Min(6, Environment.ProcessorCount - 1))).ConcurrentScheduler;
            var factory = new TaskFactory(scheduler);
            foreach (var path in paths)
            {
                files[path] = factory.StartNew(() => ParseFile(path, context));
            }
        }

        private static XamlNodeList ParseFile(string path, XamlSchemaContext context)
        {
            try
            {
                // The same settings are used by WPF when a file is loaded via source of a resource dictionary.
                var settings = new XamlXmlReaderSettings
                {
                    ProvideLineInfo = true,
                    IgnoreUidsOnPropertyElements = true,
                    BaseUri = new Uri(path, UriKind.Absolute)
                };

                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                using (var reader = new XamlXmlReader(stream, context, settings))
                {
                    var nodes = new XamlNodeList(context, 256);
                    XamlServices.Transform(reader, nodes.Writer);
                    return nodes;
                }
            }
            catch (Exception e)
            {
                // The file will be loaded by WPF, which reports the error properly.
                logger.Debug($"Failed to parse {path} in background: {e.Message}");
                return null;
            }
        }

        /// <summary>
        /// Creates object from a file.
        /// </summary>
        /// <returns>False if the file is not available and has to be loaded in some other way.</returns>
        public bool TryLoad(string path, out object content)
        {
            content = null;
            if (!files.TryGetValue(path, out var file))
            {
                return false;
            }

            var nodes = file.GetAwaiter().GetResult();
            if (nodes == null)
            {
                return false;
            }

            content = System.Windows.Markup.XamlReader.Load(nodes.GetReader());
            return true;
        }
    }
}
