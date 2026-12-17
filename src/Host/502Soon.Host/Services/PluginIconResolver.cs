using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Soon502.Harness.Abstractions;
using Soon502.UI.Kit;

namespace Soon502.Host.Services
{
    public static class PluginIconResolver
    {
        private static readonly ConcurrentDictionary<string, BitmapImage> Cache =
            new ConcurrentDictionary<string, BitmapImage>(StringComparer.OrdinalIgnoreCase);

        public static void ClearCache() => Cache.Clear();

        public static FrameworkElement CreateInstalledIcon(
            IEnumerable<PluginRuntimeInfo> allPlugins,
            string pluginOrWindowId,
            string iconGlyph,
            bool isDark,
            double size = 18)
        {
            var matched = FindPluginInfo(allPlugins, pluginOrWindowId);
            if (matched != null && !string.IsNullOrWhiteSpace(matched.InstallPath))
            {
                var img = TryLoadFromDirectory(matched.InstallPath, isDark);
                if (img != null) return MakeImageElement(img, size);
            }

            if (!string.IsNullOrWhiteSpace(iconGlyph) && File.Exists(iconGlyph))
            {
                var img = TryLoadFileNoLock(iconGlyph);
                if (img != null) return MakeImageElement(img, size);
            }

            string fallbackKey = !string.IsNullOrWhiteSpace(iconGlyph) ? iconGlyph : "package";
            return AuraIcons.CreateIcon(fallbackKey, size);
        }

        public static FrameworkElement CreateStoreIcon(
            IEnumerable<PluginRuntimeInfo> allPlugins,
            string registryUrl,
            string pluginId,
            string iconGlyph,
            bool isDark,
            double size = 18)
        {
            var matched = FindPluginInfo(allPlugins, pluginId);
            if (matched != null && !string.IsNullOrWhiteSpace(matched.InstallPath))
            {
                var localImg = TryLoadFromDirectory(matched.InstallPath, isDark);
                if (localImg != null) return MakeImageElement(localImg, size);
            }

            if (!string.IsNullOrWhiteSpace(registryUrl) && !string.IsNullOrWhiteSpace(pluginId))
            {
                var storeImg = TryLoadStoreIcon(registryUrl, pluginId, isDark);
                if (storeImg != null) return MakeImageElement(storeImg, size);
            }

            string fallbackKey = !string.IsNullOrWhiteSpace(iconGlyph) ? iconGlyph : "package";
            return AuraIcons.CreateIcon(fallbackKey, size);
        }

        private static PluginRuntimeInfo FindPluginInfo(IEnumerable<PluginRuntimeInfo> allPlugins, string key)
        {
            if (allPlugins == null || string.IsNullOrWhiteSpace(key)) return null;
            var list = allPlugins.Where(p => p?.Metadata != null).ToList();

            var exact = list.FirstOrDefault(p => string.Equals(p.Metadata.Id, key, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact;

            if (key.IndexOf(".window.", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                string mapped = ReplaceOrdinalIgnoreCase(key, ".window.", ".plugin.");
                var byWindow = list.FirstOrDefault(p => string.Equals(p.Metadata.Id, mapped, StringComparison.OrdinalIgnoreCase));
                if (byWindow != null) return byWindow;
            }

            string tail = key.Contains(".") ? key.Substring(key.LastIndexOf('.') + 1) : key;
            return list.FirstOrDefault(p =>
                p.Metadata.Id.EndsWith("." + tail, StringComparison.OrdinalIgnoreCase));
        }

        private static BitmapImage TryLoadFromDirectory(string dir, bool isDark)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return null;
            if (isDark)
            {
                var darkPath = Path.Combine(dir, "icon-dark.png");
                if (File.Exists(darkPath))
                {
                    var darkImg = TryLoadFileNoLock(darkPath);
                    if (darkImg != null) return darkImg;
                }
            }

            var lightPath = Path.Combine(dir, "icon.png");
            return File.Exists(lightPath) ? TryLoadFileNoLock(lightPath) : null;
        }

        private static BitmapImage TryLoadStoreIcon(string registryUrl, string pluginId, bool isDark)
        {
            try
            {
                if (TryResolveLocalRegistryDir(registryUrl, out var localDir))
                {
                    if (isDark)
                    {
                        var darkFile = Path.Combine(localDir, "icons", $"{pluginId}-dark.png");
                        if (File.Exists(darkFile)) return TryLoadFileNoLock(darkFile);
                    }
                    var lightFile = Path.Combine(localDir, "icons", $"{pluginId}.png");
                    if (File.Exists(lightFile)) return TryLoadFileNoLock(lightFile);
                    return null;
                }

                if (Uri.TryCreate(registryUrl, UriKind.Absolute, out var regUri) &&
                    (regUri.Scheme == Uri.UriSchemeHttp || regUri.Scheme == Uri.UriSchemeHttps))
                {
                    var iconUri = new Uri(regUri, $"icons/{pluginId}.png");
                    string cacheKey = iconUri.AbsoluteUri;
                    return Cache.GetOrAdd(cacheKey, _ =>
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.UriSource = iconUri;
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.EndInit();
                        return bmp;
                    });
                }
            }
            catch { }
            return null;
        }

        private static bool TryResolveLocalRegistryDir(string registryUrl, out string localDir)
        {
            localDir = null;
            if (string.IsNullOrWhiteSpace(registryUrl)) return false;
            if (Uri.TryCreate(registryUrl, UriKind.Absolute, out var uri) && uri.IsFile)
            {
                localDir = Path.GetDirectoryName(uri.LocalPath);
                return !string.IsNullOrWhiteSpace(localDir) && Directory.Exists(localDir);
            }
            if (!registryUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !registryUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                localDir = Path.GetDirectoryName(Path.GetFullPath(registryUrl));
                return !string.IsNullOrWhiteSpace(localDir) && Directory.Exists(localDir);
            }
            return false;
        }

        private static BitmapImage TryLoadFileNoLock(string filePath)
        {
            try
            {
                var full = Path.GetFullPath(filePath);
                var stamp = File.GetLastWriteTimeUtc(full).Ticks;
                string cacheKey = $"{full}|{stamp}";
                return Cache.GetOrAdd(cacheKey, _ =>
                {
                    var raw = File.ReadAllBytes(full);
                    using (var ms = new MemoryStream(raw))
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.StreamSource = ms;
                        bmp.EndInit();
                        bmp.Freeze();
                        return bmp;
                    }
                });
            }
            catch
            {
                return null;
            }
        }

        private static FrameworkElement MakeImageElement(BitmapImage img, double size)
        {
            double opticalSize = Math.Max(14, Math.Round(size * 0.88));
            var host = new Grid
            {
                Width = size,
                Height = size,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var image = new Image
            {
                Source = img,
                Width = opticalSize,
                Height = opticalSize,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            host.Children.Add(image);
            return host;
        }

        private static string ReplaceOrdinalIgnoreCase(string input, string oldValue, string newValue)
        {
            int idx = input.IndexOf(oldValue, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return input;
            return input.Substring(0, idx) + newValue + input.Substring(idx + oldValue.Length);
        }
    }
}
