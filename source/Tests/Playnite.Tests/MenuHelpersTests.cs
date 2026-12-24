using NUnit.Framework;
using Playnite.Common;
using Playnite.Plugins;
using System;
using System.IO;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Playnite.Tests
{
    [TestFixture, Apartment(ApartmentState.STA)]
    public class MenuHelpersTests
    {
        private static void CreateImage(string path, int size)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgr32, null, new byte[size * size * 4], size * 4)));
            using (var stream = File.Create(path))
            {
                encoder.Save(stream);
            }
        }

        [Test]
        public void IconFromFileTest()
        {
            using (var temp = TempDirectory.Create())
            {
                var path = Path.Combine(temp.TempPath, "icon.png");
                CreateImage(path, 16);
                var icon1 = (Image)MenuHelpers.GetIcon(path);
                var icon2 = (Image)MenuHelpers.GetIcon(path);
                Assert.AreNotSame(icon1, icon2, "Every menu item needs its own element");
                Assert.AreSame(icon1.Source, icon2.Source);
                Assert.AreEqual(16, ((BitmapSource)icon1.Source).PixelWidth);

                // Changed by an add-on
                CreateImage(path, 24);
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
                Assert.AreEqual(24, ((BitmapSource)((Image)MenuHelpers.GetIcon(path)).Source).PixelWidth);

                File.WriteAllText(path, "not an image");
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(2));
                Assert.IsNull(MenuHelpers.GetIcon(path));
            }
        }
    }
}
