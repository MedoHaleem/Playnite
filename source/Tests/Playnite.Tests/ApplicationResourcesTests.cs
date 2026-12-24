using NUnit.Framework;
using Playnite.Common;
using Playnite.Plugins;
using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media.Imaging;

namespace Playnite.Tests
{
    [TestFixture]
    [Apartment(ApartmentState.STA)]
    public class ApplicationResourcesTests
    {
        private const string ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" xmlns:sys=\"clr-namespace:System;assembly=mscorlib\"";
        private static readonly string[] files = new[] { "ResourcesTest1.xaml", "ResourcesTest2.xaml" };
        private readonly string defaultDir = Path.Combine(PlaynitePaths.ThemesProgramPath, "Desktop", ThemeManager.DefaultThemeDirName);
        private TempDirectory tempDir;
        private List<ResourceDictionary> originalResources;
        private ThemeManifest originalDefaultTheme;

        private static ResourceDictionary Resources => Application.Current.Resources;

        [SetUp]
        public void SetUp()
        {
            tempDir = TempDirectory.Create();
            originalResources = Resources.MergedDictionaries.ToList();
            originalDefaultTheme = ThemeManager.DefaultTheme;
            ThemeManager.SetDefaultTheme(new ThemeManifest { Id = "default", DirectoryName = ThemeManager.DefaultThemeDirName, DirectoryPath = defaultDir });

            Resources.MergedDictionaries.Clear();
            Resources.MergedDictionaries.Add(new ResourceDictionary { { "unrelated", "unrelated" } });
            SetSource(Resources.MergedDictionaries[0], "Unrelated.xaml");
            foreach (var file in files)
            {
                var dictionary = new ResourceDictionary { { "original", file } };
                SetSource(dictionary, $"Themes/Desktop/Default/{file}");
                Resources.MergedDictionaries.Add(dictionary);
            }

            WriteDictionary(Path.Combine(defaultDir, files[0]), String("color", "default") + String("defaultOnly", "default"));
            WriteDictionary(Path.Combine(defaultDir, files[1]), "<Style x:Key=\"style\" TargetType=\"FrameworkElement\"><Setter Property=\"Tag\" Value=\"{StaticResource color}\" /></Style>");
        }

        [TearDown]
        public void TearDown()
        {
            Resources.MergedDictionaries.Clear();
            originalResources.ForEach(Resources.MergedDictionaries.Add);
            ThemeManager.SetDefaultTheme(originalDefaultTheme);
            foreach (var file in files)
            {
                File.Delete(Path.Combine(defaultDir, file));
            }

            tempDir.Dispose();
        }

        // Default theme is a part of application's binary, which is not available here.
        private static void SetSource(ResourceDictionary dictionary, string source)
        {
            typeof(ResourceDictionary).GetField("_source", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(dictionary, new Uri(source, UriKind.Relative));
        }

        private static string String(string key, string value)
        {
            return $"<sys:String x:Key=\"{key}\">{value}</sys:String>";
        }

        private static void WriteDictionary(string path, string content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, $"<ResourceDictionary {ns}>{content}</ResourceDictionary>");
        }

        private AddonLoadError ApplyTheme(bool parseInBackground)
        {
            var theme = new ThemeManifest { Id = "test", Name = "test", DirectoryName = "test", DirectoryPath = tempDir.TempPath };
            ThemeXamlFiles parsedFiles = null;
            if (parseInBackground)
            {
                var paths = ThemeManager.GetThemeXamlFiles(theme, ApplicationMode.Desktop);
                CollectionAssert.IsSubsetOf(files.Select(a => Path.Combine(defaultDir, a)), paths);
                CollectionAssert.IsSubsetOf(files.Select(a => Path.Combine(tempDir.TempPath, a)).Where(File.Exists), paths);
                ThemeXamlFiles.InitializeControls();
                parsedFiles = new ThemeXamlFiles(paths);
            }

            return ThemeManager.ApplyTheme(Application.Current, theme, ApplicationMode.Desktop, parsedFiles);
        }

        [Test]
        public void ParsedFilesAreTheSameAsLoadedFilesTest()
        {
            var file = Path.Combine(tempDir.TempPath, "test.xaml");
            WriteDictionary(file,
                "<BitmapImage x:Key=\"image\" UriSource=\"images/test.png\" CacheOption=\"OnLoad\" />" +
                "<ControlTemplate x:Key=\"template\" TargetType=\"Button\"><Border x:Name=\"Main\" Tag=\"{Binding Test}\"><ContentPresenter /></Border></ControlTemplate>" +
                "<Style x:Uid=\"style1\" TargetType=\"Button\"><Setter Property=\"Template\" Value=\"{StaticResource template}\" /></Style>");
            Directory.CreateDirectory(Path.Combine(tempDir.TempPath, "images"));
            File.Copy(Path.Combine(PlaynitePaths.ProgramPath, "Resources", "Images", "applogo.png"), Path.Combine(tempDir.TempPath, "images", "test.png"));

            var missing = Path.Combine(tempDir.TempPath, "missing.xaml");
            ThemeXamlFiles.InitializeControls();
            var parsedFiles = new ThemeXamlFiles(new[] { file, missing });
            Assert.IsFalse(parsedFiles.TryLoad(missing, out _));
            Assert.IsFalse(parsedFiles.TryLoad(Path.Combine(tempDir.TempPath, "unknown.xaml"), out _));
            Assert.IsTrue(parsedFiles.TryLoad(file, out var content));
            var parsed = (ResourceDictionary)content;
            var loaded = new ResourceDictionary { Source = new Uri(file) };
            CollectionAssert.AreEquivalent(loaded.Keys, parsed.Keys);
            foreach (var dictionary in new[] { loaded, parsed })
            {
                Assert.IsTrue(((BitmapSource)dictionary["image"]).PixelWidth > 1);
                var style = (Style)dictionary[typeof(Button)];
                Assert.AreSame(dictionary["template"], ((Setter)style.Setters[0]).Value);
                var border = (Border)((ControlTemplate)dictionary["template"]).LoadContent();
                Assert.AreEqual("Main", border.Name);
                Assert.AreEqual("Test", BindingOperations.GetBinding(border, FrameworkElement.TagProperty).Path.Path);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ThemeOverridesDefaultResourcesTest(bool parseInBackground)
        {
            WriteDictionary(Path.Combine(tempDir.TempPath, files[0]), String("color", "theme"));
            Assert.AreEqual(AddonLoadError.None, ApplyTheme(parseInBackground));

            Assert.AreEqual("theme", Resources["color"]);
            Assert.AreEqual("default", Resources["defaultOnly"]);
            Assert.AreEqual("unrelated", Resources["unrelated"]);
            Assert.IsNull(Resources["original"]);
            // Default files that are loaded after a theme file have to use values from the theme.
            Assert.AreEqual("theme", ((Setter)((Style)Resources["style"]).Setters[0]).Value);

            ResourceIndex.Apply(Resources);
            Assert.AreEqual("theme", Resources["color"]);
            Assert.AreEqual("default", Resources["defaultOnly"]);
        }

        [Test]
        public void BrokenThemeKeepsOriginalResourcesTest(
            [Values(
                "<ResourceDictionary",
                "<ResourceDictionary " + ns + "><Style x:Key=\"a\" TargetType=\"FrameworkElement\" BasedOn=\"{StaticResource missing}\" /></ResourceDictionary>",
                "<ResourceDictionary " + ns + "><Missing x:Key=\"a\" /></ResourceDictionary>")] string brokenFile,
            [Values] bool parseInBackground)
        {
            var before = Resources.MergedDictionaries.ToList();
            WriteDictionary(Path.Combine(tempDir.TempPath, files[0]), String("color", "theme"));
            File.WriteAllText(Path.Combine(tempDir.TempPath, files[1]), brokenFile);

            Assert.AreEqual(AddonLoadError.Uknown, ApplyTheme(parseInBackground));
            CollectionAssert.AreEqual(before, Resources.MergedDictionaries);
            Assert.DoesNotThrow(() => File.Delete(Path.Combine(tempDir.TempPath, files[1])), "Broken file can't stay locked");
            Assert.IsNull(Resources["color"]);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ThemeFileWithoutDictionaryIsSkippedTest(bool parseInBackground)
        {
            File.WriteAllText(Path.Combine(tempDir.TempPath, files[0]), $"<Style {ns} />");
            WriteDictionary(Path.Combine(tempDir.TempPath, files[1]), String("color", "theme"));
            Assert.AreEqual(AddonLoadError.None, ApplyTheme(parseInBackground));
            Assert.AreEqual("theme", Resources["color"]);
        }

        [Test]
        public void AddonLocalizationTest()
        {
            string addon(string name, string content)
            {
                var dir = Path.Combine(tempDir.TempPath, name);
                WriteDictionary(Path.Combine(dir, PlaynitePaths.LocalizationsDirName, "en_US.xaml"), content);
                return dir;
            }

            var theme = addon("theme", String("shared", "theme") + String("themeOnly", "theme"));
            var first = addon("first", String("shared", "first") + String("firstOnly", "first") + "<Style x:Key=\"notText\" />");
            var second = addon("second", String("firstOnly", "") + String("secondOnly", "second"));

            Localization.LoadAddonLocalization(theme);
            ResourceIndex.Apply(Resources);
            Localization.LoadAddonLocalization(first);
            Localization.LoadAddonLocalization(second);

            Assert.AreEqual(2, Resources.MergedDictionaries.Count, "Index and one dictionary for all add-ons");
            Assert.IsTrue(Resources.MergedDictionaries.All(a => a.Source != null));
            Assert.AreEqual("theme", Resources["themeOnly"]);
            Assert.AreEqual("first", Resources["shared"]);
            Assert.AreEqual("first", Resources["firstOnly"], "Text that is not translated doesn't replace an existing one");
            Assert.AreEqual("second", Resources["secondOnly"]);
            Assert.IsNull(Resources["notText"]);
        }
    }
}
