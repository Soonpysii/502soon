using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Soon502.Harness.Abstractions;
using Soon502.Harness.Core.Packaging;
using Soon502.Host.Services;
using Soon502.UI.Kit;

namespace Soon502.Host.Views
{
    public sealed class FontPresetOption
    {
        public string Label { get; set; }
        public string FamilyValue { get; set; }
        public override string ToString() => Label;
    }

    public partial class SettingsView : UserControl
    {
        private readonly IHarnessContext _ctx;
        private readonly AppSettingsService _settings;
        private ToolManagerView _toolManagerView;
        private HostUpdateInfo _availableHostUpdate;
        private bool _suppressEvents;
        private string _activeSection = "general";

        public event Action BackRequested;

        private static readonly List<FontPresetOption> UiFontPresets = new List<FontPresetOption>
        {
            new FontPresetOption { Label = "微软雅黑 UI（默认）", FamilyValue = ThemeManager.DefaultUiFont },
            new FontPresetOption { Label = "思源黑体（Noto Sans SC）", FamilyValue = "Noto Sans SC, Microsoft YaHei UI" },
            new FontPresetOption { Label = "Segoe UI Variable", FamilyValue = "Segoe UI Variable Text, Microsoft YaHei UI" },
            new FontPresetOption { Label = "等线（DengXian）", FamilyValue = "DengXian, Segoe UI" },
            new FontPresetOption { Label = "Segoe UI", FamilyValue = "Segoe UI, Microsoft YaHei UI" }
        };

        private static readonly List<FontPresetOption> MonoFontPresets = new List<FontPresetOption>
        {
            new FontPresetOption { Label = "Consolas（默认）", FamilyValue = ThemeManager.DefaultMonoFont },
            new FontPresetOption { Label = "Cascadia Mono", FamilyValue = "Cascadia Mono, Consolas, Courier New" },
            new FontPresetOption { Label = "Cascadia Code", FamilyValue = "Cascadia Code, Consolas" },
            new FontPresetOption { Label = "Courier New", FamilyValue = "Courier New, Consolas" }
        };

        private static readonly List<double> UiSizeOptions = new List<double> { 12, 13, 14, 15 };
        private static readonly List<double> MonoSizeOptions = new List<double> { 11, 12, 12.5, 13, 14 };

        public SettingsView(IHarnessContext ctx, AppSettingsService settings, string initialTab = "general")
        {
            InitializeComponent();
            _ctx = ctx;
            _settings = settings;

            _suppressEvents = true;
            CmbUiFont.ItemsSource = UiFontPresets;
            CmbMonoFont.ItemsSource = MonoFontPresets;
            CmbUiFontSize.ItemsSource = UiSizeOptions;
            CmbMonoFontSize.ItemsSource = MonoSizeOptions;
            _suppressEvents = false;

            SyncControlsFromSettings();
            if (_ctx != null && _ctx.TryGet<IPluginManagerService>(ServiceKeys.PluginManager, out var pm) && pm is PluginManagerService concretePm)
                TxtAboutVersionV.Text = $"v{concretePm.HostVersion.ToString(3)}";
            ApplyLocalizedLabels();
            SelectSection(initialTab);

            _settings.SettingsChanged += OnExternalSettingsChanged;
            Unloaded += (s, e) => _settings.SettingsChanged -= OnExternalSettingsChanged;
        }

        public void SelectSection(string tab)
        {
            string n = (tab ?? "general").Trim().ToLowerInvariant();
            if (n == "plugins") n = "tools";
            if (n != "appearance" && n != "tools" && n != "about" && n != "help") n = "general";
            _activeSection = n;

            PanelGeneral.Visibility = n == "general" ? Visibility.Visible : Visibility.Collapsed;
            PanelAppearance.Visibility = n == "appearance" ? Visibility.Visible : Visibility.Collapsed;
            PanelTools.Visibility = n == "tools" ? Visibility.Visible : Visibility.Collapsed;
            PanelAbout.Visibility = n == "about" ? Visibility.Visible : Visibility.Collapsed;
            PanelHelp.Visibility = n == "help" ? Visibility.Visible : Visibility.Collapsed;

            UpdateNavHighlights();

            if (n == "tools" && _toolManagerView == null)
            {
                try
                {
                    _toolManagerView = new ToolManagerView(_ctx);
                    _toolManagerView.ApplyLanguage(_settings.IsEnglish);
                    ToolManagerHost.Content = _toolManagerView;
                }
                catch (Exception ex)
                {
                    ToolManagerHost.Content = new TextBlock
                    {
                        Text = $"工具管理加载失败：{ex.Message}",
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = TryFindResource("Soon502.Brush.Danger") as Brush ?? Brushes.Red
                    };
                }
            }
        }

        private void OnExternalSettingsChanged(AppGeneralSettings s)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                SyncControlsFromSettings();
                ApplyLocalizedLabels();
                UpdateNavHighlights();
            }));
        }

        private void SyncControlsFromSettings()
        {
            _suppressEvents = true;
            try
            {
                var cur = _settings.Current;
                var activeBorder = TryFindResource("Soon502.Brush.BrandOrangeBorder") as Brush ?? Brushes.SeaGreen;
                var activeSurface = TryFindResource("Soon502.Brush.GlassLens") as Brush ?? Brushes.White;
                var textPrimary = TryFindResource("Soon502.Brush.TextPrimary") as Brush ?? Brushes.Black;
                var textSecondary = TryFindResource("Soon502.Brush.TextSecondary") as Brush ?? Brushes.Gray;

                void HighlightTheme(Border card, string preset)
                {
                    bool active = string.Equals(cur.ThemePreset, preset, StringComparison.OrdinalIgnoreCase);
                    card.BorderBrush = active ? activeBorder : Brushes.Transparent;
                    card.BorderThickness = new Thickness(1.5);
                }

                HighlightTheme(CardThemeLight, "light");
                HighlightTheme(CardThemeWarm, "warm");
                HighlightTheme(CardThemeDark, "dark");
                HighlightTheme(CardThemeZinc, "zinc");
                HighlightTheme(CardThemeClaude, "claude");

                bool isEn = _settings.IsEnglish;
                BtnLangZh.Background = !isEn ? activeSurface : Brushes.Transparent;
                BtnLangZh.Foreground = !isEn ? textPrimary : textSecondary;
                BtnLangEn.Background = isEn ? activeSurface : Brushes.Transparent;
                BtnLangEn.Foreground = isEn ? textPrimary : textSecondary;

                CmbUiFont.SelectedIndex = FindPresetIndex(UiFontPresets, cur.UiFontFamily);
                CmbMonoFont.SelectedIndex = FindPresetIndex(MonoFontPresets, cur.MonoFontFamily);
                CmbUiFontSize.SelectedItem = FindClosest(UiSizeOptions, cur.BaseFontSize);
                CmbMonoFontSize.SelectedItem = FindClosest(MonoSizeOptions, cur.MonoFontSize);
            }
            finally
            {
                _suppressEvents = false;
            }
        }

        private void UpdateNavHighlights()
        {
            var activePill = TryFindResource("Soon502.Brush.AccentSubtle") as Brush ?? Brushes.LightGray;
            var textPrimary = TryFindResource("Soon502.Brush.TextPrimary") as Brush ?? Brushes.Black;
            var textSecondary = TryFindResource("Soon502.Brush.TextSecondary") as Brush ?? Brushes.Gray;

            void StyleNav(Button btn, LucideIcon icon, TextBlock txt, bool active)
            {
                btn.Background = active ? activePill : Brushes.Transparent;
                icon.IconBrush = active ? textPrimary : textSecondary;
                txt.Foreground = active ? textPrimary : textSecondary;
                txt.FontWeight = FontWeights.Normal;
            }

            StyleNav(NavGeneral, IconNavGeneral, TxtNavGeneral, _activeSection == "general");
            StyleNav(NavAppearance, IconNavAppearance, TxtNavAppearance, _activeSection == "appearance");
            StyleNav(NavTools, IconNavTools, TxtNavTools, _activeSection == "tools");
            StyleNav(NavAbout, IconNavAbout, TxtNavAbout, _activeSection == "about");
            StyleNav(NavHelp, IconNavHelp, TxtNavHelp, _activeSection == "help");
        }

        private void ApplyLocalizedLabels()
        {
            bool en = _settings.IsEnglish;
            TxtBack.Text = en ? "Back" : "返回";
            TxtGroupApp.Text = en ? "Application" : "应用";
            TxtGroupSupport.Text = en ? "Support" : "支持";

            TxtNavGeneral.Text = en ? "General" : "通用";
            TxtNavAppearance.Text = en ? "Appearance" : "外观";
            TxtNavTools.Text = en ? "Tools" : "工具管理";
            TxtNavAbout.Text = en ? "About" : "关于";
            TxtNavHelp.Text = en ? "Help & Support" : "帮助与支持";

            TxtGenTitle.Text = en ? "General" : "通用";
            TxtGenGroup1.Text = en ? "General" : "常规";
            TxtLangSec.Text = en ? "Language" : "语言";
            TxtLangDesc.Text = en ? "Display language" : "界面显示语言";
            TxtDiagRowTitle.Text = en ? "Diagnostics" : "诊断日志";
            TxtDiagRowDesc.Text = en ? "Hardware and tool events" : "硬件与工具运行事件";
            BtnOpenDiagGen.Content = en ? "Open" : "查看";
            TxtDirRowTitle.Text = en ? "Data Directory" : "数据目录";
            TxtDirRowDesc.Text = en ? "Installed tools and config" : "本地工具与配置路径";
            BtnOpenDirGen.Content = en ? "Open" : "打开";
            TxtResetTitle.Text = en ? "Reset Defaults" : "恢复默认";
            TxtResetDesc.Text = en ? "Reset preferences" : "重置应用偏好设置";
            BtnResetDefaults.Content = en ? "Reset" : "重置";

            TxtAppTitle.Text = en ? "Appearance" : "外观";
            TxtThemeSec.Text = en ? "Theme" : "主题";
            TxtFontSec.Text = en ? "Typography" : "字体";
            TxtUiFontLabel.Text = en ? "UI Font" : "界面字体";
            TxtUiFontDesc.Text = en ? "Navigation, controls, and tabs" : "导航、控件与标签";
            TxtUiSizeLabel.Text = en ? "UI Font Size" : "界面字号";
            TxtUiSizeDesc.Text = en ? "Base control font size" : "导航与控件字号";
            TxtMonoFontLabel.Text = en ? "Monospace Font" : "等宽字体";
            TxtMonoFontDesc.Text = en ? "Packets, terminal, and logs" : "报文、终端与日志";
            TxtMonoSizeLabel.Text = en ? "Monospace Size" : "等宽字号";
            TxtMonoSizeDesc.Text = en ? "Packet and log font size" : "报文与日志字号";

            TxtAboutTitle.Text = en ? "About" : "关于";
            TxtAboutSlogan.Text = en
                ? "The industrial communication toolbox — small, complete, and every tool earns its place."
                : "工业通讯的工具箱，很小，很全，都能用上！";
            TxtAboutUpdateK.Text = en ? "Software Update" : "版本更新";
            if (_availableHostUpdate == null || !_availableHostUpdate.HasUpdate)
            {
                BtnCheckAppUpdate.Content = en ? "Check Updates" : "检查更新";
            }
            else
            {
                BtnCheckAppUpdate.Content = en ? $"Update v{_availableHostUpdate.LatestVersion}" : $"更新至 v{_availableHostUpdate.LatestVersion}";
            }
            TxtAboutWebsiteK.Text = en ? "Website" : "官方网站";
            TxtAboutRegistryK.Text = en ? "Plugin Registry" : "插件源";
            TxtAboutGithubK.Text = en ? "GitHub" : "GitHub 仓库";
            TxtAboutAuthorK.Text = en ? "Author" : "作者";

            TxtHelpTitle.Text = en ? "Help & Support" : "帮助与支持";
            TxtHelpGroup1.Text = en ? "Guide" : "使用说明";
            TxtHelpGroup2.Text = en ? "Troubleshooting" : "排查";

            _toolManagerView?.ApplyLanguage(en);
        }

        private static int FindPresetIndex(List<FontPresetOption> list, string familyValue)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].FamilyValue, familyValue, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            return 0;
        }

        private static double FindClosest(List<double> list, double target)
        {
            double best = list[0];
            double bestDiff = Math.Abs(best - target);
            foreach (var v in list)
            {
                double d = Math.Abs(v - target);
                if (d < bestDiff) { bestDiff = d; best = v; }
            }
            return best;
        }

        private void OnBackClick(object sender, RoutedEventArgs e) => BackRequested?.Invoke();

        private void OnSelectGeneral(object sender, RoutedEventArgs e) => SelectSection("general");
        private void OnSelectAppearance(object sender, RoutedEventArgs e) => SelectSection("appearance");
        private void OnSelectTools(object sender, RoutedEventArgs e) => SelectSection("tools");
        private void OnSelectAbout(object sender, RoutedEventArgs e) => SelectSection("about");
        private void OnSelectHelp(object sender, RoutedEventArgs e) => SelectSection("help");

        private void OnPickThemeLight(object sender, MouseButtonEventArgs e) => _settings.Update(s => s.ThemePreset = "light");
        private void OnPickThemeWarm(object sender, MouseButtonEventArgs e) => _settings.Update(s => s.ThemePreset = "warm");
        private void OnPickThemeDark(object sender, MouseButtonEventArgs e) => _settings.Update(s => s.ThemePreset = "dark");
        private void OnPickThemeZinc(object sender, MouseButtonEventArgs e) => _settings.Update(s => s.ThemePreset = "zinc");
        private void OnPickThemeClaude(object sender, MouseButtonEventArgs e) => _settings.Update(s => s.ThemePreset = "claude");

        private void OnPickLangZh(object sender, RoutedEventArgs e) => _settings.Update(s => s.Language = "zh-CN");
        private void OnPickLangEn(object sender, RoutedEventArgs e) => _settings.Update(s => s.Language = "en-US");

        private void OnFontSettingsChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressEvents) return;
            var ui = CmbUiFont.SelectedItem as FontPresetOption;
            var mono = CmbMonoFont.SelectedItem as FontPresetOption;
            double uiSz = CmbUiFontSize.SelectedItem is double u ? u : _settings.Current.BaseFontSize;
            double monoSz = CmbMonoFontSize.SelectedItem is double m ? m : _settings.Current.MonoFontSize;

            _settings.Update(s =>
            {
                if (ui != null) s.UiFontFamily = ui.FamilyValue;
                if (mono != null) s.MonoFontFamily = mono.FamilyValue;
                s.BaseFontSize = uiSz;
                s.MonoFontSize = monoSz;
            });
        }

        private void OnResetDefaultsClick(object sender, RoutedEventArgs e) => _settings.ResetDefaults();

        private void OnToggleDiagnosticsClick(object sender, RoutedEventArgs e)
        {
            BackRequested?.Invoke();
            _settings.RequestToggleDiagnostics();
        }

        private void OnOpenInstallDirClick(object sender, RoutedEventArgs e)
        {
            try { Process.Start("explorer.exe", AppDomain.CurrentDomain.BaseDirectory); } catch { }
        }

        private void OnOpenWebsiteClick(object sender, RoutedEventArgs e)
        {
            try { Process.Start("https://502soon.com/"); } catch { }
        }

        private void OnOpenGithubClick(object sender, RoutedEventArgs e)
        {
            try { Process.Start("https://github.com/Soonpysii/502soon"); } catch { }
        }

        private void OnOpenRegistryClick(object sender, RoutedEventArgs e)
        {
            try { Process.Start("https://502soon.com/registry.json"); } catch { }
        }

        private async void OnCheckAppUpdateClick(object sender, RoutedEventArgs e)
        {
            if (!_ctx.TryGet<IPluginManagerService>(ServiceKeys.PluginManager, out var mgr) ||
                !(mgr is PluginManagerService concrete))
                return;

            if (_availableHostUpdate != null && _availableHostUpdate.HasUpdate)
            {
                if (MessageBox.Show(
                        $"确认将 502速连 更新至 v{_availableHostUpdate.LatestVersion}？\n\n更新包将经 SHA-256 校验，仅替换主程序并自动重启，所有已安装工具与配置完整保留。",
                        "版本更新",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;

                BtnCheckAppUpdate.IsEnabled = false;
                BtnCheckAppUpdate.Content = "下载中...";
                var prog = new Progress<PluginInstallProgress>(p =>
                {
                    BtnCheckAppUpdate.Content = p.Percent < 100 ? $"更新 {p.Percent:F0}%" : "准备重启...";
                });
                try
                {
                    var staged = await concrete.DownloadAndStageHostUpdateAsync(_availableHostUpdate, prog);
                    if (Window.GetWindow(this) is MainWindow mainWin && !mainWin.RequestSafeRestart(staged))
                    {
                        BtnCheckAppUpdate.IsEnabled = true;
                        BtnCheckAppUpdate.Content = $"更新至 v{_availableHostUpdate.LatestVersion}";
                    }
                }
                catch (Exception ex)
                {
                    BtnCheckAppUpdate.IsEnabled = true;
                    BtnCheckAppUpdate.Content = $"更新至 v{_availableHostUpdate.LatestVersion}";
                    MessageBox.Show($"更新失败：\n{ex.Message}", "版本更新", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                return;
            }

            BtnCheckAppUpdate.IsEnabled = false;
            BtnCheckAppUpdate.Content = "检查中...";
            TxtAboutUpdateStatus.Text = "正在检查软件版本...";
            try
            {
                var idx = await concrete.FetchRegistryAsync();
                _availableHostUpdate = concrete.EvaluateHostUpdate(idx);
                if (_availableHostUpdate != null && _availableHostUpdate.HasUpdate)
                {
                    string note = !string.IsNullOrWhiteSpace(_availableHostUpdate.ReleaseNotes)
                        ? $" · {_availableHostUpdate.ReleaseNotes}"
                        : string.Empty;
                    TxtAboutUpdateStatus.Text = $"发现新版本 v{_availableHostUpdate.LatestVersion}（ABI v{_availableHostUpdate.ContractApiVersion}）{note}";
                    BtnCheckAppUpdate.Content = $"更新至 v{_availableHostUpdate.LatestVersion}";
                    BtnCheckAppUpdate.SetResourceReference(StyleProperty, "Soon502.Style.Button.Primary");
                }
                else
                {
                    TxtAboutUpdateStatus.Text = $"当前已是最新版本 (v{concrete.HostVersion.ToString(3)})";
                    BtnCheckAppUpdate.Content = _settings.IsEnglish ? "Check Updates" : "检查更新";
                    BtnCheckAppUpdate.SetResourceReference(StyleProperty, "Soon502.Style.Button.Pill");
                }
            }
            catch (Exception ex)
            {
                TxtAboutUpdateStatus.Text = $"检查失败：{ex.Message}";
                BtnCheckAppUpdate.Content = _settings.IsEnglish ? "Check Updates" : "检查更新";
            }
            finally
            {
                BtnCheckAppUpdate.IsEnabled = true;
            }
        }
    }
}
