using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Playnite.Behaviors
{
    public sealed class ScrollVelocityTracker
    {
        private const double IdleResetThresholdSeconds = 0.25;
        private long lastTimestampTicks;
        private bool hasTimestamp;

        public double VelocityPixelsPerSecond { get; private set; }
        public int ScrollDirection { get; private set; }

        public double RecordScroll(double deltaOffset, double elapsedSeconds)
        {
            if (deltaOffset == 0)
            {
                VelocityPixelsPerSecond = 0;
                ScrollDirection = 0;
                return 0;
            }

            if (elapsedSeconds > IdleResetThresholdSeconds)
            {
                VelocityPixelsPerSecond = 0;
                ScrollDirection = 0;
                return 0;
            }

            if (elapsedSeconds <= 0)
            {
                ScrollDirection = deltaOffset > 0 ? 1 : -1;
                return VelocityPixelsPerSecond;
            }

            VelocityPixelsPerSecond = deltaOffset / elapsedSeconds;
            ScrollDirection = deltaOffset > 0 ? 1 : -1;
            return VelocityPixelsPerSecond;
        }

        public double RecordScroll(double deltaOffset)
        {
            long now = Stopwatch.GetTimestamp();
            if (!hasTimestamp)
            {
                lastTimestampTicks = now;
                hasTimestamp = true;
                if (deltaOffset == 0)
                {
                    VelocityPixelsPerSecond = 0;
                    ScrollDirection = 0;
                }
                else
                {
                    ScrollDirection = deltaOffset > 0 ? 1 : -1;
                }

                return VelocityPixelsPerSecond;
            }

            double dt = (double)(now - lastTimestampTicks) / Stopwatch.Frequency;
            lastTimestampTicks = now;
            return RecordScroll(deltaOffset, dt);
        }

        public void Reset()
        {
            lastTimestampTicks = 0;
            hasTimestamp = false;
            VelocityPixelsPerSecond = 0;
            ScrollDirection = 0;
        }
    }

    public class ScrollAnimationData
    {
        private readonly ScrollViewer scroller;
        private readonly ScrollVelocityTracker velocityTracker = new ScrollVelocityTracker();
        private double durationSeconds;
        private long lastRenderTicks;
        private double lastAppliedOffset;
        private bool hasAppliedOffset;
        private bool isRenderingSubscribed;
        private bool isScrollChangedSubscribed;
        private bool isLifecycleSubscribed;

        public bool IsAnimating { get; private set; }
        public FrameworkElement ScrollOwner { get; set; }
        public double TargetOffset { get; set; }
        public Storyboard Storyboard { get; private set; }
        public DoubleAnimation Animation { get; private set; }

        public ScrollAnimationData(ScrollViewer scroller, FrameworkElement owner)
        {
            this.scroller = scroller;
            ScrollOwner = owner;
            Animation = new DoubleAnimation();
        }

        internal void Hook()
        {
            if (scroller == null)
            {
                return;
            }

            if (!isScrollChangedSubscribed)
            {
                scroller.ScrollChanged += Scroller_ScrollChanged;
                isScrollChangedSubscribed = true;
            }

            if (!isLifecycleSubscribed)
            {
                scroller.Loaded += Scroller_Loaded;
                scroller.Unloaded += Scroller_Unloaded;
                isLifecycleSubscribed = true;
            }
        }

        internal void Unhook()
        {
            StopAnimation();
            velocityTracker.Reset();

            if (scroller != null)
            {
                if (isScrollChangedSubscribed)
                {
                    scroller.ScrollChanged -= Scroller_ScrollChanged;
                    isScrollChangedSubscribed = false;
                }

                if (isLifecycleSubscribed)
                {
                    scroller.Loaded -= Scroller_Loaded;
                    scroller.Unloaded -= Scroller_Unloaded;
                    isLifecycleSubscribed = false;
                }
            }
        }

        private void Scroller_Loaded(object sender, RoutedEventArgs e)
        {
            if (scroller != null && !isScrollChangedSubscribed && ReferenceEquals(ScrollViewerBehaviours.GetScrollData(scroller), this))
            {
                scroller.ScrollChanged += Scroller_ScrollChanged;
                isScrollChangedSubscribed = true;
            }
        }

        private void Scroller_Unloaded(object sender, RoutedEventArgs e)
        {
            StopAnimation();
            velocityTracker.Reset();

            if (scroller != null && isScrollChangedSubscribed)
            {
                scroller.ScrollChanged -= Scroller_ScrollChanged;
                isScrollChangedSubscribed = false;
            }
        }

        private void Scroller_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (Math.Abs(e.VerticalChange) > 0)
            {
                if (IsAnimating && hasAppliedOffset && Math.Abs(e.VerticalOffset - lastAppliedOffset) > 1.0)
                {
                    StopAnimation();
                    TargetOffset = e.VerticalOffset;
                }

                var velocity = velocityTracker.RecordScroll(e.VerticalChange);
                AsyncImageLoader.NotifyScrollVelocity(velocity);
            }
        }

        public void BeginAnimation(double to, TimeSpan speed)
        {
            if (scroller == null)
            {
                return;
            }

            TargetOffset = to;
            durationSeconds = speed.TotalSeconds;
            if (!isRenderingSubscribed)
            {
                lastRenderTicks = Stopwatch.GetTimestamp();
                lastAppliedOffset = scroller.VerticalOffset;
                hasAppliedOffset = true;
                CompositionTarget.Rendering += OnRendering;
                isRenderingSubscribed = true;
            }

            IsAnimating = true;
        }

        private void StopAnimation()
        {
            IsAnimating = false;
            hasAppliedOffset = false;
            if (isRenderingSubscribed)
            {
                CompositionTarget.Rendering -= OnRendering;
                isRenderingSubscribed = false;
            }
        }

        private void OnRendering(object sender, EventArgs e)
        {
            if (!IsAnimating || scroller == null)
            {
                StopAnimation();
                return;
            }

            long now = Stopwatch.GetTimestamp();
            double dt = (double)(now - lastRenderTicks) / Stopwatch.Frequency;
            lastRenderTicks = now;

            double current = scroller.VerticalOffset;
            double target = Math.Max(0, Math.Min(TargetOffset, scroller.ScrollableHeight));
            double next = ScrollViewerBehaviours.ComputeSmoothScrollStep(current, target, dt, durationSeconds);

            lastAppliedOffset = next;
            hasAppliedOffset = true;
            scroller.ScrollToVerticalOffset(next);

            if (Math.Abs(target - next) < 0.5)
            {
                TargetOffset = target;
                StopAnimation();
            }
        }
    }

    public class ScrollViewerBehaviours
    {
        public static double ComputeSmoothScrollStep(double current, double target, double dtSeconds, double durationSeconds)
        {
            if (Math.Abs(target - current) < 0.5 || durationSeconds <= 0)
            {
                return target;
            }

            var dt = Math.Min(Math.Max(dtSeconds, 0.001), 0.05);
            var tau = Math.Max(0.015, durationSeconds * 0.28);
            var alpha = 1.0 - Math.Exp(-dt / tau);
            var next = current + (target - current) * alpha;
            if (Math.Abs(target - next) < 0.5)
            {
                return target;
            }

            return next;
        }
        // ---------------- VerticalOffset
        // This is "internal" property only, should NOT be used in any other place.
        public static DependencyProperty ScrollDataProperty = DependencyProperty.RegisterAttached(
            "ScrollData",
            typeof(ScrollAnimationData),
            typeof(ScrollViewerBehaviours),
            new PropertyMetadata(null));

        public static void SetScrollData(FrameworkElement target, ScrollAnimationData value)
        {
            target.SetValue(ScrollDataProperty, value);
        }

        public static ScrollAnimationData GetScrollData(FrameworkElement target)
        {
            return (ScrollAnimationData)target.GetValue(ScrollDataProperty);
        }

        // ---------------- VerticalOffset
        // This is "internal" property only, should NOT be used in any other place.
        // It's done this way so vertical offset can be driven by an animation.
        public static DependencyProperty VerticalOffsetProperty = DependencyProperty.RegisterAttached(
            "VerticalOffset",
            typeof(double),
            typeof(ScrollViewerBehaviours),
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
            if (target is ScrollViewer scrollViewer)
            {
                scrollViewer.ScrollToVerticalOffset((double)e.NewValue);
            }
        }

        // ---------------- ScrollAmount
        public static readonly DependencyProperty SensitivityProperty = DependencyProperty.RegisterAttached(
            "Sensitivity",
            typeof(double),
            typeof(ScrollViewerBehaviours),
            new PropertyMetadata(0.0));

        public static void SetSensitivity(DependencyObject obj, double value)
        {
            obj.SetValue(SensitivityProperty, value);
        }

        public static double GetSensitivity(DependencyObject obj)
        {
            return (double)obj.GetValue(SensitivityProperty);
        }

        // ---------------- TimeDuration
        public static DependencyProperty SpeedProperty = DependencyProperty.RegisterAttached(
            "Speed",
            typeof(TimeSpan),
            typeof(ScrollViewerBehaviours),
            new PropertyMetadata(new TimeSpan(0, 0, 0, 0, 250)));

        public static void SetSpeed(FrameworkElement target, TimeSpan value)
        {
            target.SetValue(SpeedProperty, value);
        }

        public static TimeSpan GetSpeed(FrameworkElement target)
        {
            return (TimeSpan)target.GetValue(SpeedProperty);
        }

        // ---------------- SmoothScrollEnabled
        public static DependencyProperty SmoothScrollEnabledProperty = DependencyProperty.RegisterAttached(
            "SmoothScrollEnabled",
            typeof(bool),
            typeof(ScrollViewerBehaviours),
            new PropertyMetadata(false));

        public static void SetSmoothScrollEnabled(FrameworkElement target, bool value)
        {
            target.SetValue(SmoothScrollEnabledProperty, value);
        }

        public static bool GetSmoothScrollEnabled(FrameworkElement target)
        {
            return (bool)target.GetValue(SmoothScrollEnabledProperty);
        }

        // ---------------- CustomScrollEnabled
        public static DependencyProperty CustomScrollEnabledProperty = DependencyProperty.RegisterAttached(
            "CustomScrollEnabled",
            typeof(bool),
            typeof(ScrollViewerBehaviours),
            new PropertyMetadata(false, OnCustomScrollEnabledChanged));

        public static void SetCustomScrollEnabled(FrameworkElement target, bool value)
        {
            target.SetValue(CustomScrollEnabledProperty, value);
        }

        public static bool GetCustomScrollEnabled(FrameworkElement target)
        {
            return (bool)target.GetValue(CustomScrollEnabledProperty);
        }

        private static void OnCustomScrollEnabledChanged(DependencyObject obj, DependencyPropertyChangedEventArgs args)
        {
            if (DesignerProperties.GetIsInDesignMode(obj))
            {
                return;
            }

            var control = (FrameworkElement)obj;
            if (obj is ScrollViewer scr)
            {
                SetScrollerEvents(control, scr, (bool)args.NewValue);
            }
            else
            {
                if (control.IsLoaded)
                {
                    var scroll = ElementTreeHelper.FindVisualChildren<ScrollViewer>(obj).FirstOrDefault();
                    if (scroll != null)
                    {
                        SetScrollerEvents(control, scroll, (bool)args.NewValue);
                    }
                }
                else
                {
                    void controlLoaded(object a, RoutedEventArgs e)
                    {
                        var ctrl = (FrameworkElement)a;
                        ctrl.Loaded -= controlLoaded;
                        var scroll = ElementTreeHelper.FindVisualChildren<ScrollViewer>(ctrl).FirstOrDefault();
                        if (scroll != null)
                        {
                            SetScrollerEvents(control, scroll, (bool)args.NewValue);
                        }
                    }

                    control.Loaded += controlLoaded;
                }
            }
        }

        private static void SetScrollerEvents(FrameworkElement owner, ScrollViewer scroller, bool hook)
        {
            var existing = GetScrollData(scroller);
            if (existing != null)
            {
                existing.Unhook();
            }

            scroller.PreviewMouseWheel -= PreviewMouseWheel;

            if (hook)
            {
                var data = new ScrollAnimationData(scroller, owner);
                SetScrollData(scroller, data);
                data.Hook();
                scroller.PreviewMouseWheel += PreviewMouseWheel;
            }
            else
            {
                SetScrollData(scroller, null);
            }
        }

        private static void PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
        {
            if (e.Handled)
            {
                return;
            }

            var scroll = sender as ScrollViewer;
            var scrollData = GetScrollData(scroll);
            if (scroll == null || scrollData == null)
            {
                return;
            }

            var mouseDelta = (double)e.Delta;
            var sensitivity = GetSensitivity(scrollData.ScrollOwner);
            if (scroll.ComputedVerticalScrollBarVisibility != Visibility.Visible)
            {
                return;
            }

            if (GetSmoothScrollEnabled(scrollData.ScrollOwner))
            {
                var targetOffset = scrollData.TargetOffset;
                if (!scrollData.IsAnimating)
                {
                    targetOffset = scroll.VerticalOffset;
                }

                var newOffset = targetOffset - (mouseDelta * sensitivity);
                if (newOffset < 0)
                {
                    newOffset = 0;
                }
                if (newOffset > scroll.ScrollableHeight)
                {
                    newOffset = scroll.ScrollableHeight;
                }

                scrollData.BeginAnimation(newOffset, GetSpeed(scrollData.ScrollOwner));
            }
            else
            {
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset - e.Delta * sensitivity);
            }

            e.Handled = true;
        }
    }
}
