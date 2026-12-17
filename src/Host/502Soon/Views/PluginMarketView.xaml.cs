using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Soon502.Harness.Abstractions;
using Soon502.Harness.Core.Packaging;

namespace Soon502.Host.Views
{
    public sealed class StoreCardViewModel
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string VersionText { get; set; }
        public string Category { get; set; }
        public string Summary { get; set; }
        public string DependencyHint { get; set; }
        public string SizeText { get; set; }
        public string ActionText { get; set; }
        public bool CanInstall { get; set; }
    }

    public partial class PluginMarketView : UserControl
    {
        private readonly IPluginManagerService _manager;
        private readonly IWorkbenchService _workbench;
        private List<RegistryPluginEntry> _catalog = new List<RegistryPluginEntry>();

        public PluginMarketView(IHarnessContext scope)
        {
            InitializeComponent();
            _manager = scope.Get<IPluginManagerService>(ServiceKeys.PluginManager);
            _workbench = scope.Get<IWorkbenchService>(ServiceKeys.Workbench);

            TxtRegistryUrl.Text = _manager.RegistryUrl;

            Action onChanged = () => Dispatcher.BeginInvoke(new Action(() =>
            {
                RefreshInstalledGrid();
                ApplyStoreFilter();
            }));
            _manager.PluginsChanged += onChanged;
            scope.Effect(() => _manager.PluginsChanged -= onChanged, "UnsubscribePluginMarket");

            RefreshInstalledGrid();
            Loaded += async (s, e) => await LoadStoreAsync();
        }

        private void RefreshInstalledGrid()
        {
            InstalledGrid.ItemsSource = _manager.GetInstalledPlugins();
        }

        private async Task LoadStoreAsync()
        {
            BtnRefreshStore.IsEnabled = false;
            TxtStoreStatus.Text = "正在拉取官网插件目录...";
            try
            {
                var index = await _manager.FetchRegistryAsync();
                _catalog = index.Plugins ?? new List<RegistryPluginEntry>();
                TxtStoreStatus.Text = $"已连接官网源 · 共 {_catalog.Count} 个官方插件 (更新于 {index.UpdatedAt ?? "-"})";
                ApplyStoreFilter();
            }
            catch (Exception ex)
            {
                TxtStoreStatus.Text = $"拉取官网目录失败（可切换本地源或离线导入 .spkg）: {ex.Message}";
                _catalog = new List<RegistryPluginEntry>();
                StoreCards.ItemsSource = null;
            }
            finally
            {
                BtnRefreshStore.IsEnabled = true;
            }
        }

        private void ApplyStoreFilter()
        {
            if (_catalog == null) return;
            var installedMap = _manager.GetInstalledPlugins()
                .Where(p => p.Metadata != null)
                .ToDictionary(p => p.Metadata.Id, StringComparer.OrdinalIgnoreCase);

            string cat = (CmbCategory.SelectedItem as ComboBoxItem)?.Tag as string ?? "all";
            string query = (TxtSearch.Text ?? string.Empty).Trim();

            var cards = new List<StoreCardViewModel>();
            foreach (var p in _catalog)
            {
                if (cat != "all" && !string.Equals(p.Category, cat, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!string.IsNullOrEmpty(query) &&
                    (p.Name?.IndexOf(query, StringComparison.OrdinalIgnoreCase) ?? -1) < 0 &&
                    (p.Summary?.IndexOf(query, StringComparison.OrdinalIgnoreCase) ?? -1) < 0 &&
                    (p.Id?.IndexOf(query, StringComparison.OrdinalIgnoreCase) ?? -1) < 0)
                    continue;

                bool hasInstalled = installedMap.TryGetValue(p.Id, out var inst);
                bool sameVersion = hasInstalled && string.Equals(inst.Metadata.Version, p.Version, StringComparison.OrdinalIgnoreCase);

                string actionText = sameVersion ? "已安装" : (hasInstalled ? $"升级至 v{p.Version}" : "下载安装");
                string deps = p.Dependencies != null && p.Dependencies.Count > 0
                    ? "自动级联依赖: " + string.Join(", ", p.Dependencies)
                    : $"ABI v{p.ContractApiVersion} · 独立无依赖";

                cards.Add(new StoreCardViewModel
                {
                    Id = p.Id,
                    Name = p.Name,
                    VersionText = "v" + p.Version,
                    Category = p.Category,
                    Summary = p.Summary,
                    DependencyHint = deps,
                    SizeText = p.SizeBytes > 0 ? $"{p.SizeBytes / 1024.0:F1} KB" : "官方 .spkg",
                    ActionText = actionText,
                    CanInstall = !sameVersion
                });
            }

            StoreCards.ItemsSource = cards;
        }

        private async void OnRefreshStoreClick(object sender, RoutedEventArgs e) => await LoadStoreAsync();

        private async void OnSaveSourceClick(object sender, RoutedEventArgs e)
        {
            _manager.RegistryUrl = TxtRegistryUrl.Text.Trim();
            await LoadStoreAsync();
        }

        private void OnStoreFilterChanged(object sender, EventArgs e) => ApplyStoreFilter();

        private async void OnInstallPluginClick(object sender, RoutedEventArgs e)
        {
            if (!(sender is Button btn) || !(btn.Tag is string pluginId)) return;
            ProgressBanner.Visibility = Visibility.Visible;
            InstallBar.Value = 10;
            TxtProgress.Text = $"准备安装 {pluginId}...";

            var prog = new Progress<PluginInstallProgress>(p =>
            {
                TxtProgress.Text = p.Stage;
                InstallBar.Value = p.Percent;
            });

            try
            {
                var result = await _manager.InstallFromRegistryAsync(pluginId, prog);
                _workbench.Notify("插件已热激活", $"{result?.Metadata?.Name ?? pluginId} 已安装就绪，可直接在左侧栏打开。", PaneHealthStatus.Connected);
                RefreshInstalledGrid();
                ApplyStoreFilter();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"安装插件失败:\n{ex.Message}", "插件市场", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                await Task.Delay(900);
                ProgressBanner.Visibility = Visibility.Collapsed;
            }
        }

        private async void OnImportSpkgClick(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "选择离线插件包 (.spkg)",
                Filter = "502Soon 插件包 (*.spkg;*.zip)|*.spkg;*.zip",
                Multiselect = true
            };
            if (dlg.ShowDialog() != true) return;

            foreach (var file in dlg.FileNames)
            {
                try
                {
                    var info = await _manager.InstallFromPackageFileAsync(file);
                    _workbench.Notify("离线插件已热激活", $"{info?.Metadata?.Name ?? file} 已加载完成。", PaneHealthStatus.Connected);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"导入 {file} 失败:\n{ex.Message}", "离线导入", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            RefreshInstalledGrid();
            ApplyStoreFilter();
        }

        private void OnToggleInstalledClick(object sender, RoutedEventArgs e)
        {
            if (!(sender is Button btn) || !(btn.Tag is string id)) return;
            var target = _manager.GetInstalledPlugins().FirstOrDefault(p => string.Equals(p.Metadata.Id, id, StringComparison.OrdinalIgnoreCase));
            if (target == null) return;
            if (PluginManagerService.IsCoreDefaultTool(id) || target.IsBuiltin)
            {
                MessageBox.Show("该工具为默认自带工具，不可停用或卸载，可在在线商店中升级到新版本。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            try { _manager.SetPluginEnabled(id, !target.IsEnabled); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "提示", MessageBoxButton.OK, MessageBoxImage.Information); }
            RefreshInstalledGrid();
        }

        private void OnUninstallInstalledClick(object sender, RoutedEventArgs e)
        {
            if (!(sender is Button btn) || !(btn.Tag is string id)) return;
            var target = _manager.GetInstalledPlugins().FirstOrDefault(p => string.Equals(p.Metadata.Id, id, StringComparison.OrdinalIgnoreCase));
            if (target == null) return;
            if (PluginManagerService.IsCoreDefaultTool(id) || target.IsBuiltin)
            {
                MessageBox.Show("该工具为默认自带工具，不可卸载，可在在线商店中升级到新版本。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (MessageBox.Show($"确认卸载插件「{target.Metadata.Name}」？正在运行的该插件窗口将安全释放端口并关闭。", "确认卸载",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                _manager.UninstallPlugin(id);
                RefreshInstalledGrid();
                ApplyStoreFilter();
            }
        }
    }
}
