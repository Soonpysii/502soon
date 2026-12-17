using System;
using System.Windows;
using System.Windows.Media.Imaging;
using Soon502.Harness.Abstractions;
using Soon502.UI.Kit;

namespace Soon502.Host.Services
{
    public sealed class AppGeneralSettings
    {
        public string Language { get; set; } = "zh-CN";
        public string ThemePreset { get; set; } = "light";
        public bool IsDark { get; set; } = false;
        public string UiFontFamily { get; set; } = ThemeManager.DefaultUiFont;
        public string MonoFontFamily { get; set; } = ThemeManager.DefaultMonoFont;
        public double BaseFontSize { get; set; } = ThemeManager.DefaultBaseFontSize;
        public double MonoFontSize { get; set; } = ThemeManager.DefaultMonoFontSize;
        public bool SidebarVisible { get; set; } = true;
    }

    public sealed class AppSettingsService
    {
        private const string ProfileKey = "host-general-settings";

        private readonly IProfileStoreService _store;
        private readonly ThemeManager _theme;

        public AppGeneralSettings Current { get; private set; }
        public bool IsEnglish => string.Equals(Current?.Language, "en-US", StringComparison.OrdinalIgnoreCase);

        public event Action<AppGeneralSettings> SettingsChanged;
        public event Action ToggleDiagnosticsRequested;

        public AppSettingsService(IProfileStoreService store, ThemeManager theme)
        {
            _store = store;
            _theme = theme;
            Current = LoadOrDefault();
        }

        public void ApplyInitial()
        {
            _theme.SetThemePreset(Current.ThemePreset);
            _theme.ApplyTypography(Current.UiFontFamily, Current.MonoFontFamily, Current.BaseFontSize, Current.MonoFontSize);
            SyncBrandMarkResource(Current.IsDark);
        }

        public void Update(Action<AppGeneralSettings> mutate)
        {
            if (mutate == null) return;
            string prevPreset = Current.ThemePreset;
            mutate(Current);

            Current.ThemePreset = NormalizePreset(Current.ThemePreset);
            Current.IsDark = Current.ThemePreset == "dark" || Current.ThemePreset == "zinc" || Current.ThemePreset == "claude";

            if (!string.Equals(Current.ThemePreset, prevPreset, StringComparison.OrdinalIgnoreCase))
                _theme.SetThemePreset(Current.ThemePreset);

            _theme.ApplyTypography(Current.UiFontFamily, Current.MonoFontFamily, Current.BaseFontSize, Current.MonoFontSize);
            SyncBrandMarkResource(Current.IsDark);
            Save();
            try { SettingsChanged?.Invoke(Current); } catch { }
        }

        private static void SyncBrandMarkResource(bool isDark)
        {
            var app = Application.Current;
            if (app == null) return;
            try
            {
                var uri = new Uri(
                    isDark
                        ? "pack://application:,,,/502Soon.Host;component/Assets/502SoonMarkDark.png"
                        : "pack://application:,,,/502Soon.Host;component/Assets/502SoonMarkLight.png",
                    UriKind.Absolute);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = uri;
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
                bmp.Freeze();
                app.Resources["Soon502.Image.BrandMark"] = bmp;
            }
            catch { }
        }

        public void ResetDefaults()
        {
            Update(s =>
            {
                s.Language = "zh-CN";
                s.ThemePreset = "light";
                s.IsDark = false;
                s.UiFontFamily = ThemeManager.DefaultUiFont;
                s.MonoFontFamily = ThemeManager.DefaultMonoFont;
                s.BaseFontSize = ThemeManager.DefaultBaseFontSize;
                s.MonoFontSize = ThemeManager.DefaultMonoFontSize;
                s.SidebarVisible = true;
            });
        }

        public void RequestToggleDiagnostics()
        {
            try { ToggleDiagnosticsRequested?.Invoke(); } catch { }
        }

        private static string NormalizePreset(string preset)
        {
            switch ((preset ?? "light").Trim().ToLowerInvariant())
            {
                case "warm": return "warm";
                case "dark": return "dark";
                case "zinc": return "zinc";
                case "claude": return "claude";
                default: return "light";
            }
        }

        private AppGeneralSettings LoadOrDefault()
        {
            try
            {
                var loaded = _store.Load<AppGeneralSettings>(ProfileKey, null);
                if (loaded != null)
                {
                    if (string.IsNullOrWhiteSpace(loaded.Language)) loaded.Language = "zh-CN";
                    if (string.IsNullOrWhiteSpace(loaded.ThemePreset))
                        loaded.ThemePreset = loaded.IsDark ? "dark" : "light";
                    loaded.ThemePreset = NormalizePreset(loaded.ThemePreset);
                    loaded.IsDark = loaded.ThemePreset == "dark" || loaded.ThemePreset == "zinc" || loaded.ThemePreset == "claude";

                    bool legacyUiDefault =
                        string.IsNullOrWhiteSpace(loaded.UiFontFamily) ||
                        loaded.UiFontFamily.IndexOf("Segoe UI Variable Text, Noto Sans SC", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        string.Equals(loaded.UiFontFamily.Trim(), "Segoe UI, Microsoft YaHei UI", StringComparison.OrdinalIgnoreCase);
                    if (legacyUiDefault)
                    {
                        loaded.UiFontFamily = ThemeManager.DefaultUiFont;
                        if (Math.Abs(loaded.BaseFontSize - 13.0) < 0.01)
                            loaded.BaseFontSize = ThemeManager.DefaultBaseFontSize;
                    }
                    else if (string.Equals(loaded.UiFontFamily.Trim(), ThemeManager.DefaultUiFont, StringComparison.OrdinalIgnoreCase) &&
                             Math.Abs(loaded.BaseFontSize - 13.0) < 0.01)
                    {
                        loaded.BaseFontSize = ThemeManager.DefaultBaseFontSize;
                    }

                    bool legacyMonoDefault =
                        string.IsNullOrWhiteSpace(loaded.MonoFontFamily) ||
                        string.Equals(loaded.MonoFontFamily.Trim(), "Cascadia Mono, Consolas, Courier New", StringComparison.OrdinalIgnoreCase);
                    if (legacyMonoDefault)
                    {
                        loaded.MonoFontFamily = ThemeManager.DefaultMonoFont;
                        if (Math.Abs(loaded.MonoFontSize - 12.5) < 0.01)
                            loaded.MonoFontSize = ThemeManager.DefaultMonoFontSize;
                    }

                    if (loaded.BaseFontSize < 12.0 || loaded.BaseFontSize > 16.0)
                        loaded.BaseFontSize = ThemeManager.DefaultBaseFontSize;
                    if (loaded.MonoFontSize < 10.5 || loaded.MonoFontSize > 15.0)
                        loaded.MonoFontSize = ThemeManager.DefaultMonoFontSize;

                    return loaded;
                }
            }
            catch { }
            return new AppGeneralSettings();
        }

        private void Save()
        {
            try { _store.Save(ProfileKey, Current); } catch { }
        }
    }
}
