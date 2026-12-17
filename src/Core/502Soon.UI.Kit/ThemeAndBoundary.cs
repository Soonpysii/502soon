using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Soon502.Harness.Abstractions;

namespace Soon502.UI.Kit
{
    public sealed class ThemeManager : IThemeService
    {
        public const string DefaultUiFont = "Microsoft YaHei UI, Segoe UI";
        public const string DefaultMonoFont = "Consolas, Cascadia Mono, Courier New";
        public const double DefaultBaseFontSize = 14.0;
        public const double DefaultMonoFontSize = 12.0;

        private ResourceDictionary _activePalette;
        private ResourceDictionary _controlsDict;

        public bool IsDark { get; private set; } = false;
        public string CurrentPreset { get; private set; } = "light";
        public string CurrentUiFont { get; private set; } = DefaultUiFont;
        public string CurrentMonoFont { get; private set; } = DefaultMonoFont;
        public double CurrentBaseFontSize { get; private set; } = DefaultBaseFontSize;
        public double CurrentMonoFontSize { get; private set; } = DefaultMonoFontSize;

        public event Action<bool> ThemeChanged;
        public event Action AppearanceChanged;

        public void Initialize(Application app, bool dark = false)
        {
            if (app == null) return;
            _controlsDict = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/502Soon.UI.Kit;component/Themes/502SoonControls.xaml", UriKind.Absolute)
            };
            SetThemePreset(dark ? "dark" : "light");
            if (!app.Resources.MergedDictionaries.Contains(_controlsDict))
                app.Resources.MergedDictionaries.Add(_controlsDict);
            ApplyTypography(DefaultUiFont, DefaultMonoFont, DefaultBaseFontSize, DefaultMonoFontSize);
        }

        public void ApplyTypography(string uiFontFamily, string monoFontFamily, double baseFontSize, double monoFontSize = DefaultMonoFontSize)
        {
            var app = Application.Current;
            if (app == null) return;

            CurrentUiFont = string.IsNullOrWhiteSpace(uiFontFamily) ? DefaultUiFont : uiFontFamily.Trim();
            CurrentMonoFont = string.IsNullOrWhiteSpace(monoFontFamily) ? DefaultMonoFont : monoFontFamily.Trim();
            CurrentBaseFontSize = Math.Max(12.0, Math.Min(16.0, baseFontSize <= 0 ? DefaultBaseFontSize : baseFontSize));
            CurrentMonoFontSize = Math.Max(10.5, Math.Min(15.0, monoFontSize <= 0 ? DefaultMonoFontSize : monoFontSize));

            app.Resources["Soon502.Font.UI"] = new FontFamily(CurrentUiFont);
            app.Resources["Soon502.Font.Mono"] = new FontFamily(CurrentMonoFont);
            app.Resources["Soon502.FontSize.Xs"] = Math.Max(11.0, CurrentBaseFontSize - 2.0);
            app.Resources["Soon502.FontSize.Sm"] = Math.Max(11.5, CurrentBaseFontSize - 1.5);
            app.Resources["Soon502.FontSize.Base"] = CurrentBaseFontSize;
            app.Resources["Soon502.FontSize.Md"] = CurrentBaseFontSize + 0.5;
            app.Resources["Soon502.FontSize.Lg"] = CurrentBaseFontSize + 1.5;
            app.Resources["Soon502.FontSize.Title"] = CurrentBaseFontSize + 12.0;
            app.Resources["Soon502.FontSize.Hero"] = CurrentBaseFontSize + 8.0;
            app.Resources["Soon502.FontSize.Mono"] = CurrentMonoFontSize;

            try { AppearanceChanged?.Invoke(); } catch { }
        }

        public void SetTheme(bool dark) => SetThemePreset(dark ? "dark" : "light");

        public void SetThemePreset(string preset)
        {
            string p = string.IsNullOrWhiteSpace(preset) ? "light" : preset.Trim().ToLowerInvariant();
            bool dark = p == "dark" || p == "zinc" || p == "claude";
            CurrentPreset = p;
            IsDark = dark;

            var app = Application.Current;
            if (app == null) return;

            var uri = new Uri(
                dark
                    ? "pack://application:,,,/502Soon.UI.Kit;component/Themes/PrecisionDark.xaml"
                    : "pack://application:,,,/502Soon.UI.Kit;component/Themes/PrecisionLight.xaml",
                UriKind.Absolute);

            var nextPalette = new ResourceDictionary { Source = uri };
            ApplyPresetOverrides(nextPalette, p);

            if (_activePalette != null)
            {
                int idx = app.Resources.MergedDictionaries.IndexOf(_activePalette);
                if (idx >= 0)
                    app.Resources.MergedDictionaries[idx] = nextPalette;
                else
                    app.Resources.MergedDictionaries.Insert(0, nextPalette);
            }
            else
            {
                app.Resources.MergedDictionaries.Insert(0, nextPalette);
            }

            _activePalette = nextPalette;
            try { ThemeChanged?.Invoke(dark); } catch { }
            try { AppearanceChanged?.Invoke(); } catch { }
        }

        private static void ApplyPresetOverrides(ResourceDictionary dict, string preset)
        {
            void SetColorBrush(string suffix, string hex)
            {
                var c = (Color)ColorConverter.ConvertFromString(hex);
                dict[$"Soon502.Color.{suffix}"] = c;
                dict[$"Soon502.Brush.{suffix}"] = new SolidColorBrush(c);
            }

            switch (preset)
            {
                case "warm":
                    SetColorBrush("Sidebar", "#F2F1EE");
                    SetColorBrush("Chrome", "#FAF9F7");
                    SetColorBrush("SurfaceElevated", "#F6F5F2");
                    SetColorBrush("Border", "#E6E4DE");
                    SetColorBrush("BorderStrong", "#D2CFC6");
                    SetColorBrush("BrandOrange", "#D96B27");
                    SetColorBrush("BrandOrangeBorder", "#E07A35");
                    SetColorBrush("BrandOrangeHover", "#C25B1C");
                    SetColorBrush("BrandOrangeSoft", "#1AE07A35");
                    SetColorBrush("BrandOrangeTint", "#FDF3EC");
                    SetColorBrush("AccentSubtle", "#E9E7E1");
                    dict["Soon502.Brush.MdiGrid"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F5F4F0"));
                    break;

                case "zinc":
                    SetColorBrush("Canvas", "#111113");
                    SetColorBrush("Sidebar", "#18181B");
                    SetColorBrush("Chrome", "#141417");
                    SetColorBrush("Surface", "#1C1C20");
                    SetColorBrush("SurfaceElevated", "#242429");
                    SetColorBrush("Input", "#151518");
                    SetColorBrush("Border", "#27272A");
                    SetColorBrush("BorderStrong", "#3F3F46");
                    SetColorBrush("BrandOrange", "#E4E4E7");
                    SetColorBrush("BrandOrangeBorder", "#A1A1AA");
                    SetColorBrush("BrandOrangeHover", "#FFFFFF");
                    SetColorBrush("BrandOrangeSoft", "#20E4E4E7");
                    SetColorBrush("BrandOrangeTint", "#27272A");
                    SetColorBrush("AccentSubtle", "#27272A");
                    dict["Soon502.Brush.MdiGrid"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0E0E10"));
                    break;

                case "claude":
                    SetColorBrush("Canvas", "#1F1E1C");
                    SetColorBrush("Sidebar", "#181715");
                    SetColorBrush("Chrome", "#1B1A18");
                    SetColorBrush("Surface", "#262522");
                    SetColorBrush("SurfaceElevated", "#2E2C29");
                    SetColorBrush("Input", "#1A1917");
                    SetColorBrush("Border", "#35332E");
                    SetColorBrush("BorderStrong", "#4A4740");
                    SetColorBrush("BrandOrange", "#D97757");
                    SetColorBrush("BrandOrangeBorder", "#E08769");
                    SetColorBrush("BrandOrangeHover", "#EB9679");
                    SetColorBrush("BrandOrangeSoft", "#22D97757");
                    SetColorBrush("BrandOrangeTint", "#2E231E");
                    SetColorBrush("AccentSubtle", "#2B2926");
                    dict["Soon502.Brush.MdiGrid"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#171614"));
                    break;
            }
        }
    }

    public sealed class PluginFaultBoundary : ContentControl
    {
        private readonly Func<UIElement> _viewFactory;
        private readonly Action<Exception> _onFault;
        private readonly string _paneTitle;

        public bool IsFaulted { get; private set; }

        public PluginFaultBoundary(string paneTitle, Func<UIElement> viewFactory, Action<Exception> onFault = null)
        {
            _paneTitle = paneTitle ?? "Plugin View";
            _viewFactory = viewFactory;
            _onFault = onFault;
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            VerticalContentAlignment = VerticalAlignment.Stretch;
            LoadContentSafe();
        }

        public void LoadContentSafe()
        {
            IsFaulted = false;
            try
            {
                Content = _viewFactory?.Invoke();
            }
            catch (Exception ex)
            {
                TripFault(ex, "插件视图加载异常");
            }
        }

        public void TripFault(Exception ex, string headline = "插件运行发生未捕获异常（已被宿主隔离）")
        {
            IsFaulted = true;
            try { _onFault?.Invoke(ex); } catch { }

            var card = new Border
            {
                Margin = new Thickness(24),
                Padding = new Thickness(20),
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 640
            };
            card.SetResourceReference(Border.BackgroundProperty, "Soon502.Brush.Surface");
            card.SetResourceReference(Border.BorderBrushProperty, "Soon502.Brush.Danger");

            var stack = new StackPanel();
            var title = new TextBlock
            {
                Text = $"⚠ {headline} — {_paneTitle}",
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 8)
            };
            title.SetResourceReference(TextBlock.ForegroundProperty, "Soon502.Brush.Danger");
            stack.Children.Add(title);

            var desc = new TextBlock
            {
                Text = "该异常已被 502Soon 故障边界隔离，不会影响主框架和其他正在通信的窗口。你可以安全重载此窗口或复制堆栈排查问题。",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Margin = new Thickness(0, 0, 0, 12)
            };
            desc.SetResourceReference(TextBlock.ForegroundProperty, "Soon502.Brush.TextSecondary");
            stack.Children.Add(desc);

            var detailBox = new TextBox
            {
                Text = ex?.ToString() ?? "未知异常",
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 200,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 0, 0, 14)
            };
            stack.Children.Add(detailBox);

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var copyBtn = new Button { Content = "复制异常详情", Margin = new Thickness(0, 0, 8, 0) };
            copyBtn.SetResourceReference(StyleProperty, "Soon502.Style.Button.Secondary");
            copyBtn.Click += (s, e) =>
            {
                try { Clipboard.SetText(detailBox.Text); } catch { }
            };

            var reloadBtn = new Button { Content = "重载本窗口" };
            reloadBtn.SetResourceReference(StyleProperty, "Soon502.Style.Button.Primary");
            reloadBtn.Click += (s, e) => LoadContentSafe();

            btnRow.Children.Add(copyBtn);
            btnRow.Children.Add(reloadBtn);
            stack.Children.Add(btnRow);

            card.Child = stack;
            Content = card;
        }
    }
}
