using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Soon502.Harness.Abstractions;
using Soon502.Harness.Core.Packaging;
using Soon502.Host.Services;

namespace Soon502.Host.Views
{
    public sealed class ToolStoreCardVm
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string VersionText { get; set; }
        public string Category { get; set; }
        public string Summary { get; set; }
        public string SizeText { get; set; }
        public string ActionText { get; set; }
        public string ActionTooltip { get; set; }
        public bool CanInstall { get; set; }
        public FrameworkElement IconVisual { get; set; }
    }

    public sealed class InstalledToolItemVm
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string VersionBadge { get; set; }
        public string SourceTag { get; set; }
        public string MetaLine { get; set; }
        public bool IsBuiltin { get; set; }
        public bool IsEnabled { get; set; }
        public FrameworkElement IconVisual { get; set; }
        public Visibility UpdateBadgeVisibility { get; set; }
        public string UpdateBadgeText { get; set; }
        public Visibility OnlineUpgradeVisibility { get; set; }
        public string OnlineUpgradeText { get; set; }
        public Visibility ToggleVisibility { get; set; }
        public Visibility DeleteVisibility { get; set; }
    }

    public partial class ToolManagerView : UserControl
    {
        private readonly IPluginManagerService _manager;
        private readonly PluginManagerService _concreteManager;
        private readonly IWorkbenchService _workbench;
        private readonly IThemeService _theme;
        private List<RegistryPluginEntry> _catalog = new List<RegistryPluginEntry>();
        private bool _isInitialized;

        public ToolManagerView(IHarnessContext scope)
        {
            InitializeComponent();
            _manager = scope.Get<IPluginManagerService>(ServiceKeys.PluginManager);
            _concreteManager = _manager as PluginManagerService;
            _workbench = scope.Get<IWorkbenchService>(ServiceKeys.Workbench);
            scope.TryGet<IThemeService>(ServiceKeys.Theme, out _theme);

            CmbCategory.SelectedIndex = 0;
            TxtRegistryUrl.Text = _manager.RegistryUrl;
            _isInitialized = true;

            Action onChanged = () => Dispatcher.BeginInvoke(new Action(() =>
            {
                RefreshInstalledList();
                ApplyStoreFilter();
            }));
            Action<bool> onThemeChanged = _ => onChanged();
            _manager.PluginsChanged += onChanged;
            if (_theme != null) _theme.ThemeChanged += onThemeChanged;
            Unloaded += (s, e) =>
            {
                _manager.PluginsChanged -= onChanged;
                if (_theme != null) _theme.ThemeChanged -= onThemeChanged;
            };

            RefreshInstalledList();
            Loaded += async (s, e) => await LoadStoreAsync();
        }

        public void ApplyLanguage(bool en)
        {
            TxtTitle.Text = en ? "Tools" : "工具管理";
            TxtBtnLoadFolder.Text = en ? "Load Folder" : "加载文件夹";
            TxtBtnImportSpkg.Text = en ? "Import .spkg" : "导入 .spkg";
            TxtBtnCheckUpdates.Text = en ? "Check Updates" : "检查更新";
            TxtSourceLabel.Text = en ? "Registry" : "工具源";
            BtnApplySource.Content = en ? "Sync" : "同步";
            TabInstalled.Header = en ? "Installed" : "已安装";
            TabCatalog.Header = en ? "Store" : "在线商店";
        }

        private void RefreshInstalledList()
        {
            if (!_isInitialized || _manager == null) return;

            var catalogMap = (_catalog ?? new List<RegistryPluginEntry>())
                .ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);

            var installed = _manager.GetInstalledPlugins()
                .Where(p => p.Metadata != null && !PluginManagerService.IsHiddenRuntimeDependency(p.Metadata.Id, p.Metadata.Category))
                .OrderBy(p => GetCorePinOrder(p.Metadata.Id))
                .ThenBy(p => p.Metadata.Name)
                .ToList();

            var items = new List<InstalledToolItemVm>();
            foreach (var p in installed)
            {
                bool isCore = p.IsBuiltin || PluginManagerService.IsCoreDefaultTool(p.Metadata.Id);
                bool hasOnlineUpdate = false;
                bool onlineUpdateCompat = true;
                string onlineVer = null;
                string onlineMinHost = null;
                if (catalogMap.TryGetValue(p.Metadata.Id, out var remote) &&
                    CompareVersions(remote.Version, p.Metadata.Version) > 0)
                {
                    hasOnlineUpdate = true;
                    onlineVer = remote.Version;
                    onlineMinHost = remote.MinHostVersion;
                    if (_concreteManager != null && !_concreteManager.IsPluginCompatible(remote.ContractApiVersion, remote.MinHostVersion, out _))
                        onlineUpdateCompat = false;
                }

                var openWins = _concreteManager != null ? _concreteManager.GetActiveWindowsBlockingPlugin(p.Metadata.Id) : Array.Empty<string>();
                bool inUse = openWins != null && openWins.Count > 0;

                string stateLabel = isCore
                    ? (inUse ? "内置 · 使用中" : "内置")
                    : (inUse ? "使用中" : (p.State == PluginLifecycleState.Active ? "已启用" : (p.State == PluginLifecycleState.Disabled ? "已停用" : p.State.ToString())));

                string minHost = string.IsNullOrWhiteSpace(p.Metadata.MinHostVersion) ? "1.0.0" : p.Metadata.MinHostVersion;
                string metaLine = !string.IsNullOrWhiteSpace(p.LastError)
                    ? $"{p.Metadata.Id}  ·  {p.LastError}"
                    : $"{p.Metadata.Id}  ·  适配框架 ≥ v{minHost} · ABI v{p.Metadata.ContractApiVersion}";

                string badgeText = hasOnlineUpdate
                    ? (onlineUpdateCompat ? $"可更新 v{onlineVer}" : $"v{onlineVer} 需框架 ≥ v{onlineMinHost}")
                    : string.Empty;

                items.Add(new InstalledToolItemVm
                {
                    Id = p.Metadata.Id,
                    Name = p.Metadata.Name,
                    VersionBadge = $"v{p.Metadata.Version}",
                    SourceTag = stateLabel,
                    MetaLine = metaLine,
                    IsBuiltin = isCore,
                    IsEnabled = p.IsEnabled,
                    IconVisual = PluginIconResolver.CreateInstalledIcon(installed, p.Metadata.Id, p.Metadata.IconGlyph, _theme?.IsDark == true, 20),
                    UpdateBadgeVisibility = hasOnlineUpdate ? Visibility.Visible : Visibility.Collapsed,
                    UpdateBadgeText = badgeText,
                    OnlineUpgradeVisibility = (hasOnlineUpdate && onlineUpdateCompat) ? Visibility.Visible : Visibility.Collapsed,
                    OnlineUpgradeText = hasOnlineUpdate ? $"更新至 v{onlineVer}" : string.Empty,
                    ToggleVisibility = isCore ? Visibility.Collapsed : Visibility.Visible,
                    DeleteVisibility = isCore ? Visibility.Collapsed : Visibility.Visible
                });
            }

            InstalledToolsList.ItemsSource = items;
        }

        private static int GetCorePinOrder(string pluginId)
        {
            if (string.Equals(pluginId, "502soon.plugin.serial", StringComparison.OrdinalIgnoreCase)) return 0;
            if (string.Equals(pluginId, "502soon.plugin.network", StringComparison.OrdinalIgnoreCase)) return 1;
            if (string.Equals(pluginId, "502soon.plugin.airdrop", StringComparison.OrdinalIgnoreCase)) return 2;
            if (string.Equals(pluginId, "502soon.plugin.ip-scanner", StringComparison.OrdinalIgnoreCase)) return 3;
            return 10;
        }

        private async Task LoadStoreAsync(bool notifyResult = false)
        {
            if (!_isInitialized || _manager == null) return;

            BtnCheckUpdates.IsEnabled = false;
            TxtStoreStatus.Text = "同步中...";
            try
            {
                var index = await _manager.FetchRegistryAsync();
                _catalog = index.Plugins ?? new List<RegistryPluginEntry>();
                await SilentlyUpgradeHiddenDependenciesAsync();

                int visibleCatalogCount = _catalog.Count(r => !PluginManagerService.IsHiddenRuntimeDependency(r.Id, r.Category));
                TxtStoreStatus.Text = $"共 {visibleCatalogCount} 个可用工具";
                RefreshInstalledList();
                ApplyStoreFilter();

                if (notifyResult)
                {
                    var installedMap = _manager.GetInstalledPlugins()
                        .Where(p => p.Metadata != null && !PluginManagerService.IsHiddenRuntimeDependency(p.Metadata.Id, p.Metadata.Category))
                        .ToDictionary(p => p.Metadata.Id, StringComparer.OrdinalIgnoreCase);
                    int updates = _catalog.Count(r =>
                        !PluginManagerService.IsHiddenRuntimeDependency(r.Id, r.Category) &&
                        installedMap.TryGetValue(r.Id, out var inst) &&
                        CompareVersions(r.Version, inst.Metadata.Version) > 0);
                    string msg = updates > 0 ? $"发现 {updates} 个工具可更新" : "全部工具均已是最新版本";
                    _workbench.Notify(
                        "检查更新",
                        msg,
                        updates > 0 ? PaneHealthStatus.Warning : PaneHealthStatus.Connected);
                }
            }
            catch (Exception ex)
            {
                TxtStoreStatus.Text = $"同步失败：{ex.Message}";
                _catalog = new List<RegistryPluginEntry>();
                StoreCards.ItemsSource = null;
                RefreshInstalledList();
            }
            finally
            {
                BtnCheckUpdates.IsEnabled = true;
            }
        }

        private void ApplyStoreFilter()
        {
            if (!_isInitialized || _manager == null || _catalog == null || CmbCategory == null || TxtSearch == null)
                return;

            var installedAll = _manager.GetInstalledPlugins();
            var installedMap = installedAll
                .Where(p => p.Metadata != null)
                .ToDictionary(p => p.Metadata.Id, StringComparer.OrdinalIgnoreCase);

            string cat = (CmbCategory.SelectedItem as ComboBoxItem)?.Tag as string ?? "all";
            string query = (TxtSearch.Text ?? string.Empty).Trim();

            var cards = new List<ToolStoreCardVm>();
            foreach (var p in _catalog)
            {
                if (PluginManagerService.IsHiddenRuntimeDependency(p.Id, p.Category))
                    continue;
                if (cat != "all" && !string.Equals(p.Category, cat, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!string.IsNullOrEmpty(query) &&
                    (p.Name?.IndexOf(query, StringComparison.OrdinalIgnoreCase) ?? -1) < 0 &&
                    (p.Summary?.IndexOf(query, StringComparison.OrdinalIgnoreCase) ?? -1) < 0 &&
                    (p.Id?.IndexOf(query, StringComparison.OrdinalIgnoreCase) ?? -1) < 0)
                    continue;

                bool hasInstalled = installedMap.TryGetValue(p.Id, out var inst);
                bool upToDate = hasInstalled && CompareVersions(inst.Metadata.Version, p.Version) >= 0;

                string compatReason = null;
                bool isCompat = _concreteManager == null || _concreteManager.IsPluginCompatible(p.ContractApiVersion, p.MinHostVersion, out compatReason);

                string actionText;
                bool canInstall;
                if (upToDate)
                {
                    actionText = "已安装";
                    canInstall = false;
                }
                else if (!isCompat)
                {
                    actionText = $"需框架 ≥ v{p.MinHostVersion}";
                    canInstall = false;
                }
                else
                {
                    actionText = hasInstalled ? $"更新 v{p.Version}" : "安装";
                    canInstall = true;
                }

                string minReq = string.IsNullOrWhiteSpace(p.MinHostVersion) ? "1.0.0" : p.MinHostVersion;
                string abiReq = string.IsNullOrWhiteSpace(p.ContractApiVersion) ? "1.0" : p.ContractApiVersion;
                string sizePart = p.SizeBytes > 0 ? $"{p.SizeBytes / 1024.0:F1} KB" : ".spkg";

                cards.Add(new ToolStoreCardVm
                {
                    Id = p.Id,
                    Name = p.Name,
                    VersionText = "v" + p.Version,
                    Category = p.Category,
                    Summary = p.Summary,
                    SizeText = $"适配 ≥ v{minReq} · ABI v{abiReq}  ·  {sizePart}",
                    ActionText = actionText,
                    ActionTooltip = isCompat ? null : $"{compatReason}（可在「设置 → 关于 → 检查更新」升级软件）",
                    CanInstall = canInstall,
                    IconVisual = PluginIconResolver.CreateStoreIcon(installedAll, _manager.RegistryUrl, p.Id, p.IconGlyph, _theme?.IsDark == true, 19)
                });
            }

            StoreCards.ItemsSource = cards;
        }

        private async void OnLoadFromFolderClick(object sender, RoutedEventArgs e)
        {
            if (_concreteManager == null) return;
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "选择包含 manifest.json 或 .spkg 的文件夹";
                dlg.ShowNewFolderButton = false;
                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK || string.IsNullOrWhiteSpace(dlg.SelectedPath))
                    return;

                try
                {
                    var loaded = await _concreteManager.InstallFromFolderAsync(dlg.SelectedPath);
                    string names = string.Join("、", loaded.Where(x => x?.Metadata != null).Select(x => $"{x.Metadata.Name} v{x.Metadata.Version}"));
                    _workbench.Notify("加载成功", names, PaneHealthStatus.Connected);
                    RefreshInstalledList();
                    ApplyStoreFilter();
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"加载失败：\n{ex.Message}", "工具管理", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }

        private async void OnImportSpkgClick(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "导入工具包 (.spkg)",
                Filter = "502Soon 工具包 (*.spkg;*.zip)|*.spkg;*.zip",
                Multiselect = true
            };
            if (dlg.ShowDialog() != true) return;

            foreach (var file in dlg.FileNames)
            {
                try
                {
                    var info = await _manager.InstallFromPackageFileAsync(file);
                    _workbench.Notify("导入成功", $"{info?.Metadata?.Name ?? file} v{info?.Metadata?.Version}", PaneHealthStatus.Connected);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"导入失败：\n{ex.Message}", "工具管理", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            RefreshInstalledList();
            ApplyStoreFilter();
        }

        private async void OnUpgradeOnlineClick(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string pluginId)
                await InstallOrUpgradeFromRegistryAsync(pluginId, btn);
        }

        private async void OnInstallPluginClick(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string pluginId)
                await InstallOrUpgradeFromRegistryAsync(pluginId, btn);
        }

        private async Task InstallOrUpgradeFromRegistryAsync(string pluginId, Button sourceButton)
        {
            if (_concreteManager != null)
            {
                var openWins = _concreteManager.GetActiveWindowsBlockingPlugin(pluginId);
                if (openWins != null && openWins.Count > 0)
                {
                    string list = string.Join("、", openWins.Take(4));
                    MessageBox.Show(
                        $"该工具正在使用中（已打开窗口：{list}）。\n\n请先关闭相关调试窗口后再升级。",
                        "无法升级",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
                }
            }

            object originalContent = sourceButton?.Content;
            if (sourceButton != null)
            {
                sourceButton.IsEnabled = false;
                sourceButton.Content = "准备中...";
            }

            var prog = new Progress<PluginInstallProgress>(p =>
            {
                if (sourceButton != null)
                    sourceButton.Content = p.Percent > 0 && p.Percent < 100 ? $"更新 {p.Percent:F0}%" : "激活中...";
                if (TxtStoreStatus != null)
                    TxtStoreStatus.Text = $"{p.Stage} ({p.Percent:F0}%)";
            });

            try
            {
                var result = await _manager.InstallFromRegistryAsync(pluginId, prog);
                _workbench.Notify("已更新并生效", $"{result?.Metadata?.Name ?? pluginId} v{result?.Metadata?.Version}（无需重启）", PaneHealthStatus.Connected);
                if (TxtStoreStatus != null)
                    TxtStoreStatus.Text = $"共 {_catalog.Count} 个可用工具";
                RefreshInstalledList();
                ApplyStoreFilter();
            }
            catch (Exception ex)
            {
                if (sourceButton != null)
                {
                    sourceButton.Content = originalContent;
                    sourceButton.IsEnabled = true;
                }
                if (TxtStoreStatus != null)
                    TxtStoreStatus.Text = $"操作未完成：{ex.Message}";
                MessageBox.Show(ex.Message, "工具管理", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void OnToggleToolSwitchClick(object sender, RoutedEventArgs e)
        {
            if (!(sender is CheckBox cb) || !(cb.Tag is string id)) return;
            try
            {
                _manager.SetPluginEnabled(id, cb.IsChecked == true);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "无法停用", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            RefreshInstalledList();
        }

        private async Task SilentlyUpgradeHiddenDependenciesAsync()
        {
            if (_concreteManager == null || _catalog == null) return;
            var installedHidden = _manager.GetInstalledPlugins()
                .Where(p => p.Metadata != null && PluginManagerService.IsHiddenRuntimeDependency(p.Metadata.Id, p.Metadata.Category) &&
                            !string.Equals(p.Metadata.Id, "502soon.core.host", StringComparison.OrdinalIgnoreCase))
                .ToList();

            foreach (var inst in installedHidden)
            {
                var remote = _catalog.FirstOrDefault(r => string.Equals(r.Id, inst.Metadata.Id, StringComparison.OrdinalIgnoreCase));
                if (remote == null || CompareVersions(remote.Version, inst.Metadata.Version) <= 0) continue;
                if (!_concreteManager.IsPluginCompatible(remote.ContractApiVersion, remote.MinHostVersion, out _)) continue;
                var open = _concreteManager.GetActiveWindowsBlockingPlugin(inst.Metadata.Id);
                if (open != null && open.Count > 0) continue;
                try
                {
                    await _manager.InstallFromRegistryAsync(inst.Metadata.Id);
                }
                catch { }
            }
        }

        private void OnUninstallInstalledClick(object sender, RoutedEventArgs e)
        {
            if (!(sender is Button btn) || !(btn.Tag is string id)) return;
            var target = _manager.GetInstalledPlugins().FirstOrDefault(p => string.Equals(p.Metadata.Id, id, StringComparison.OrdinalIgnoreCase));
            if (target == null || target.IsBuiltin || PluginManagerService.IsCoreDefaultTool(id)) return;

            if (_concreteManager != null)
            {
                var openWins = _concreteManager.GetActiveWindowsBlockingPlugin(id);
                if (openWins != null && openWins.Count > 0)
                {
                    MessageBox.Show(
                        $"「{target.Metadata.Name}」正在使用中（已打开窗口：{string.Join("、", openWins.Take(4))}）。\n\n请先关闭相关窗口后再删除。",
                        "无法删除",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
                }
            }

            if (MessageBox.Show($"确认删除「{target.Metadata.Name}」(v{target.Metadata.Version})？",
                    "删除工具", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                try
                {
                    _manager.UninstallPlugin(id);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message, "删除失败", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                RefreshInstalledList();
                ApplyStoreFilter();
            }
        }

        private void OnRefreshStoreClick(object sender, RoutedEventArgs e) => _ = LoadStoreAsync(notifyResult: true);

        private async void OnSaveSourceClick(object sender, RoutedEventArgs e)
        {
            _manager.RegistryUrl = TxtRegistryUrl.Text.Trim();
            await LoadStoreAsync();
        }

        private void OnStoreFilterChanged(object sender, EventArgs e) => ApplyStoreFilter();

        private static int CompareVersions(string a, string b)
        {
            return ParseSafe(a).CompareTo(ParseSafe(b));
        }

        private static Version ParseSafe(string ver)
        {
            if (string.IsNullOrWhiteSpace(ver)) return new Version(0, 0, 0);
            var clean = ver.Trim().TrimStart('v', 'V').Split('-')[0];
            return Version.TryParse(clean, out var v) ? v : new Version(0, 0, 0);
        }
    }
}
