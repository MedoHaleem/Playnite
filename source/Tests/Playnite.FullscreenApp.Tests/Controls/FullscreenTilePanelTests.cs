using NUnit.Framework;
using Playnite.Common;
using Playnite.FullscreenApp.Controls;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Playnite.FullscreenApp.Tests.Controls
{
    [TestFixture]
    [Apartment(ApartmentState.STA)]
    public class FullscreenTilePanelTests
    {
        [Test]
        public void LayoutTest()
        {
            var viewport = new Size(1000, 500);
            var panel = new FullscreenTilePanel()
            {
                Rows = 2,
                ItemAspectRatio = new AspectRatio(2 ,1)
            };

            panel.UpdateScrollInfo(viewport);            

            //Assert.AreEqual(200, panel.GetItemHeight());
            //Assert.AreEqual(400, panel.GetItemWidth());
            //Assert.AreEqual(2, panel.Columns);
            //Assert.AreEqual(100, panel.GetSideMargin());
        }

        private static void Wait(int milliseconds)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(milliseconds) };
            timer.Tick += (_, __) =>
            {
                timer.Stop();
                frame.Continue = false;
            };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }

        private static void WaitFor(Func<bool> condition)
        {
            var watch = Stopwatch.StartNew();
            while (!condition() && watch.ElapsedMilliseconds < 3000)
            {
                Wait(10);
            }
        }

        private static void TestScrolling(bool horizontal, Action<ListBox, FullscreenTilePanel, double> test)
        {
            var list = new ListBox
            {
                ItemsSource = Enumerable.Range(0, 600).ToList(),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                ItemsPanel = Xaml.FromString<ItemsPanelTemplate>(
                    "<ItemsPanelTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" " +
                    "xmlns:c=\"clr-namespace:Playnite.FullscreenApp.Controls;assembly=Playnite.FullscreenApp\">" +
                    $"<c:FullscreenTilePanel Rows=\"3\" Columns=\"4\" SmoothScrollEnabled=\"True\" UseHorizontalLayout=\"{horizontal}\" /></ItemsPanelTemplate>")
            };

            // Has to be a real window, animations don't run without one. It's placed outside of the screen.
            var window = new Window
            {
                Content = list,
                Width = 1200,
                Height = 800,
                Left = -10000,
                Top = 0,
                WindowStyle = WindowStyle.None,
                ShowActivated = false,
                ShowInTaskbar = false
            };

            try
            {
                window.Show();
                Wait(100);
                var panel = ElementTreeHelper.FindVisualChildren<FullscreenTilePanel>(list).First();
                test(list, panel, horizontal ? panel.GetItemWidth() : panel.GetItemHeight());
            }
            finally
            {
                window.Close();
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SmoothScrollKeepsAlignmentWhenInterrupted(bool horizontal)
        {
            TestScrolling(horizontal, (list, panel, lineSize) =>
            {
                double offset() => horizontal ? panel.HorizontalOffset : panel.VerticalOffset;
                void scroll(Action action, int count, double expectedLines, string message)
                {
                    for (var i = 0; i < count; i++)
                    {
                        action();
                        Wait(30);
                    }

                    bool isAtExpectedLine() => Math.Abs(offset() - (expectedLines * lineSize)) < 0.01;
                    WaitFor(isAtExpectedLine);
                    Wait(100); // To make sure that it stays there.
                    Assert.IsTrue(isAtExpectedLine(), $"{message}: expected line {expectedLines}, stopped at {offset() / lineSize}");
                }

                var forward = horizontal ? panel.LineRight : (Action)panel.LineDown;
                var back = horizontal ? panel.LineLeft : (Action)panel.LineUp;
                var pageForward = horizontal ? panel.PageRight : (Action)panel.PageDown;
                var pageBack = horizontal ? panel.PageLeft : (Action)panel.PageUp;
                var pageLines = horizontal ? panel.Columns : panel.Rows;
                scroll(forward, 10, 10, "forward");
                scroll(back, 4, 6, "back");
                scroll(() => { forward(); back(); forward(); }, 3, 9, "direction change");
                scroll(() => { forward(); Wait(30); pageForward(); }, 1, 10 + pageLines, "page forward");
                scroll(() => { back(); Wait(30); pageBack(); }, 1, 9, "page back");

                // Going over the edge can't result in the scroll being stuck there for the same number of lines.
                scroll(back, 12, 0, "start");
                scroll(() => { back(); back(); forward(); }, 1, 1, "start and forward");
            });
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SelectedItemStaysVisibleWithRepeatedNavigation(bool horizontal)
        {
            TestScrolling(horizontal, (list, panel, lineSize) =>
            {
                FrameworkElement container(int index) => list.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement;
                Point position(int index) => container(index).TransformToAncestor(list).Transform(new Point(0, 0));
                double linePosition(int index) => horizontal ? position(index).X : position(index).Y;
                var itemsPerLine = Enumerable.Range(0, 12).TakeWhile(a => container(a) != null && Math.Abs(linePosition(a) - linePosition(0)) < 1).Count();

                void navigate(int from, int to)
                {
                    for (var line = from; line != to; line += Math.Sign(to - from))
                    {
                        var next = (line + Math.Sign(to - from)) * itemsPerLine;
                        WaitFor(() => container(next) != null);
                        Assert.IsNotNull(container(next), $"List stopped before getting to item {next}.");
                        list.SelectedIndex = next;
                        container(next).BringIntoView();
                        Wait(60);
                    }

                    bool isSelectedVisible() => container(to * itemsPerLine) != null &&
                        linePosition(to * itemsPerLine) >= 0 &&
                        linePosition(to * itemsPerLine) + lineSize <= (horizontal ? list.ActualWidth : list.ActualHeight);
                    WaitFor(isSelectedVisible);
                    Wait(100); // To make sure that it stays there.
                    Assert.IsTrue(isSelectedVisible(), $"Item {to * itemsPerLine} is selected, but not visible.");
                }

                navigate(0, 30);
                navigate(30, 5);
            });
        }
    }
}
