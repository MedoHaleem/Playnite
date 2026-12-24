using NUnit.Framework;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Playnite.Tests
{
    [TestFixture]
    [Apartment(ApartmentState.STA)]
    public class ResourceIndexTests
    {
        private static ResourceDictionary Dictionary(params (object key, object value)[] items)
        {
            var dictionary = new ResourceDictionary();
            foreach (var item in items)
            {
                dictionary.Add(item.key, item.value);
            }

            return dictionary;
        }

        private static ResourceDictionary Resources(params ResourceDictionary[] merged)
        {
            var resources = new ResourceDictionary();
            foreach (var dictionary in merged)
            {
                resources.MergedDictionaries.Add(dictionary);
            }

            return resources;
        }

        [Test]
        public void IndexedResourcesKeepPriorityTest()
        {
            var nested = Dictionary(("nested", "nested"), ("both", "nested"));
            var withNested = Dictionary(("both", "own"));
            withNested.MergedDictionaries.Add(nested);
            var resources = Resources(Dictionary(("a", "first"), ("b", "first")), Dictionary(("b", "second")), withNested);
            resources.Add("own", "own");
            ResourceIndex.Apply(resources);

            Assert.AreEqual(1, resources.MergedDictionaries.Count);
            Assert.AreEqual("first", resources["a"]);
            Assert.AreEqual("second", resources["b"]);
            Assert.AreEqual("nested", resources["nested"]);
            Assert.AreEqual("own", resources["both"]);
            Assert.AreEqual("own", resources["own"]);
            Assert.IsNull(resources["missing"]);
            Assert.IsTrue(resources.Contains("a"));
            Assert.IsFalse(resources.Contains("missing"));
        }

        [Test]
        public void LaterDictionariesHavePriorityTest()
        {
            var resources = Resources(Dictionary(("a", "indexed"), ("b", "indexed")));
            ResourceIndex.Apply(resources);

            var added = Dictionary(("a", "added"));
            resources.MergedDictionaries.Add(added);
            Assert.AreEqual("added", resources["a"]);
            Assert.AreEqual("indexed", resources["b"]);

            resources["b"] = "direct";
            Assert.AreEqual("direct", resources["b"]);
            resources.Remove("b");
            Assert.AreEqual("indexed", resources["b"]);

            resources.MergedDictionaries.Remove(added);
            Assert.AreEqual("indexed", resources["a"]);
        }

        [Test]
        public void ReplacedAndRemovedValuesTest()
        {
            var first = Dictionary(("a", "first"));
            var second = Dictionary(("a", "second"));
            var resources = Resources(first, second);
            ResourceIndex.Apply(resources);
            Assert.AreEqual("second", resources["a"]);

            second["a"] = "changed";
            Assert.AreEqual("changed", resources["a"]);
            second.Remove("a");
            Assert.AreEqual("first", resources["a"]);
        }

        [Test]
        public void ApplyingAgainIndexesEverythingTest()
        {
            var resources = Resources(Dictionary(("a", "first"), ("b", "first")));
            ResourceIndex.Apply(resources);
            resources.MergedDictionaries.Add(Dictionary(("b", "second"), ("c", "second")));
            ResourceIndex.Apply(resources);

            Assert.AreEqual(1, resources.MergedDictionaries.Count);
            Assert.AreEqual("first", resources["a"]);
            Assert.AreEqual("second", resources["b"]);
            Assert.AreEqual("second", resources["c"]);
        }

        [Test]
        public void ValuesAreNotChangedTest()
        {
            var brush = new SolidColorBrush(Colors.Red);
            var frozenBrush = new SolidColorBrush(Colors.Red);
            frozenBrush.Freeze();
            var resources = Resources(Dictionary(("brush", brush), ("frozen", frozenBrush)));
            ResourceIndex.Apply(resources);

            Assert.AreSame(brush, resources["brush"]);
            Assert.AreSame(frozenBrush, resources["frozen"]);
            // Add-ons can change resources that are not frozen by WPF itself.
            Assert.IsFalse(((Brush)resources["brush"]).IsFrozen);
        }

        [Test]
        public void ImplicitStylesAndReferencesTest()
        {
            var style = new Style(typeof(Button));
            style.Setters.Add(new Setter(FrameworkElement.TagProperty, "styled"));
            var panel = new StackPanel { Resources = Resources(Dictionary((typeof(Button), style)), Dictionary(("title", "first")), Dictionary(("title", "second"))) };
            ResourceIndex.Apply(panel.Resources);

            var button = new Button();
            button.SetResourceReference(ContentControl.ContentProperty, "title");
            panel.Children.Add(button);
            Assert.AreEqual("styled", button.Tag);
            Assert.AreEqual("second", button.Content);

            panel.Resources.MergedDictionaries.Add(Dictionary(("title", "third")));
            Assert.AreEqual("third", button.Content);
        }

        [Test]
        public void EveryDictionaryHasSourceTest()
        {
            var resources = Resources(Dictionary(("a", "b")));
            ResourceIndex.Apply(resources);
            Assert.IsNotNull(resources.MergedDictionaries.Single().Source);
        }

        [Test]
        public void EmptyResourcesTest()
        {
            var resources = new ResourceDictionary();
            ResourceIndex.Apply(resources);
            Assert.AreEqual(0, resources.MergedDictionaries.Count);
        }
    }
}
