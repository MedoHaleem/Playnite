using PhotoSauce.MagicScaler;
using Playnite;
using Playnite.Common;
using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageMagick;
using TGASharpLib;

namespace System.Drawing.Imaging
{
    public class BitmapLoadProperties: IEquatable<BitmapLoadProperties>
    {
        public ImageLoadScaling Scaling { get; set; } = ImageLoadScaling.BitmapDotNet;
        public DpiScale? DpiScale { get; set; }
        public int MaxDecodePixelWidth { get; set; } = 0;
        public int MaxDecodePixelHeight { get; set; } = 0;
        public int DpiAwareMaxDecodePixelWidth =>
            DpiScale == null ? MaxDecodePixelWidth : (int)Math.Round(MaxDecodePixelWidth * DpiScale.Value.DpiScaleX);
        public int DpiAwareMaxDecodePixelHeight =>
            DpiScale == null ? MaxDecodePixelHeight : (int)Math.Round(MaxDecodePixelHeight * DpiScale.Value.DpiScaleY);
        public string Source { get; set; }

        public BitmapLoadProperties(int decodePixelWidth, int decodePixelHeight)
        {
            MaxDecodePixelWidth = decodePixelWidth;
            MaxDecodePixelHeight = decodePixelHeight;
        }

        public BitmapLoadProperties(int decodePixelWidth, int decodePixelHeight, DpiScale? dpiScale) : this(decodePixelWidth, decodePixelHeight)
        {
            DpiScale = dpiScale;
        }

        public BitmapLoadProperties(int decodePixelWidth, int decodePixelHeight, DpiScale? dpiScale, ImageLoadScaling scaling) : this(decodePixelWidth, decodePixelHeight, dpiScale)
        {
            Scaling = scaling;
        }

        public bool Equals(BitmapLoadProperties other)
        {
            if (other is null)
            {
                return false;
            }

            if (!Nullable.Equals(DpiScale, other.DpiScale))
            {
                return false;
            }

            if (MaxDecodePixelWidth != other.MaxDecodePixelWidth)
            {
                return false;
            }

            if (MaxDecodePixelHeight != other.MaxDecodePixelHeight)
            {
                return false;
            }

            if (!string.Equals(Source, other.Source, StringComparison.Ordinal))
            {
                return false;
            }

            if (Scaling != other.Scaling)
            {
                return false;
            }

            return true;
        }

        public override bool Equals(object obj) => Equals(obj as BitmapLoadProperties);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + MaxDecodePixelWidth;
                hash = hash * 31 + MaxDecodePixelHeight;
                hash = hash * 31 + (DpiScale?.GetHashCode() ?? 0);
                hash = hash * 31 + (Source != null ? StringComparer.Ordinal.GetHashCode(Source) : 0);
                hash = hash * 31 + (int)Scaling;
                return hash;
            }
        }

        public static bool operator ==(BitmapLoadProperties obj1, BitmapLoadProperties obj2)
        {
            if (obj1 is null && obj2 is null)
            {
                return true;
            }
            else
            {
                return obj1?.Equals(obj2) == true;
            }
        }

        public static bool operator !=(BitmapLoadProperties obj1, BitmapLoadProperties obj2)
        {
            return !(obj1 == obj2);
        }

        public override string ToString()
        {
            return $"{MaxDecodePixelWidth}x{MaxDecodePixelHeight};{DpiScale?.DpiScaleX}x{DpiScale?.DpiScaleY};{Source};{Scaling}";
        }
    }

    public static partial class BitmapExtensions
    {
        private static ILogger logger = LogManager.GetLogger();
        private static readonly byte[] webpSig = "WEBP"u8.ToArray();
        // Apparently both ftypavif and ftypmif1 can appear in avif encoded images
        private static readonly byte[] avif1 = "ftypavif"u8.ToArray();
        private static readonly byte[] avif2 = "ftypmif1"u8.ToArray();
        // https://github.com/ImageMagick/jpeg-xl/blob/main/doc/format_overview.md#file-format
        private static readonly byte[] jpegxl1 = [0x00, 0x00, 0x00, 0x0C, 0x4A, 0x58, 0x4C, 0x20, 0x0D, 0x0A, 0x87, 0x0A];
        private static readonly byte[] jpegxl2 = [0xFF, 0x0A];

        public static BitmapSource CreateSourceFromURI(Uri imageUri)
        {
            return CreateSourceFromURI(imageUri.LocalPath);
        }

        public static BitmapSource CreateSourceFromURI(string imageUri)
        {
            return BitmapFromFile(imageUri);
        }

        public static byte[] ToPngArray(this BitmapImage image)
        {
            return ToPngArray((BitmapSource)image);
        }

        public static byte[] ToPngArray(this BitmapSource image)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var stream = new MemoryStream())
            {
                encoder.Save(stream);
                return stream.ToArray();
            }
        }

        public static BitmapSource GetClone(this BitmapSource image, BitmapLoadProperties loadProperties = null)
        {
            var encoder = new BmpBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var stream = new MemoryStream())
            {
                encoder.Save(stream);
                return BitmapExtensions.BitmapFromStream(stream, loadProperties);
            }
        }

        public static Windows.Controls.Image ToImage(this BitmapSource bitmap, BitmapScalingMode scaling = BitmapScalingMode.Fant)
        {
            var image = new Windows.Controls.Image()
            {
                Source = bitmap
            };

            RenderOptions.SetBitmapScalingMode(image, scaling);
            return image;
        }

        public static BitmapSource BitmapFromFile(string imagePath, BitmapLoadProperties loadProperties = null)
        {
            try
            {
                using (var memStream = FileSystem.ReadFileToMemoryStreamSafe(imagePath))
                {
                    return BitmapFromStream(memStream, loadProperties);
                }
            }
            catch (Exception e)
            {
                logger.Error(e, $"Failed to create bitmap from file {imagePath}.");
                return null;
            }
        }

        private static bool MatchesAt(byte[] buffer, int offset, byte[] signature)
        {
            for (int i = 0; i < signature.Length; i++)
            {
                if (buffer[offset + i] != signature[i])
                {
                    return false;
                }
            }

            return true;
        }

        public static bool IsFormatForImageMagickDecode(Stream stream)
        {
            if (stream == null || !stream.CanSeek || stream.Length < 12)
                return false;

            stream.Seek(0, SeekOrigin.Begin);
            var buffer = new byte[12];
            int totalRead = 0;
            while (totalRead < 12)
            {
                int read = stream.Read(buffer, totalRead, 12 - totalRead);
                if (read <= 0)
                    return false;
                totalRead += read;
            }

            // WEBP (bytes 8..11)
            if (MatchesAt(buffer, 8, webpSig))
                return true;

            // AVIF (bytes 4..11)
            if (MatchesAt(buffer, 4, avif1) || MatchesAt(buffer, 4, avif2))
                return true;

            // JPEG XL (bytes 0..11 or 0..1)
            if (MatchesAt(buffer, 0, jpegxl1) || MatchesAt(buffer, 0, jpegxl2))
                return true;

            return false;
        }

        public static BitmapSource HtmlComponentImageLoader(Stream stream)
        {
            if (IsFormatForImageMagickDecode(stream))
                return BitmapFromStreamImageMagick(stream);

            // This is exactly how HTML renderer loads them by default, for compatbility reasons.
            // With an exception of IgnoreColorProfile, which speeds up image decode and doesn't really matter for our use case.
            stream.Seek(0, SeekOrigin.Begin);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.StreamSource = stream;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }

        public static BitmapSource BitmapFromStreamImageMagick(Stream stream, BitmapLoadProperties loadProperties = null)
        {
            stream.Seek(0, SeekOrigin.Begin);
            using (var mImage = new MagickImage(stream))
            {
                if (loadProperties != null && loadProperties.Scaling != ImageLoadScaling.None)
                {
                    var targetW = loadProperties.DpiAwareMaxDecodePixelWidth;
                    var targetH = loadProperties.DpiAwareMaxDecodePixelHeight;
                    var widthConstrained = targetW > 0 && mImage.Width > (uint)targetW;
                    var heightConstrained = targetH > 0 && mImage.Height > (uint)targetH;
                    if (widthConstrained || heightConstrained)
                    {
                        uint resizeW = widthConstrained ? (uint)targetW : 0;
                        uint resizeH = heightConstrained ? (uint)targetH : 0;
                        mImage.Thumbnail(resizeW, resizeH);
                    }
                }

                var image = mImage.ToBitmapSource();
                image.Freeze();
                return image;
            }
        }

        public static BitmapSource BitmapFromStream(Stream stream, BitmapLoadProperties loadProperties = null)
        {
            // Have to call .Freeze() on sources created here otherwise images decoded from non-UI
            // thread won't load on UI thread.
            try
            {
                // For webp and avif primarily, since Windows' decoder doesn't work properly with some files.
                // Primary example being images in Steam store's game descriptions.
                if (IsFormatForImageMagickDecode(stream))
                    return BitmapFromStreamImageMagick(stream, loadProperties);

                MemoryStream tempStream = null;
                var needsScalingCheck = loadProperties != null
                    && loadProperties.Scaling != ImageLoadScaling.None
                    && (loadProperties.MaxDecodePixelWidth > 0 || loadProperties.MaxDecodePixelHeight > 0);

                var bitmap = new BitmapImage();
                bitmap.BeginInit();

                if (needsScalingCheck)
                {
                    int imgWidth;
                    int imgHeight;
                    if (!Images.TryReadImageDimensionsFast(stream, out imgWidth, out imgHeight))
                    {
                        stream.Seek(0, SeekOrigin.Begin);
                        var properties = Images.GetImageProperties(stream);
                        imgWidth = properties.Width;
                        imgHeight = properties.Height;
                    }

                    var targetW = loadProperties.DpiAwareMaxDecodePixelWidth;
                    var targetH = loadProperties.DpiAwareMaxDecodePixelHeight;
                    var widthConstrained = targetW > 0 && imgWidth > targetW;
                    var heightConstrained = targetH > 0 && imgHeight > targetH;

                    if (widthConstrained || heightConstrained)
                    {
                        if (loadProperties.Scaling == ImageLoadScaling.BitmapDotNet)
                        {
                            if (widthConstrained && heightConstrained)
                            {
                                if ((double)targetW / imgWidth <= (double)targetH / imgHeight)
                                {
                                    bitmap.DecodePixelWidth = targetW;
                                }
                                else
                                {
                                    bitmap.DecodePixelHeight = targetH;
                                }
                            }
                            else if (widthConstrained)
                            {
                                bitmap.DecodePixelWidth = targetW;
                            }
                            else
                            {
                                bitmap.DecodePixelHeight = targetH;
                            }
                        }
                        else if (loadProperties.Scaling == ImageLoadScaling.Custom)
                        {
                            var settings = new ProcessImageSettings
                            {
                                SaveFormat = FileFormat.Bmp,
                                Sharpen = false
                            };

                            if (widthConstrained)
                            {
                                settings.Width = targetW;
                            }

                            if (heightConstrained)
                            {
                                settings.Height = targetH;
                            }

                            stream.Seek(0, SeekOrigin.Begin);
                            tempStream = new MemoryStream();
                            // MagicImage can't run on UI thread.
                            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
                            {
                                Task.Run(() => MagicImageProcessor.ProcessImage(stream, tempStream, settings)).Wait();
                            }
                            else
                            {
                                MagicImageProcessor.ProcessImage(stream, tempStream, settings);
                            }

                            tempStream.Seek(0, SeekOrigin.Begin);
                        }
                    }
                }

                if (tempStream == null)
                {
                    stream.Seek(0, SeekOrigin.Begin);
                }

                bitmap.StreamSource = tempStream ?? stream;
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bitmap.EndInit();
                bitmap.Freeze();
                tempStream?.Dispose();
                return bitmap;
            }
            catch (Exception e)
            {
                logger.Error(e, "Failed to create bitmap from stream.");
                return null;
            }
        }

        public static long GetSizeInMemory(this BitmapSource image)
        {
            try
            {
                return Convert.ToInt64(image.PixelHeight * image.PixelWidth * 4);
            }
            catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
            {
                logger.Error(e, "Failed to get image size from bitmap.");
                return 0;
            }
        }

        public static BitmapImage TgaToBitmap(TGA tga)
        {
            try
            {
                using (var tgaBitmap = tga.ToBitmap())
                {
                    using (var memory = new MemoryStream())
                    {
                        tgaBitmap.Save(memory, ImageFormat.Png);
                        memory.Position = 0;
                        var bitmapImage = new BitmapImage();
                        bitmapImage.BeginInit();
                        bitmapImage.StreamSource = memory;
                        bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
                        bitmapImage.EndInit();
                        bitmapImage.Freeze();
                        return bitmapImage;
                    }
                }
            }
            catch (Exception e)
            {
                logger.Error(e, $"Failed to create bitmap from TGA image.");
                return null;
            }
        }

        public static Bitmap ToBitmap(this BitmapImage bitmapImage)
        {
            using (MemoryStream outStream = new MemoryStream())
            {
                var enc = new BmpBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bitmapImage));
                enc.Save(outStream);
                Bitmap bitmap = new Bitmap(outStream);
                return new Bitmap(bitmap);
            }
        }

        public static BitmapImage TgaToBitmap(string tgaPath)
        {
            return TgaToBitmap(new TGA(tgaPath));
        }

        public static BitmapImage TgaToBitmap(byte[] tgaContent)
        {
            return TgaToBitmap(new TGA(tgaContent));
        }
    }
}
