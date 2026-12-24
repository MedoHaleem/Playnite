using Playnite.Converters;
using Playnite.Extensions.Markup;
using Playnite.SDK;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Playnite
{
    public class MenuHelpers
    {
        private const int maxCachedIcons = 200;
        private const int maxCachedIconPixels = 256 * 256;
        private static readonly ConcurrentDictionary<string, (DateTime modified, BitmapSource bitmap)> iconCache =
            new ConcurrentDictionary<string, (DateTime modified, BitmapSource bitmap)>(StringComparer.OrdinalIgnoreCase);

        // Menus are generated again every time they are opened and add-ons use the same icon for many items.
        private static BitmapSource GetBitmap(string path)
        {
            if (path.IsNullOrEmpty())
            {
                return null;
            }

            // Add-ons can replace their icons any time.
            var modified = System.IO.File.GetLastWriteTimeUtc(path);
            if (iconCache.TryGetValue(path, out var cached) && cached.modified == modified)
            {
                return cached.bitmap;
            }

            var bitmap = BitmapExtensions.BitmapFromFile(path);
            if (bitmap?.IsFrozen == true && bitmap.PixelWidth * bitmap.PixelHeight <= maxCachedIconPixels)
            {
                if (iconCache.Count >= maxCachedIcons)
                {
                    iconCache.Clear();
                }

                iconCache[path] = (modified, bitmap);
            }

            return bitmap;
        }

        private static System.Windows.Controls.Image GetImage(string path, double height, double width)
        {
            var image = GetBitmap(path).ToImage();
            image.Height = height;
            image.Width = width;
            return image;
        }

        public static object GetIcon(string iconName, double imageHeight = 16, double imageWidth = 16)
        {
            if (iconName.IsNullOrEmpty())
            {
                return null;
            }

            var resource = ResourceProvider.GetResource(iconName);
            if (resource != null)
            {
                if (resource is string stringIcon)
                {
                    return GetImage(ThemeFile.GetFilePath(stringIcon), imageHeight, imageWidth);
                }
                else if (resource is BitmapImage bitmap)
                {
                    var image = new System.Windows.Controls.Image() { Source = bitmap };
                    RenderOptions.SetBitmapScalingMode(image, RenderOptions.GetBitmapScalingMode(bitmap));
                    return image;
                }
                else if (resource is TextBlock textIcon)
                {
                    var text = new TextBlock
                    {
                        Text = textIcon.Text,
                        FontFamily = textIcon.FontFamily,
                        FontStyle = textIcon.FontStyle
                    };

                    if (textIcon.ReadLocalValue(TextBlock.ForegroundProperty) != DependencyProperty.UnsetValue)
                    {
                        text.Foreground = textIcon.Foreground;
                    }

                    return text;
                }
            }
            else if (System.IO.File.Exists(iconName))
            {
                return GetBitmap(iconName)?.ToImage();
            }
            else
            {
                var themeFile = ThemeFile.GetFilePath(iconName);
                if (themeFile != null)
                {
                    return GetImage(themeFile, imageHeight, imageWidth);
                }
            }

            return null;
        }

        public static MenuItem GenerateMenuParents(Dictionary<string, MenuItem> existingItems, string menuSection, ItemCollection root, int startIndex = -1)
        {
            var sections = menuSection.Split(new char[] { '|' }, StringSplitOptions.RemoveEmptyEntries).Select(a => a.Trim()).ToArray();
            var current = "";
            MenuItem prev = null;
            for (int i = 0; i < sections.Length; i++)
            {
                var sec = sections[i];
                current += sec;
                if (existingItems.TryGetValue(current, out var menuItem))
                {
                }
                else
                {
                    menuItem = new MenuItem { Header = sec };
                    existingItems.Add(current, menuItem);
                    if (i == 0)
                    {
                        if (startIndex >= 0)
                        {
                            root.Insert(startIndex, menuItem);
                        }
                        else
                        {
                            root.Add(menuItem);
                        }
                    }

                    if (prev != null)
                    {
                        prev.Items.Add(menuItem);
                    }
                }

                prev = menuItem;
                if (i == sections.Length - 1)
                {
                    return menuItem;
                }
            }

            return null;
        }

        public static void SetEnumBinding(
            MenuItem target,
            string bindingPath,
            object bindingSource,
            object bindingEnum)
        {
            BindingOperations.SetBinding(target, MenuItem.IsCheckedProperty,
                new Binding
                {
                    Source = bindingSource,
                    Path = new PropertyPath(bindingPath),
                    Converter = new EnumToBooleanConverter(),
                    ConverterParameter = bindingEnum
                });
        }

        public static void PopulateEnumOptions<T>(
            ItemCollection parent,
            string bindingPath,
            object bindingSource,
            bool sorted = false,
            List<T> ignoreValues = null) where T : Enum
        {
            var values = Enum.GetValues(typeof(T)).Cast<T>();
            if (sorted)
            {
                values = values.OrderBy(a => a.GetDescription());
            }

            foreach (T value in values)
            {
                if (ignoreValues?.Contains(value) == true)
                {
                    continue;
                }

                var headerText = value.GetDescription();
                if (value is Dock dock)
                {
                    headerText = DockToStringConverter.GetString(dock);
                }

                var item = new MenuItem
                {
                    Header = headerText,
                    IsCheckable = true
                };

                SetEnumBinding(item, bindingPath, bindingSource, value);
                parent.Add(item);
            }
        }
    }
}
