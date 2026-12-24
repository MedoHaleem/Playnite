using NUnit.Framework;
using Playnite.Controls;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using WpfToolkit.Controls;

namespace Playnite.DesktopApp.Tests
{
    [TestFixture]
    [Apartment(ApartmentState.STA)]
    public class ExtendedListBoxTests
    {
        public class Item
        {
            public int Id { get; set; }
            public string Group => $"Group {Id % 7}";
            public override string ToString() => $"Item {Id}";
        }

        // Counts how many containers were created, how many times they were used and how often they got Loaded without Unloaded before it.
        private class TestListBox : ExtendedListBox
        {
            private readonly HashSet<DependencyObject> loaded = new HashSet<DependencyObject>();
            public readonly HashSet<DependencyObject> Created = new HashSet<DependencyObject>();
            public int Used;
            public int RepeatedLoads;

            protected override DependencyObject GetContainerForItemOverride()
            {
                var container = base.GetContainerForItemOverride();
                if (Created.Add(container))
                {
                    ((FrameworkElement)container).Loaded += (_, __) => RepeatedLoads += loaded.Add(container) ? 0 : 1;
                    ((FrameworkElement)container).Unloaded += (_, __) => loaded.Remove(container);
                }

                Used++;
                return container;
            }
        }

        private Window window;
        private TestListBox list;
        private ObservableCollection<Item> items;
        private ListCollectionView view;

        private static object ParseXaml(string xaml)
        {
            var context = new ParserContext();
            context.XmlnsDictionary.Add("", "http://schemas.microsoft.com/winfx/2006/xaml/presentation");
            context.XmlnsDictionary.Add("w", "clr-namespace:WpfToolkit.Controls;assembly=VirtualizingWrapPanel");
            return XamlReader.Parse(xaml, context);
        }

        private void CreateList(bool wrapPanel, VirtualizationMode mode = VirtualizationMode.Recycling, int count = 400)
        {
            items = new ObservableCollection<Item>(Enumerable.Range(0, count).Select(a => new Item { Id = a }));
            view = new ListCollectionView(items);
            list = new TestListBox
            {
                SelectionMode = SelectionMode.Extended,
                Style = (Style)ParseXaml(
                    "<Style TargetType=\"ListBox\"><Setter Property=\"Template\"><Setter.Value><ControlTemplate TargetType=\"ListBox\">" +
                    "<ScrollViewer CanContentScroll=\"True\" HorizontalScrollBarVisibility=\"Disabled\"><ItemsPresenter /></ScrollViewer>" +
                    "</ControlTemplate></Setter.Value></Setter></Style>"),
                ItemTemplate = (DataTemplate)ParseXaml("<DataTemplate><Border Width=\"70\" Height=\"40\"><TextBlock Text=\"{Binding Id}\" /></Border></DataTemplate>"),
                ItemsPanel = (ItemsPanelTemplate)ParseXaml(wrapPanel ?
                    "<ItemsPanelTemplate><w:VirtualizingWrapPanel /></ItemsPanelTemplate>" :
                    "<ItemsPanelTemplate><VirtualizingStackPanel /></ItemsPanelTemplate>")
            };

            list.GroupStyle.Add((GroupStyle)ParseXaml(
                "<GroupStyle><GroupStyle.ContainerStyle><Style TargetType=\"GroupItem\"><Setter Property=\"Template\"><Setter.Value>" +
                "<ControlTemplate TargetType=\"GroupItem\"><StackPanel><TextBlock Text=\"{Binding Name}\" /><ItemsPresenter /></StackPanel></ControlTemplate>" +
                "</Setter.Value></Setter></Style></GroupStyle.ContainerStyle></GroupStyle>"));
            ScrollViewer.SetCanContentScroll(list, true);
            VirtualizingPanel.SetVirtualizationMode(list, mode);
            VirtualizingPanel.SetIsVirtualizingWhenGrouping(list, true);
            VirtualizingPanel.SetScrollUnit(list, ScrollUnit.Pixel);
            VirtualizingPanel.SetCacheLengthUnit(list, VirtualizationCacheLengthUnit.Page);
            VirtualizingPanel.SetCacheLength(list, new VirtualizationCacheLength(1, 1));
            list.ItemsSource = view;
            window = new Window
            {
                Content = list,
                Width = 400,
                Height = 300,
                Left = -10000,
                Top = -10000,
                WindowStartupLocation = WindowStartupLocation.Manual,
                WindowStyle = WindowStyle.None,
                ShowInTaskbar = false,
                ShowActivated = false
            };
            window.Show();
            Settle();
        }

        [TearDown]
        public void TearDown()
        {
            window?.Close();
            window = null;
        }

        private static void Settle()
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        }

        private static IEnumerable<T> FindVisualChildren<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match)
                {
                    yield return match;
                }

                foreach (var nested in FindVisualChildren<T>(child))
                {
                    yield return nested;
                }
            }
        }

        private List<ListBoxItem> GetShownContainers()
        {
            return FindVisualChildren<ListBoxItem>(list).Where(a => a.IsVisible).ToList();
        }

        private void AssertContainers(string step)
        {
            var shown = GetShownContainers();
            if (view.Count > 0)
            {
                Assert.IsNotEmpty(shown, step);
            }

            CollectionAssert.AllItemsAreUnique(shown.Select(a => a.Content), step);
            foreach (var container in shown)
            {
                var item = container.Content as Item;
                Assert.IsNotNull(item, step);
                Assert.IsTrue(view.Contains(item), step);
                Assert.AreSame(item, container.DataContext, step);
                Assert.AreEqual(item.Id.ToString(), FindVisualChildren<TextBlock>(container).Single().Text, step);
                Assert.AreEqual(list.SelectedItems.Contains(item), container.IsSelected, step);
                Assert.AreSame(list, ItemsControl.ItemsControlFromItemContainer(container) is GroupItem ? list : ItemsControl.ItemsControlFromItemContainer(container), step);
            }
        }

        [Test]
        public void ContainersAreReusedTest([Values] bool wrapPanel, [Values] bool grouped)
        {
            CreateList(wrapPanel);
            if (grouped)
            {
                view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(Item.Group)));
                Settle();
            }

            var scroll = FindVisualChildren<ScrollViewer>(list).First();
            var random = new Random(1);
            var created = 0;
            for (int i = 0; i < 120; i++)
            {
                if (i == 40)
                {
                    created = list.Created.Count;
                    list.Used = 0;
                }

                var step = $"step {i}";
                switch (random.Next(8))
                {
                    case 0:
                        var divider = random.Next(1, 5);
                        view.Filter = a => ((Item)a).Id % divider == 0;
                        step += " filter";
                        break;
                    case 1:
                        view.SortDescriptions.Clear();
                        view.SortDescriptions.Add(new SortDescription(nameof(Item.Id), (ListSortDirection)random.Next(2)));
                        step += " sort";
                        break;
                    case 2:
                        items.RemoveAt(random.Next(items.Count));
                        step += " remove";
                        break;
                    case 3:
                        items.Insert(random.Next(items.Count), new Item { Id = 1000 + i });
                        step += " add";
                        break;
                    case 4:
                        list.SelectedItems.Clear();
                        foreach (var container in GetShownContainers().Take(3))
                        {
                            list.SelectedItems.Add(container.Content);
                        }

                        step += " select";
                        break;
                    case 5:
                        list.ItemsSource = null;
                        Settle();
                        Assert.IsEmpty(GetShownContainers());
                        list.ItemsSource = view;
                        step += " switch";
                        break;
                    default:
                        scroll.ScrollToVerticalOffset(random.NextDouble() * scroll.ScrollableHeight);
                        step += " scroll";
                        break;
                }

                Settle();
                AssertContainers(step);
            }

            // Everything needed for one screen is already there after few changes.
            Assert.Greater(list.Used, created);
            Assert.Less(list.Created.Count - created, list.Used / 10, $"{list.Used} used, {created} created at start");
        }

        [Test]
        public void SelectionChangedByFilterTest([Values] bool wrapPanel, [Values] bool grouped)
        {
            CreateList(wrapPanel);
            var freeContainers = (HashSet<DependencyObject>)typeof(ExtendedListBox).
                GetField("freeContainers", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).
                GetValue(list);
            Playnite.Behaviors.ScrollToSelectedBehavior.SetEnabled(list, true);
            if (grouped)
            {
                view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(Item.Group)));
                Settle();
            }

            var scroll = FindVisualChildren<ScrollViewer>(list).First();
            var random = new Random(1);
            for (int i = 0; i < 20; i++)
            {
                view.Filter = null;
                Settle();
                var hidden = items[random.Next(items.Count)];
                list.SelectedItems.Clear();
                list.SelectedItems.Add(hidden);
                list.SelectedItems.Add(items.Where(a => a != hidden).ElementAt(random.Next(items.Count - 1)));
                Settle();

                // The list scrolls to the only selected item left, which creates containers before the change is fully processed.
                view.Filter = a => a != hidden;
                Settle();
                Assert.AreEqual(1, list.SelectedItems.Count);
                AssertContainers($"filter {i}");
                // The same container would be used in two groups otherwise, which crashes when they are scrolled into view.
                CollectionAssert.IsEmpty(freeContainers.Where(a => VisualTreeHelper.GetParent(a) != null), $"filter {i}");

                // Over borders of groups and back
                for (int j = 0; j < 8; j++)
                {
                    scroll.ScrollToVerticalOffset(Math.Max(0, scroll.VerticalOffset + random.Next(-500, 700)));
                    Settle();
                    AssertContainers($"filter {i} scroll {j}");
                }
            }
        }

        [Test]
        public void ContainersAreNotReusedWithoutRecyclingTest()
        {
            CreateList(true, VirtualizationMode.Standard);
            view.Refresh();
            Settle();
            view.Refresh();
            Settle();
            AssertContainers("refresh");
            Assert.AreEqual(list.Used, list.Created.Count);
        }

        [Test]
        public void ItemTemplateChangeTest([Values] bool wrapPanel)
        {
            CreateList(wrapPanel);
            view.Refresh();
            Settle();
            var oldContainers = list.Created.ToList();
            list.Created.Clear();
            list.ItemTemplate = (DataTemplate)ParseXaml("<DataTemplate><Border Width=\"70\" Height=\"40\" Tag=\"new\"><TextBlock Text=\"{Binding Id}\" /></Border></DataTemplate>");
            view.Refresh();
            Settle();
            AssertContainers("template");
            Assert.IsTrue(GetShownContainers().All(a => FindVisualChildren<Border>(a).Any(b => "new".Equals(b.Tag))));

            var style = new Style(typeof(ListBoxItem));
            style.Setters.Add(new Setter(FrameworkElement.TagProperty, "new style"));
            list.ItemContainerStyle = style;
            view.Refresh();
            Settle();
            AssertContainers("style");
            Assert.IsTrue(GetShownContainers().All(a => "new style".Equals(a.Tag)));
            CollectionAssert.IsEmpty(list.Created.Intersect(oldContainers));
        }

        [Test]
        public void FocusDoesNotMoveToDifferentItemTest([Values] bool wrapPanel)
        {
            // Everything is visible, so all containers are needed again.
            CreateList(wrapPanel, count: 6);
            for (int i = 0; i < 6; i++)
            {
                view.Filter = null;
                Settle();
                var container = GetShownContainers()[i];
                var item = container.Content;
                container.Focus();
                if (!container.IsKeyboardFocused)
                {
                    Assert.Ignore("Keyboard focus is not available.");
                }

                view.Filter = a => a != item;
                Settle();
                AssertContainers("filter");
                Assert.IsFalse(Keyboard.FocusedElement is ListBoxItem, Keyboard.FocusedElement?.ToString());
            }
        }

        [Test]
        public void RememberedContainerIsNotReusedTest([Values] bool wrapPanel, [Values] bool grouped, [Values] bool focus)
        {
            CreateList(wrapPanel);
            if (grouped)
            {
                view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(Item.Group)));
                Settle();
            }

            for (int i = 0; i < 5; i++)
            {
                var container = GetShownContainers()[i];
                var item = (Item)container.Content;
                if (focus)
                {
                    container.Focus();
                    if (!container.IsKeyboardFocused)
                    {
                        Assert.Ignore("Keyboard focus is not available.");
                    }
                }
                else
                {
                    container.IsSelected = true;
                }

                for (int j = 0; j < 4; j++)
                {
                    view.Filter = a => a != item && ((Item)a).Id % 4 != j;
                    Settle();
                    AssertContainers($"container {i} filter {j}");
                    Assert.IsNotInstanceOf<Item>(container.Content);
                    // This is what search box does when it's closed
                    Keyboard.Focus(container);
                    Assert.IsFalse(Keyboard.FocusedElement is ListBoxItem, Keyboard.FocusedElement?.ToString());
                }

                view.Filter = null;
                Settle();
            }
        }

        [Test]
        public void ContainersAreLoadedOnceTest([Values] bool wrapPanel, [Values] bool scrollToTop)
        {
            CreateList(wrapPanel);
            Playnite.Behaviors.ScrollToSelectedBehavior.SetEnabled(list, true);
            var scroll = FindVisualChildren<ScrollViewer>(list).First();
            for (int i = 0; i < 20; i++)
            {
                scroll.ScrollToVerticalOffset(scroll.ScrollableHeight / 2);
                Settle();
                // Both changes are processed in one go
                view.Filter = a => ((Item)a).Id % 5 != i % 5;
                if (scrollToTop)
                {
                    scroll.ScrollToTop();
                }
                else
                {
                    list.SelectedItem = view.GetItemAt(i * 10);
                }

                Settle();
                AssertContainers($"filter {i}");
            }

            Assert.AreEqual(0, list.RepeatedLoads);
            Assert.Less(list.Created.Count, list.Used / 2, $"{list.Used} used");
        }

        [Test]
        public void PressedContainerIsNotReusedTest([Values] bool wrapPanel)
        {
            CreateList(wrapPanel, count: 6);
            var container = GetShownContainers()[2];
            var item = container.Content;
            if (!container.CaptureMouse())
            {
                Assert.Ignore("Mouse capture is not available.");
            }

            // Mouse button would be released on a different item otherwise.
            view.Filter = a => a != item;
            list.UpdateLayout();
            Assert.IsNull(VisualTreeHelper.GetParent(container));
            Settle();
            AssertContainers("filter");
            Assert.IsNull(Mouse.Captured);
        }

        [Test]
        public void FreeContainersDoNotKeepItemsTest([Values] bool wrapPanel)
        {
            CreateList(wrapPanel);
            list.SelectedItems.Add(items[0]);
            list.ItemsSource = null;
            Settle();
            Assert.IsNotEmpty(list.Created);
            foreach (ListBoxItem container in list.Created)
            {
                Assert.IsNotInstanceOf<Item>(container.Content);
                Assert.IsNotInstanceOf<Item>(container.DataContext);
                Assert.IsFalse(container.IsSelected);
                Assert.IsNull(VisualTreeHelper.GetParent(container));
            }
        }
    }
}
