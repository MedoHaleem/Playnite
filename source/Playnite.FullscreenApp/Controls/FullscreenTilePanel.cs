using Playnite.Behaviors;
using Playnite.Common;
using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Playnite.FullscreenApp.Controls
{
    public class InternalChildrenGeneratedArgs
    {
    }

    public class FullscreenTilePanel : VirtualizingPanel, IScrollInfo
    {
        private static ILogger logger = LogManager.GetLogger();
        internal ItemsControl itemsControl => ItemsControl.GetItemsOwner(this);
        private int itemCount => itemsControl?.HasItems == true ? itemsControl.Items.Count : 0;
        private double itemWidth;
        private double itemHeight;
        private double centerMargin;
        private int computedRows;
        private int computedColumns;
        private const double marginOffset = 0.5;

        public event EventHandler<InternalChildrenGeneratedArgs> InternalChildrenGenerated;

        private void OnInternalChildrenGenerated()
        {
            InternalChildrenGenerated?.Invoke(this, new InternalChildrenGeneratedArgs());
        }

        private IRecyclingItemContainerGenerator itemContainerGenerator;
        protected IRecyclingItemContainerGenerator generator
        {
            get
            {
                if (itemContainerGenerator is null)
                {
                    /* Because of a bug in the framework the ItemContainerGenerator
                     * is null until InternalChildren accessed at least one time. */
                    var children = InternalChildren;
                    itemContainerGenerator = (IRecyclingItemContainerGenerator)base.ItemContainerGenerator;
                }
                return itemContainerGenerator;
            }
        }

        public int Columns
        {
            get
            {
                return (int)GetValue(ColumnsProperty);
            }

            set
            {
                SetValue(ColumnsProperty, value);
            }
        }

        public static DependencyProperty VerticalOffsetProperty = DependencyProperty.RegisterAttached(
            "VerticalOffset",
            typeof(double),
            typeof(FullscreenTilePanel),
            new PropertyMetadata(0.0, OnVerticalOffsetChanged));

        public static void SetVerticalOffset(FrameworkElement target, double value)
        {
            target.SetValue(VerticalOffsetProperty, value);
        }

        public static double GetVerticalOffset(FrameworkElement target)
        {
            return (double)target.GetValue(VerticalOffsetProperty);
        }

        private static void OnVerticalOffsetChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
        {
            if (target is FullscreenTilePanel panel)
            {
                panel.SetVerticalOffset((double)e.NewValue);
            }
        }

        public static DependencyProperty HorizontalOffsetProperty = DependencyProperty.RegisterAttached(
            "HorizontalOffset",
            typeof(double),
            typeof(FullscreenTilePanel),
            new PropertyMetadata(0.0, OnHorizontalOffsetChanged));

        public static void SetHorizontalOffset(FrameworkElement target, double value)
        {
            target.SetValue(HorizontalOffsetProperty, value);
        }

        public static double GetHorizontalOffset(FrameworkElement target)
        {
            return (double)target.GetValue(HorizontalOffsetProperty);
        }

        private static void OnHorizontalOffsetChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
        {
            if (target is FullscreenTilePanel panel)
            {
                panel.SetHorizontalOffset((double)e.NewValue);
            }
        }

        public static readonly DependencyProperty SmoothScrollEnabledProperty = DependencyProperty.RegisterAttached(
            nameof(SmoothScrollEnabled),
            typeof(bool),
            typeof(FullscreenTilePanel),
            new FrameworkPropertyMetadata(false));

        public bool SmoothScrollEnabled
        {
            get
            {
                return (bool)GetValue(SmoothScrollEnabledProperty);
            }

            set
            {
                SetValue(SmoothScrollEnabledProperty, value);
            }
        }

        public static readonly DependencyProperty ColumnsProperty = DependencyProperty.RegisterAttached(
            nameof(Columns),
            typeof(int),
            typeof(FullscreenTilePanel),
            new FrameworkPropertyMetadata(4, OnLayoutPropertyChanged));

        public AspectRatio ItemAspectRatio
        {
            get
            {
                return (AspectRatio)GetValue(ItemAspectRatioProperty);
            }

            set
            {
                SetValue(ItemAspectRatioProperty, value);
            }
        }

        public static readonly DependencyProperty ItemAspectRatioProperty = DependencyProperty.RegisterAttached(
            nameof(ItemAspectRatio),
            typeof(AspectRatio),
            typeof(FullscreenTilePanel),
            new FrameworkPropertyMetadata(new AspectRatio(92, 43), OnLayoutPropertyChanged));

        public bool UseHorizontalLayout
        {
            get
            {
                return (bool)GetValue(UseHorizontalLayoutProperty);
            }

            set
            {
                SetValue(UseHorizontalLayoutProperty, value);
            }
        }

        public static readonly DependencyProperty UseHorizontalLayoutProperty = DependencyProperty.RegisterAttached(
            nameof(UseHorizontalLayout),
            typeof(bool),
            typeof(FullscreenTilePanel),
            new FrameworkPropertyMetadata(false, OnLayoutPropertyChanged));

        public int Rows
        {
            get
            {
                return (int)GetValue(RowsProperty);
            }

            set
            {
                SetValue(RowsProperty, value);
            }
        }

        public static readonly DependencyProperty RowsProperty = DependencyProperty.RegisterAttached(
            nameof(Rows),
            typeof(int),
            typeof(FullscreenTilePanel),
            new FrameworkPropertyMetadata(4, OnLayoutPropertyChanged));

        public int ItemSpacing
        {
            get
            {
                return (int)GetValue(ItemSpacingProperty);
            }

            set
            {
                SetValue(ItemSpacingProperty, value);
            }
        }

        public static readonly DependencyProperty ItemSpacingProperty = DependencyProperty.RegisterAttached(
            nameof(ItemSpacing),
            typeof(int),
            typeof(FullscreenTilePanel),
            new FrameworkPropertyMetadata(10, OnLayoutPropertyChanged));

        public static TimeSpan AnimationLength { get; set; } = new(0, 0, 0, 0, 140);
        private readonly ScrollVelocityTracker velocityTracker = new ScrollVelocityTracker();
        private bool isAnimating;
        private bool isRenderingSubscribed;
        private DependencyProperty animatingProperty;
        private double targetOffset;
        private double animationDurationSeconds;
        private long lastRenderTicks;

        // Offsets where the list is going to be once currently running animation ends.
        // Scrolling and visibility checks have to use these. The animation usually doesn't end before next input comes in
        // and starting from the current offset would leave the list misaligned with its rows, more with every other input.
        private double FinalHorizontalOffset => isAnimating && animatingProperty == HorizontalOffsetProperty ?
            ClampOffset(targetOffset, extent.Width, viewport.Width) :
            offset.X;
        private double FinalVerticalOffset => isAnimating && animatingProperty == VerticalOffsetProperty ?
            ClampOffset(targetOffset, extent.Height, viewport.Height) :
            offset.Y;

        public FullscreenTilePanel() : base()
        {
            RenderTransform = trans;
            Unloaded += FullscreenTilePanel_Unloaded;
        }

        private void FullscreenTilePanel_Unloaded(object sender, RoutedEventArgs e)
        {
            StopScrollAnimation();
            velocityTracker.Reset();
        }

        private static void OnLayoutPropertyChanged(DependencyObject obj, DependencyPropertyChangedEventArgs e)
        {
            var panel = obj as FullscreenTilePanel;
            if (panel.itemsControl == null)
            {
                return;
            }

            panel.InvalidateMeasure();
            panel.ScrollOwner?.InvalidateScrollInfo();
        }
        protected override Size MeasureOverride(Size availableSize)
        {
            if (itemsControl == null)
            {
                return new Size(0, 0);
            }

            UpdateScrollInfo(availableSize);
            GetVisibleRange(out var firstItemIndex, out var lastItemIndex);
            if (lastItemIndex < 0)
            {
                return new Size(0, 0);
            }

            var startPos = generator.GeneratorPositionFromIndex(firstItemIndex);
            var childIndex = (startPos.Offset == 0) ? startPos.Index : startPos.Index + 1;
            var anyItemsGenerated = false;
            using (generator.StartAt(startPos, GeneratorDirection.Forward, true))
            {
                for (int itemIndex = firstItemIndex; itemIndex <= lastItemIndex; ++itemIndex, ++childIndex)
                {
                    UIElement child = generator.GenerateNext(out var newlyRealized) as UIElement;
                    if (child == null)
                    {
                        continue;
                    }

                    if (newlyRealized)
                    {
                        if (childIndex >= InternalChildren.Count)
                        {
                            AddInternalChild(child);
                        }
                        else
                        {
                            InsertInternalChild(childIndex, child);
                        }

                        generator.PrepareItemContainer(child);
                        anyItemsGenerated = true;
                    }
                    else if (!InternalChildren.Contains(child))
                    {
                        InsertInternalChild(childIndex, child);
                        ItemContainerGenerator.PrepareItemContainer(child);
                        anyItemsGenerated = true;
                    }

                    child.Measure(new Size(itemWidth, itemHeight));
                }
            }

            CleanUpItems(firstItemIndex, lastItemIndex);
            if (anyItemsGenerated)
            {
                OnInternalChildrenGenerated();
            }

            if (double.IsPositiveInfinity(availableSize.Width) || double.IsPositiveInfinity(availableSize.Height))
            {
                return GetExtent();
            }
            else
            {
                return availableSize;
            }
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            UpdateScrollInfo(finalSize);

            for (int i = 0; i < Children.Count; i++)
            {
                var child = Children[i];
                var itemIndex = generator.IndexFromGeneratorPosition(new GeneratorPosition(i, 0));
                if (itemIndex < 0)
                {
                    continue;
                }

                child.Arrange(GetItemRect(itemIndex));
            }

            return finalSize;
        }

        private Rect GetItemRect(int itemIndex)
        {
            if (UseHorizontalLayout)
            {
                if (computedRows == 0)
                    return new Rect(
                        itemWidth * 0.25,
                        centerMargin,
                        itemWidth,
                        itemHeight);

                var row = itemIndex % computedRows;
                var column = itemIndex < row ? 0 : (int)Math.Floor(itemIndex / (double)computedRows);
                return new Rect(
                    (column * itemWidth) + (itemWidth * 0.25),
                    centerMargin + (row * itemHeight),
                    itemWidth,
                    itemHeight);
            }
            else
            {
                if (computedColumns == 0)
                    return new Rect(
                        centerMargin,
                        (marginOffset / 2) * itemHeight,
                        itemWidth,
                        itemHeight);

                var column = itemIndex % computedColumns;
                var row = itemIndex < column ? 0 : (int)Math.Floor(itemIndex / (double)computedColumns);
                return new Rect(
                    centerMargin + (column * itemWidth),
                    (row * itemHeight) + ((marginOffset / 2) * itemHeight),
                    itemWidth,
                    itemHeight);
            }
        }

        private void GetVisibleRange(out int firstIndex, out int lastIndex)
        {
            if (itemCount == 0)
            {
                firstIndex = -1;
                lastIndex = -1;
                return;
            }

            if (UseHorizontalLayout)
            {
                var previousColumns = (int)Math.Ceiling((offset.X - (itemWidth * (marginOffset / 2))) / itemWidth);
                firstIndex = (int)Math.Ceiling((double)previousColumns * computedRows) - computedRows;
                if (firstIndex < 0)
                {
                    firstIndex = 0;
                }

                lastIndex = (previousColumns * computedRows) + (computedRows * (Columns + 1)) - 1 + computedRows;
                if (lastIndex >= itemCount)
                {
                    lastIndex = itemCount - 1;
                }
            }
            else
            {
                var previousRows = (int)Math.Ceiling((offset.Y - (itemHeight * (marginOffset / 2))) / itemHeight);
                firstIndex = (int)Math.Ceiling((double)previousRows * computedColumns) - computedColumns;
                if (firstIndex < 0)
                {
                    firstIndex = 0;
                }

                lastIndex = (previousRows * computedColumns) + (computedColumns * (Rows + 1)) - 1 + computedColumns;
                if (lastIndex >= itemCount)
                {
                    lastIndex = itemCount - 1;
                }
            }
        }

        private void CleanUpItems(int firstIndex, int lastIndex)
        {
            for (int i = InternalChildren.Count - 1; i >= 0; i--)
            {
                GeneratorPosition childGeneratorPos = new GeneratorPosition(i, 0);
                int itemIndex = generator.IndexFromGeneratorPosition(childGeneratorPos);
                var child = InternalChildren[i];
                if ((itemIndex < firstIndex || itemIndex > lastIndex) && itemIndex >= 0)
                {
                    generator.Recycle(childGeneratorPos, 1);
                    RemoveInternalChildRange(i, 1);
                }
                else if (child is FrameworkElement fe && ReferenceEquals(fe.DataContext, BindingOperations.DisconnectedSource))
                {
                    try
                    {
                        generator.Remove(childGeneratorPos, 1);
                    }
                    catch (Exception e)
                    {
                        // Looks like some issue in WPF.
                        // This sometimes throws "null reference" even when the items still exists.
                        logger.Error(e, "Cleaning up DisconnectedItem failed.");
                    }

                    RemoveInternalChildRange(i, 1);
                }
            }
        }

        protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
        {
            switch (args.Action)
            {
                case NotifyCollectionChangedAction.Remove:
                case NotifyCollectionChangedAction.Replace:
                    RemoveInternalChildRange(args.Position.Index, args.ItemUICount);
                    break;
                case NotifyCollectionChangedAction.Move:
                    RemoveInternalChildRange(args.OldPosition.Index, args.ItemUICount);
                    break;
            }
        }

        internal Size GetExtent()
        {
            if (itemCount == 0)
            {
                return new Size(0, 0);
            }

            if (UseHorizontalLayout)
            {
                if (computedRows == 0)
                    return new Size(centerMargin * 2, viewport.Height);

                var totalColumns = (int)Math.Ceiling(itemCount / (double)computedRows);
                return new Size(
                    (totalColumns * itemWidth) + (centerMargin * 2),
                    viewport.Height);
            }
            else
            {
                if (computedColumns == 0)
                    return new Size(viewport.Width, 0);

                var totalRows = (int)Math.Ceiling(itemCount / (double)computedColumns);
                return new Size(
                    viewport.Width,
                    (totalRows + marginOffset) * itemHeight);
            }
        }

        internal double GetItemHeight()
        {
            if (UseHorizontalLayout)
            {
                return ItemAspectRatio.GetHeight(GetItemWidth());
            }
            else
            {
                return viewport.Height / (Rows + marginOffset);
            }
        }

        internal double GetItemWidth()
        {
            if (UseHorizontalLayout)
            {
                return viewport.Width / (Columns + marginOffset);
            }
            else
            {
                return ItemAspectRatio.GetWidth(GetItemHeight());
            }
        }

        internal double GetCenterMargin()
        {
            if (UseHorizontalLayout)
            {
                return (viewport.Height - (computedRows * itemHeight)) / 2;
            }
            else
            {
                return (viewport.Width - (computedColumns * itemWidth)) / 2;
            }
        }

        #region IScrollInfo

        private Size viewport = new Size(0, 0);
        private Point offset = new Point(0, 0);
        private Size extent = new Size(0, 0);
        private TranslateTransform trans = new TranslateTransform();

        public bool CanVerticallyScroll { get; set; } = false;
        public bool CanHorizontallyScroll { get; set; } = false;
        public double ExtentWidth => extent.Width;
        public double ExtentHeight => extent.Height;
        public double ViewportWidth => viewport.Width;
        public double ViewportHeight => viewport.Height;
        public double HorizontalOffset => offset.X;
        public double VerticalOffset => offset.Y;
        public ScrollViewer ScrollOwner { get; set; }

        internal void UpdateScrollInfo(Size availableSize)
        {
            if (availableSize != viewport)
            {
                viewport = availableSize;
                ScrollOwner?.InvalidateScrollInfo();
            }

            if (UseHorizontalLayout)
            {
                itemHeight = GetItemHeight();
                if (itemHeight > viewport.Height)
                {
                    itemHeight = viewport.Height;
                    itemWidth = ItemAspectRatio.GetWidth(itemHeight);
                }
                else
                {
                    itemWidth = GetItemWidth();
                }

                computedRows = (int)Math.Floor(viewport.Height / itemHeight);
            }
            else
            {
                itemWidth = GetItemWidth();
                if (itemWidth > viewport.Width)
                {
                    itemWidth = viewport.Width;
                    itemHeight = ItemAspectRatio.GetHeight(itemWidth);
                }
                else
                {
                    itemHeight = GetItemHeight();
                }

                computedColumns = (int)Math.Floor(viewport.Width / itemWidth);
            }

            centerMargin = GetCenterMargin();

            var newExtent = GetExtent();
            if (extent != newExtent)
            {
                extent = newExtent;
                ScrollOwner?.InvalidateScrollInfo();
            }

            if (offset.Y > extent.Height)
            {
                offset.Y = 0;
                trans.Y = 0;
                ScrollOwner?.InvalidateScrollInfo();
            }

            if (offset.X > extent.Width)
            {
                offset.X = 0;
                trans.X = 0;
                ScrollOwner?.InvalidateScrollInfo();
            }
        }

        public void BeginAnimation(double from, double to, TimeSpan speed, DependencyProperty property)
        {
            targetOffset = to;
            animatingProperty = property;
            animationDurationSeconds = speed.TotalSeconds;
            if (!isRenderingSubscribed)
            {
                lastRenderTicks = Stopwatch.GetTimestamp();
                CompositionTarget.Rendering += OnRendering;
                isRenderingSubscribed = true;
            }

            isAnimating = true;
        }

        private static double ClampOffset(double value, double extentSize, double viewportSize)
        {
            return Math.Max(0, Math.Min(value, Math.Max(0, extentSize - viewportSize)));
        }

        private void StopScrollAnimation()
        {
            isAnimating = false;
            animatingProperty = null;
            if (isRenderingSubscribed)
            {
                CompositionTarget.Rendering -= OnRendering;
                isRenderingSubscribed = false;
            }
        }

        private void OnRendering(object sender, EventArgs e)
        {
            if (!isAnimating || animatingProperty == null)
            {
                StopScrollAnimation();
                return;
            }

            long now = Stopwatch.GetTimestamp();
            double dt = (double)(now - lastRenderTicks) / Stopwatch.Frequency;
            lastRenderTicks = now;

            if (animatingProperty == VerticalOffsetProperty)
            {
                double clampedTarget = FinalVerticalOffset;
                double next = ScrollViewerBehaviours.ComputeSmoothScrollStep(offset.Y, clampedTarget, dt, animationDurationSeconds);
                SetVerticalOffset(next);
                if (Math.Abs(clampedTarget - next) < 0.5)
                {
                    StopScrollAnimation();
                }
            }
            else if (animatingProperty == HorizontalOffsetProperty)
            {
                double clampedTarget = FinalHorizontalOffset;
                double next = ScrollViewerBehaviours.ComputeSmoothScrollStep(offset.X, clampedTarget, dt, animationDurationSeconds);
                SetHorizontalOffset(next);
                if (Math.Abs(clampedTarget - next) < 0.5)
                {
                    StopScrollAnimation();
                }
            }
            else
            {
                StopScrollAnimation();
            }
        }

        public void SetHorizontalOffset(double newOffset)
        {
            var prevOffset = offset.X;
            if (newOffset < 0 || viewport.Width >= extent.Width)
            {
                newOffset = 0;
            }
            else
            {
                if (newOffset + viewport.Width >= extent.Width)
                {
                    newOffset = extent.Width - viewport.Width;
                }
            }

            offset.X = newOffset;
            trans.X = -newOffset;
            ScrollOwner?.InvalidateScrollInfo();
            InvalidateMeasure();

            var delta = newOffset - prevOffset;
            if (delta != 0)
            {
                var velocity = velocityTracker.RecordScroll(delta);
                AsyncImageLoader.NotifyScrollVelocity(velocity);
            }
        }

        public void SetVerticalOffset(double newOffset)
        {
            var prevOffset = offset.Y;
            if (newOffset < 0 || viewport.Height >= extent.Height)
            {
                newOffset = 0;
            }
            else
            {
                if (newOffset + viewport.Height >= extent.Height)
                {
                    newOffset = extent.Height - viewport.Height;
                }
            }

            offset.Y = newOffset;
            trans.Y = -newOffset;
            ScrollOwner?.InvalidateScrollInfo();
            InvalidateMeasure();

            var delta = newOffset - prevOffset;
            if (delta != 0)
            {
                var velocity = velocityTracker.RecordScroll(delta);
                AsyncImageLoader.NotifyScrollVelocity(velocity);
            }
        }

        public void ScrollToItem(object item)
        {
            StopScrollAnimation();
            var index = itemsControl.Items.IndexOf(item);
            var itemRect = GetItemRect(index);
            if (UseHorizontalLayout)
            {
                SetHorizontalOffset(itemRect.X);
            }
            else
            {
                SetVerticalOffset(itemRect.Y);
            }
        }

        public Rect MakeVisible(Visual visual, Rect rectangle)
        {
            var index = ((ItemContainerGenerator)generator).IndexFromContainer(visual);
            if (index < 0)
            {
                return rectangle;
            }

            var itemRect = GetItemRect(index);
            if (UseHorizontalLayout)
            {
                var movedViewport = new Rect(FinalHorizontalOffset, 0, FinalHorizontalOffset + viewport.Width, 0);
                if (itemRect.X > movedViewport.X && itemRect.X + itemWidth < movedViewport.Width)
                {
                    return rectangle;
                }
                else if (itemRect.X > movedViewport.X && itemRect.X + itemWidth > movedViewport.Width && itemRect.X < movedViewport.Width)
                {
                    LineRight();
                    return rectangle;
                }
                else if (itemRect.X < movedViewport.X && itemRect.X + itemWidth > movedViewport.X)
                {
                    LineLeft();
                    return rectangle;
                }
            }
            else
            {
                var movedViewport = new Rect(0, FinalVerticalOffset, 0, FinalVerticalOffset + viewport.Height);
                if (itemRect.Y > movedViewport.Y && itemRect.Y + itemHeight < movedViewport.Height)
                {
                    return rectangle;
                }
                else if (itemRect.Y > movedViewport.Y && itemRect.Y + itemHeight > movedViewport.Height && itemRect.Y < movedViewport.Height)
                {
                    LineDown();
                    return rectangle;
                }
                else if (itemRect.Y < movedViewport.Y && itemRect.Y + itemHeight > movedViewport.Y)
                {
                    LineUp();
                    return rectangle;
                }
            }

            return rectangle;
        }

        public void LineLeft()
        {
            if (SmoothScrollEnabled)
            {
                BeginAnimation(HorizontalOffset, FinalHorizontalOffset - itemWidth, AnimationLength, HorizontalOffsetProperty);
            }
            else
            {
                SetHorizontalOffset(HorizontalOffset - itemWidth);
            }
        }

        public void LineRight()
        {
            if (SmoothScrollEnabled)
            {
                BeginAnimation(HorizontalOffset, FinalHorizontalOffset + itemWidth, AnimationLength, HorizontalOffsetProperty);
            }
            else
            {
                SetHorizontalOffset(HorizontalOffset + itemWidth);
            }
        }

        public void LineUp()
        {
            if (SmoothScrollEnabled)
            {
                BeginAnimation(VerticalOffset, FinalVerticalOffset - itemHeight, AnimationLength, VerticalOffsetProperty);
            }
            else
            {
                SetVerticalOffset(VerticalOffset - itemHeight);
            }
        }

        public void LineDown()
        {
            if (SmoothScrollEnabled)
            {
                BeginAnimation(VerticalOffset, FinalVerticalOffset + itemHeight, AnimationLength, VerticalOffsetProperty);
            }
            else
            {
                SetVerticalOffset(VerticalOffset + itemHeight);
            }
        }

        public void MouseWheelDown()
        {
        }

        public void MouseWheelLeft()
        {
        }

        public void MouseWheelRight()
        {
        }

        public void MouseWheelUp()
        {
        }

        public void PageLeft()
        {
            var currentOffset = FinalHorizontalOffset;
            StopScrollAnimation();
            SetHorizontalOffset(currentOffset - (itemWidth * Columns));
        }

        public void PageRight()
        {
            var currentOffset = FinalHorizontalOffset;
            StopScrollAnimation();
            SetHorizontalOffset(currentOffset + (itemWidth * Columns));
        }

        public void PageUp()
        {
            if (UseHorizontalLayout)
            {
                PageLeft();
            }
            else
            {
                var currentOffset = FinalVerticalOffset;
                StopScrollAnimation();
                SetVerticalOffset(currentOffset - (itemHeight * Rows));
            }
        }

        public void PageDown()
        {
            if (UseHorizontalLayout)
            {
                PageRight();
            }
            else
            {
                var currentOffset = FinalVerticalOffset;
                StopScrollAnimation();
                SetVerticalOffset(currentOffset + (itemHeight * Rows));
            }
        }

        #endregion IScrollInfo
    }
}
