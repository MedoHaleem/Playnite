using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;

namespace Playnite.Controls
{
    public class ExtendedListBox : ListBox
    {
        // List has to create all visible items again after every filter or sorting change and when a whole group is scrolled away.
        // WPF is able to reuse items only while scrolling, so we keep the ones it would throw away in all other cases.
        // There are two sets of them during quick changes, because containers removed from the screen can't be used again right away.
        private const int maxKnownContainers = 1000;
        private readonly HashSet<DependencyObject> knownContainers = new HashSet<DependencyObject>();
        private readonly HashSet<DependencyObject> freeContainers = new HashSet<DependencyObject>();
        private int resetCount;

        internal bool ignoreSelectedItemsListChanges = false;

        // Item templates have to be ready for a different item coming to the same container, which is what recycling mode means.
        private bool ReuseContainers => VirtualizingPanel.GetVirtualizationMode(this) == VirtualizationMode.Recycling;

        static ExtendedListBox()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(ExtendedListBox), new FrameworkPropertyMetadata(typeof(ExtendedListBox)));
        }

        public ExtendedListBox()
        {
            SelectionChanged += ExtendedListBox_SelectionChanged;
            // WPF remembers the last selected or focused container and gives focus back to it later (Tab, return from another window),
            // search box does the same. It would be a random item if the container was reused in the meantime.
            AddHandler(ListBoxItem.SelectedEvent, new RoutedEventHandler((_, e) => ForgetContainer(e.OriginalSource)), true);
            AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) => ForgetContainer(e.NewFocus)), true);
        }

        private void ExtendedListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            ignoreSelectedItemsListChanges = true;
            SelectedItemsList = (IList<object>)SelectedItems;
            ignoreSelectedItemsListChanges = false;
        }

        protected override DependencyObject GetContainerForItemOverride()
        {
            // WPF raises Unloaded with a delay. Containers still waiting for it would get another Loaded without Unloaded in between,
            // which add-on controls in item templates don't expect.
            DependencyObject freeContainer;
            while ((freeContainer = freeContainers.FirstOrDefault(a => !(a is FrameworkElement element && element.IsLoaded))) != null)
            {
                freeContainers.Remove(freeContainer);
                if (IsFree(freeContainer))
                {
                    return freeContainer;
                }
            }

            var container = base.GetContainerForItemOverride();
            if (ReuseContainers && knownContainers.Count < maxKnownContainers)
            {
                knownContainers.Add(container);
            }

            return container;
        }

        private static bool IsFree(DependencyObject container)
        {
            // This is what a generator sets when container doesn't belong to any item anymore.
            if (container.ReadLocalValue(DataContextProperty) != BindingOperations.DisconnectedSource)
            {
                return false;
            }

            // Mouse capture leaves removed elements with a delay, pressed button must not end up on a different item.
            return !(container is UIElement element && element.IsMouseCaptureWithin);
        }

        protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
        {
            freeContainers.Remove(element);
            base.PrepareContainerForItemOverride(element, item);
        }

        protected override void ClearContainerForItemOverride(DependencyObject element, object item)
        {
            base.ClearContainerForItemOverride(element, item);

            // Containers that WPF is going to recycle by itself are still part of a panel here.
            if (knownContainers.Contains(element) && VisualTreeHelper.GetParent(element) == null)
            {
                freeContainers.Add(element);
            }
        }

        protected override void OnItemsChanged(NotifyCollectionChangedEventArgs e)
        {
            if (e.Action != NotifyCollectionChangedAction.Reset)
            {
                base.OnItemsChanged(e);
                return;
            }

            // Generator already released all containers, including those it had prepared for recycling.
            var released = knownContainers.ToList();
            freeContainers.Clear();
            var currentReset = ++resetCount;
            // This can change selection, scroll to the selected item and calculate layout because of that. Containers created
            // in the meantime are already used, and if it causes another reset then the released ones are not up to date anymore.
            base.OnItemsChanged(e);
            if (currentReset == resetCount)
            {
                freeContainers.UnionWith(released.Where(knownContainers.Contains));
            }
        }

        private void ForgetContainer(object element)
        {
            if (element is DependencyObject child && ContainerFromElement(this, child) is DependencyObject container)
            {
                knownContainers.Remove(container);
                freeContainers.Remove(container);
            }
        }

        private void ForgetContainers()
        {
            knownContainers.Clear();
            freeContainers.Clear();
        }

        protected override void OnItemTemplateChanged(DataTemplate oldItemTemplate, DataTemplate newItemTemplate)
        {
            base.OnItemTemplateChanged(oldItemTemplate, newItemTemplate);
            ForgetContainers();
        }

        protected override void OnItemTemplateSelectorChanged(DataTemplateSelector oldItemTemplateSelector, DataTemplateSelector newItemTemplateSelector)
        {
            base.OnItemTemplateSelectorChanged(oldItemTemplateSelector, newItemTemplateSelector);
            ForgetContainers();
        }

        protected override void OnItemContainerStyleChanged(Style oldItemContainerStyle, Style newItemContainerStyle)
        {
            base.OnItemContainerStyleChanged(oldItemContainerStyle, newItemContainerStyle);
            ForgetContainers();
        }

        protected override void OnItemContainerStyleSelectorChanged(StyleSelector oldItemContainerStyleSelector, StyleSelector newItemContainerStyleSelector)
        {
            base.OnItemContainerStyleSelectorChanged(oldItemContainerStyleSelector, newItemContainerStyleSelector);
            ForgetContainers();
        }

        public IList<object> SelectedItemsList
        {
            get
            {
                return (IList<object>)GetValue(SelectedItemsListProperty);
            }

            set
            {
                SetValue(SelectedItemsListProperty, value);
            }
        }

        public static readonly DependencyProperty SelectedItemsListProperty =
           DependencyProperty.Register(
               nameof(SelectedItemsList),
               typeof(IList<object>),
               typeof(ExtendedListBox),
               new PropertyMetadata(null, SelectedItemsListChanged));

        public static void SelectedItemsListChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var list = (ExtendedListBox)d;
            if (list.ignoreSelectedItemsListChanges || list.SelectionMode == SelectionMode.Single)
            {
                return;
            }

            list.SelectedItems.Clear();
            var newValues = e.NewValue as IList<object>;
            if (newValues.HasItems())
            {
                newValues.ForEach(a => list.SelectedItems.Add(a));
            }
        }
    }
}
