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

        private AddonLoadError ApplyTheme()
        {
            var theme = new ThemeManifest { Id = "test", Name = "test", DirectoryName = "test", DirectoryPath = tempDir.TempPath };
            return ThemeManager.ApplyTheme(Application.Current, theme, ApplicationMode.Desktop);
        }

        [Test]
        public void ThemeOverridesDefaultResourcesTest()
        {
            WriteDictionary(Path.Combine(tempDir.TempPath, files[0]), String("color", "theme"));
            Assert.AreEqual(AddonLoadError.None, ApplyTheme());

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

        [TestCase("<ResourceDictionary")]
        [TestCase("<ResourceDictionary " + ns + "><Style x:Key=\"a\" TargetType=\"FrameworkElement\" BasedOn=\"{StaticResource missing}\" /></ResourceDictionary>")]
        [TestCase("<ResourceDictionary " + ns + "><Missing x:Key=\"a\" /></ResourceDictionary>")]
        public void BrokenThemeKeepsOriginalResourcesTest(string brokenFile)
        {
            var before = Resources.MergedDictionaries.ToList();
            WriteDictionary(Path.Combine(tempDir.TempPath, files[0]), String("color", "theme"));
            File.WriteAllText(Path.Combine(tempDir.TempPath, files[1]), brokenFile);

            Assert.AreEqual(AddonLoadError.Uknown, ApplyTheme());
            CollectionAssert.AreEqual(before, Resources.MergedDictionaries);
            Assert.DoesNotThrow(() => File.Delete(Path.Combine(tempDir.TempPath, files[1])), "Broken file can't stay locked");
            Assert.IsNull(Resources["color"]);
        }

        [Test]
        public void ThemeFileWithoutDictionaryIsSkippedTest()
        {
            File.WriteAllText(Path.Combine(tempDir.TempPath, files[0]), $"<Style {ns} />");
            WriteDictionary(Path.Combine(tempDir.TempPath, files[1]), String("color", "theme"));
            Assert.AreEqual(AddonLoadError.None, ApplyTheme());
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
