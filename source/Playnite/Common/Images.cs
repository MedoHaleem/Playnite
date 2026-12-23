using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Media;
using System.IO;
using Playnite.SDK;
using Playnite.Common.Media.Icons;
using System.Drawing.Imaging;
using ImageMagick;

namespace Playnite.Common
{
    public class ImageProperties
    {
        public int Height { get; set; }
        public int Width { get; set; }
    }

    public class Images
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        public static Image GetImageFromResource(string path, string assemblyName, BitmapScalingMode scaling = BitmapScalingMode.HighQuality, double height = 16, double width = 16)
        {
            var image = new Image()
            {
                Source = new BitmapImage(new Uri($"pack://application:,,,/{assemblyName};component/" + path, UriKind.Absolute)),
                Height = height,
                Width = width
            };

            RenderOptions.SetBitmapScalingMode(image, scaling);
            return image;
        }

        public static Image GetImageFromFile(string path, BitmapScalingMode scaling = BitmapScalingMode.HighQuality, double height = 16, double width = 16)
        {
            var image = new Image()
            {
                Source = System.Drawing.Imaging.BitmapExtensions.BitmapFromFile(path),
                Height = height,
                Width = width
            };

            RenderOptions.SetBitmapScalingMode(image, scaling);
            return image;
        }

        public static Image GetEmptyImage(double height = 16, double width = 16)
        {
            return new Image()
            {
                Height = height,
                Width = width
            };
        }

        public static ImageProperties GetImageProperties(string imagePath)
        {
            try
            {
                using (var stream = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    return GetImageProperties(stream);
                }
            }
            catch (Exception e)
            {
                logger.Error(e, $"Failed to load image properties from file {imagePath}");
                return new ImageProperties();
            }
        }

        private static bool ReadExact(Stream stream, byte[] buffer, int count)
        {
            int offset = 0;
            while (offset < count)
            {
                int read = stream.Read(buffer, offset, count - offset);
                if (read <= 0)
                {
                    return false;
                }

                offset += read;
            }

            return true;
        }

        private static bool IsJpegSofMarker(int marker)
        {
            return (marker >= 0xC0 && marker <= 0xC3)
                || (marker >= 0xC5 && marker <= 0xC7)
                || (marker >= 0xC9 && marker <= 0xCB)
                || (marker >= 0xCD && marker <= 0xCF);
        }

        public static bool TryReadImageDimensionsFast(Stream stream, out int width, out int height)
        {
            width = 0;
            height = 0;

            if (stream == null || !stream.CanRead || !stream.CanSeek)
            {
                return false;
            }

            try
            {
                stream.Seek(0, SeekOrigin.Begin);
                var header = new byte[26];
                int headerRead = 0;
                while (headerRead < header.Length)
                {
                    int read = stream.Read(header, headerRead, header.Length - headerRead);
                    if (read <= 0)
                    {
                        break;
                    }

                    headerRead += read;
                }

                if (headerRead < 2)
                {
                    return false;
                }

                // PNG: 89 50 4E 47 0D 0A 1A 0A, IHDR width@16, height@20 (big-endian)
                if (headerRead >= 24 &&
                    header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47 &&
                    header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A &&
                    header[12] == 0x49 && header[13] == 0x48 && header[14] == 0x44 && header[15] == 0x52)
                {
                    int w = (header[16] << 24) | (header[17] << 16) | (header[18] << 8) | header[19];
                    int h = (header[20] << 24) | (header[21] << 16) | (header[22] << 8) | header[23];
                    if (w > 0 && h > 0)
                    {
                        width = w;
                        height = h;
                        return true;
                    }

                    return false;
                }

                // GIF: GIF87a / GIF89a, width@6, height@8 (little-endian uint16)
                if (headerRead >= 10 &&
                    header[0] == (byte)'G' && header[1] == (byte)'I' && header[2] == (byte)'F' &&
                    header[3] == (byte)'8' && (header[4] == (byte)'7' || header[4] == (byte)'9') &&
                    header[5] == (byte)'a')
                {
                    int w = header[6] | (header[7] << 8);
                    int h = header[8] | (header[9] << 8);
                    if (w > 0 && h > 0)
                    {
                        width = w;
                        height = h;
                        return true;
                    }

                    return false;
                }

                // BMP: BM, headerSize@14 >= 40 -> width@18, height@22 (little-endian int32)
                if (headerRead >= 26 && header[0] == (byte)'B' && header[1] == (byte)'M')
                {
                    int dibSize = header[14] | (header[15] << 8) | (header[16] << 16) | (header[17] << 24);
                    if (dibSize >= 40)
                    {
                        int w = header[18] | (header[19] << 8) | (header[20] << 16) | (header[21] << 24);
                        int rawH = header[22] | (header[23] << 8) | (header[24] << 16) | (header[25] << 24);
                        if (w > 0 && rawH != 0 && rawH != int.MinValue)
                        {
                            width = w;
                            height = Math.Abs(rawH);
                            return true;
                        }
                    }

                    return false;
                }

                // JPEG: FF D8 followed by marker segments
                if (header[0] == 0xFF && header[1] == 0xD8)
                {
                    stream.Seek(2, SeekOrigin.Begin);
                    var segBuf = new byte[7];
                    while (true)
                    {
                        int prefix = stream.ReadByte();
                        if (prefix != 0xFF)
                        {
                            return false;
                        }

                        int marker;
                        do
                        {
                            marker = stream.ReadByte();
                            if (marker == -1)
                            {
                                return false;
                            }
                        }
                        while (marker == 0xFF);

                        if (marker == 0x00)
                        {
                            return false;
                        }

                        if (marker == 0xDA || marker == 0xD9)
                        {
                            // SOS or EOI reached before any SOF marker
                            return false;
                        }

                        // Standalone markers without length field (TEM, RST0..RST7, SOI)
                        if (marker == 0x01 || marker == 0xD8 || (marker >= 0xD0 && marker <= 0xD7))
                        {
                            continue;
                        }

                        if (IsJpegSofMarker(marker))
                        {
                            if (!ReadExact(stream, segBuf, 7))
                            {
                                return false;
                            }

                            int segLen = (segBuf[0] << 8) | segBuf[1];
                            if (segLen < 7)
                            {
                                return false;
                            }

                            int h = (segBuf[3] << 8) | segBuf[4];
                            int w = (segBuf[5] << 8) | segBuf[6];
                            if (w > 0 && h > 0)
                            {
                                width = w;
                                height = h;
                                return true;
                            }

                            return false;
                        }

                        if (!ReadExact(stream, segBuf, 2))
                        {
                            return false;
                        }

                        int length = (segBuf[0] << 8) | segBuf[1];
                        if (length < 2)
                        {
                            return false;
                        }

                        long skip = length - 2;
                        if (stream.Position + skip > stream.Length)
                        {
                            return false;
                        }

                        if (skip > 0)
                        {
                            stream.Seek(skip, SeekOrigin.Current);
                        }
                    }
                }

                return false;
            }
            catch
            {
                width = 0;
                height = 0;
                return false;
            }
            finally
            {
                if (stream.CanSeek)
                {
                    stream.Seek(0, SeekOrigin.Begin);
                }
            }
        }

        public static ImageProperties GetImageProperties(Stream imageStream)
        {
            try
            {
                imageStream.Seek(0, SeekOrigin.Begin);
                if (TryReadImageDimensionsFast(imageStream, out var width, out var height))
                {
                    return new ImageProperties
                    {
                        Height = height,
                        Width = width,
                    };
                }

                imageStream.Seek(0, SeekOrigin.Begin);
                if (BitmapExtensions.IsFormatForImageMagickDecode(imageStream))
                {
                    imageStream.Seek(0, SeekOrigin.Begin);
                    var info = new MagickImageInfo(imageStream);
                    return new ImageProperties
                    {
                        Height = (int)info.Height,
                        Width = (int)info.Width,
                    };
                }

                imageStream.Seek(0, SeekOrigin.Begin);
                var decoder = BitmapDecoder.Create(imageStream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.Default);
                if (decoder.Frames.HasItems())
                {
                    return new ImageProperties
                    {
                        Height = decoder.Frames.Max(a => a.PixelHeight),
                        Width = decoder.Frames.Max(a => a.PixelWidth),
                    };
                }
                else
                {
                    logger.Warn("Images stream has no frames.");
                    return new ImageProperties();
                }
            }
            catch (Exception e)
            {
                logger.Error(e, "Failed to load image properties from stream.");
                return new ImageProperties();
            }
        }

        /// <summary>
        /// Converts file to an image file.
        /// </summary>
        /// <param name="imagePath"></param>
        /// <param name="outFileRoot">Resulting file name without extension.</param>
        /// <returns>File path to converted image if conversion was successful or original path if file is alreadny an image.</returns>
        public static string ConvertToCompatibleFormat(string imagePath, string outFileRoot)
        {
            if (imagePath.IsNullOrEmpty() || !File.Exists(imagePath))
            {
                return null;
            }

            FileSystem.CreateDirectory(Path.GetDirectoryName(outFileRoot));
            if (imagePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                var icoPath = outFileRoot + ".ico";
                if (IconExtractor.ExtractMainIconFromFile(imagePath, icoPath))
                {
                    return icoPath;
                }
                else
                {
                    return null;
                }
            }
            else if (imagePath.EndsWith(".tga", StringComparison.OrdinalIgnoreCase))
            {
                var pngPath = outFileRoot + ".png";
                try
                {
                    File.WriteAllBytes(pngPath, BitmapExtensions.TgaToBitmap(imagePath).ToPngArray());
                    return pngPath;
                }
                catch (Exception e)
                {
                    logger.Error(e, $"Failed to covert {imagePath} to png.");
                    return null;
                }
            }

            return imagePath;
        }
    }
}
