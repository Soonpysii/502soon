using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Sy.Communication;
using Soon502.Harness.Abstractions;
using Soon502.Harness.Core.Resilience;
using Soon502.Harness.Core.Runtime;

namespace Soon502.Plugin.PlcCore
{
    internal sealed class PlcBrandWindowDescriptor : IWindowDescriptor
    {
        private readonly IPlcBrandDriver _driver;

        public string TypeId => $"502soon.window.plc.{_driver.BrandId}";
        public string Title => _driver.BrandName;
        public string Category => "plc";
        public string IconGlyph => _driver.IconGlyph ?? "❖";
        public int Order => _driver.Order;
        public bool AllowMultipleInstances => true;
        public WindowSizeHint DefaultSize => new WindowSizeHint { Width = 1000, Height = 680, MinWidth = 740, MinHeight = 480 };

        public PlcBrandWindowDescriptor(IPlcBrandDriver driver) => _driver = driver;

        public object CreateView(IHarnessContext windowScope, WindowOpenRequest request) =>
            new PlcWorkbenchView(_driver, windowScope, request);
    }

    public sealed class PlcCorePlugin : IHarnessPlugin, IPlcWorkbenchService
    {
        private IWorkbenchService _workbench;

        public PluginMetadata Metadata { get; } = new PluginMetadata
        {
            Id = "502soon.plugin.plc-core",
            Name = "PLC 核心引擎",
            Version = "1.0.5",
            ContractApiVersion = "1.0",
            Category = "plc",
            IconGlyph = "cpu",
            Description = "为所有 PLC 品牌插件提供 Sy.Communication 协议底层与统一抗波动调试面板服务"
        };

        public IReadOnlyList<string> Inject => new[] { ServiceKeys.Workbench };

        public void Apply(IHarnessContext ctx)
        {
            _workbench = ctx.Get<IWorkbenchService>(ServiceKeys.Workbench);
            ctx.Provide<IPlcWorkbenchService>(ServiceKeys.PlcWorkbench, this);
        }

        public IDisposable RegisterBrand(IPlcBrandDriver driver)
        {
            if (driver == null) throw new ArgumentNullException(nameof(driver));
            var winReg = _workbench.RegisterWindow(new PlcBrandWindowDescriptor(driver));
            var actReg = _workbench.RegisterContextAction(new ContextActionContribution
            {
                ActionId = $"plc.open.{driver.BrandId}",
                TargetGroup = "device.endpoint",
                Title = $"用「{driver.BrandName}」连接此设备",
                IconGlyph = driver.IconGlyph ?? "❖",
                Order = 40 + driver.Order,
                Execute = payload =>
                {
                    var req = new WindowOpenRequest
                    {
                        WindowTypeId = $"502soon.window.plc.{driver.BrandId}",
                        ForceNewInstance = true
                    };
                    if (payload != null)
                        foreach (var kv in payload) req.Parameters[kv.Key] = kv.Value;
                    _workbench.OpenWindow(req);
                }
            });

            return new ActionDisposable(() =>
            {
                actReg.Dispose();
                winReg.Dispose();
            });
        }
    }

    public sealed class PlcWatchRow : INotifyPropertyChanged
    {
        private static readonly Brush IdleTextBrush = new SolidColorBrush(Color.FromRgb(148, 163, 184));
        private static readonly Brush LiveValueBrush = new SolidColorBrush(Color.FromRgb(217, 119, 87));
        private static readonly Brush OkFg = new SolidColorBrush(Color.FromRgb(16, 185, 129));
        private static readonly Brush OkBg = new SolidColorBrush(Color.FromArgb(24, 16, 185, 129));
        private static readonly Brush OkBorder = new SolidColorBrush(Color.FromArgb(72, 16, 185, 129));
        private static readonly Brush WarnFg = new SolidColorBrush(Color.FromRgb(217, 119, 6));
        private static readonly Brush WarnBg = new SolidColorBrush(Color.FromArgb(26, 245, 158, 11));
        private static readonly Brush WarnBorder = new SolidColorBrush(Color.FromArgb(80, 245, 158, 11));
        private static readonly Brush IdleBg = new SolidColorBrush(Color.FromArgb(16, 148, 163, 184));
        private static readonly Brush IdleBorder = new SolidColorBrush(Color.FromArgb(48, 148, 163, 184));

        private string _value = "-";
        private string _elapsed = "-";
        private string _status = "等待读取";

        public string Name { get; set; }
        public string Address { get; set; }
        public string DataType { get; set; }

        public string Value
        {
            get => _value;
            set { if (_value != value) { _value = value; OnPropertyChanged(); OnPropertyChanged(nameof(ValueBrush)); } }
        }

        public string Elapsed
        {
            get => _elapsed;
            set { if (_elapsed != value) { _elapsed = value; OnPropertyChanged(); } }
        }

        public string Status
        {
            get => _status;
            set
            {
                if (_status != value)
                {
                    _status = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(StatusFg));
                    OnPropertyChanged(nameof(StatusBg));
                    OnPropertyChanged(nameof(StatusBorder));
                }
            }
        }

        public Brush ValueBrush => _value == "-" ? IdleTextBrush : LiveValueBrush;
        public Brush StatusFg => _status == "正常" ? OkFg : (_status.StartsWith("波动") ? WarnFg : IdleTextBrush);
        public Brush StatusBg => _status == "正常" ? OkBg : (_status.StartsWith("波动") ? WarnBg : IdleBg);
        public Brush StatusBorder => _status == "正常" ? OkBorder : (_status.StartsWith("波动") ? WarnBorder : IdleBorder);

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public partial class PlcWorkbenchView : UserControl, IWindowLifecycleAware
    {
        private readonly IPlcBrandDriver _driver;
        private readonly IPaneController _pane;
        private readonly IProfileStoreService _store;
        private readonly INetworkInterfaceService _nicService;
        private readonly IPluginManagerService _pluginManager;
        private readonly ObservableCollection<PlcWatchRow> _watches = new ObservableCollection<PlcWatchRow>();
        private readonly SemaphoreSlim _ioGate = new SemaphoreSlim(1, 1);
        private readonly ChannelResilienceGuard _resilience = new ChannelResilienceGuard(2, 5, 1000, 8000);
        private readonly DispatcherTimer _pollTimer = new DispatcherTimer();
        private PlcSessionHandle _session;
        private bool _pollInFlight;
        private volatile bool _isConnecting;
        private volatile bool _disposed;
        private bool _uiReady;
        private bool _ipUserEdited;
        private bool _updatingIp;

        public void OnActivated() { }
        public void OnDeactivated() { }

        public bool CanClose(out string reason)
        {
            if (_isConnecting || _session != null)
            {
                reason = _isConnecting
                    ? $"「{_driver.BrandName}」正在建立连接中。\n\n关闭窗口将中断连接并释放端口，是否确认关闭？"
                    : $"「{_driver.BrandName}」当前已连接 PLC。\n\n关闭窗口将立即断开连接并释放占用端口，是否确认关闭？";
                return false;
            }
            reason = null;
            return true;
        }

        private string ProfileStoreKey => $"plc-profiles-{_driver.BrandId}";

        public PlcWorkbenchView(IPlcBrandDriver driver, IHarnessContext scope, WindowOpenRequest request)
        {
            InitializeComponent();
            _driver = driver;
            _pane = scope.GetPaneController();
            scope.TryGet<IProfileStoreService>(ServiceKeys.ProfileStore, out _store);
            scope.TryGet<IPluginManagerService>(ServiceKeys.PluginManager, out _pluginManager);

            Console.IsHexDisplay = false;
            WatchGrid.ItemsSource = _watches;

            TxtBrandHeader.Text = driver.BrandName;
            CmbModel.ItemsSource = driver.Models;
            if (driver.Models.Count > 0) CmbModel.SelectedIndex = 0;
            TxtPort.Text = driver.DefaultPort.ToString();

            PanelRackSlot.Visibility = driver.ShowRackSlot ? Visibility.Visible : Visibility.Collapsed;
            PanelStation.Visibility = driver.ShowStation ? Visibility.Visible : Visibility.Collapsed;
            if (!string.IsNullOrEmpty(driver.ExtraParamLabel))
            {
                LblExtra.Text = driver.ExtraParamLabel;
                TxtExtra.Text = driver.ExtraParamDefault ?? string.Empty;
            }
            else
            {
                PanelExtra.Visibility = Visibility.Collapsed;
            }

            if (driver.AddressHints != null && driver.AddressHints.Count > 0)
            {
                TxtAddressHints.Text = "示例: " + string.Join(" / ", driver.AddressHints);
                TxtAddr.Text = driver.AddressHints[0];
                foreach (var hint in driver.AddressHints.Take(3))
                {
                    _watches.Add(new PlcWatchRow { Name = $"示例 {hint}", Address = hint, DataType = "Int16" });
                }
            }

            if (scope.TryGet<INetworkInterfaceService>(ServiceKeys.NetworkInterfaces, out _nicService))
            {
                NicSelector.Bind(_nicService, includeAnyOption: true, includeLoopback: true, scope: scope);
            }

            LoadSavedProfiles();

            var initIp = request?.GetParam<string>("ip");
            if (!string.IsNullOrWhiteSpace(initIp))
            {
                SetIpProgrammatically(initIp);
                _ipUserEdited = true;
            }
            var initLocal = request?.GetParam<string>("localIp");
            if (!string.IsNullOrWhiteSpace(initLocal)) NicSelector.SelectByIp(initLocal);

            NicSelector.SelectedNicChanged += OnSelectedNicChanged;
            SyncIpToNic(NicSelector.SelectedNic);
            _uiReady = true;

            _pollTimer.Tick += async (s, e) => await PollAllAsync();

            scope.Effect(() => _pollTimer.Stop(), "StopPlcPollTimer");
            scope.Effect(() => { _disposed = true; DisconnectInternal(); }, "DisconnectPlcSession");
            scope.Effect(() => Console.Dispose(), "DisposePlcConsole");
        }

        private void OnSelectedNicChanged(NicInfo nic) => SyncIpToNic(nic);

        private void OnIpTextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_uiReady || _updatingIp) return;
            _ipUserEdited = true;
        }

        private void SyncIpToNic(NicInfo nic)
        {
            if (_ipUserEdited || TxtIp == null) return;
            string targetIp = ResolveDefaultIpForNic(nic);
            if (!string.IsNullOrWhiteSpace(targetIp))
            {
                SetIpProgrammatically(targetIp);
            }
        }

        private string ResolveDefaultIpForNic(NicInfo nic)
        {
            if (nic != null && IPAddress.TryParse(nic.IpAddress, out var ip))
            {
                if (!IPAddress.Any.Equals(ip)) return nic.IpAddress;
            }
            var firstPhysical = _nicService?.GetActiveIpv4Interfaces(includeLoopback: false)?.FirstOrDefault();
            return firstPhysical?.IpAddress ?? "127.0.0.1";
        }

        private void SetIpProgrammatically(string ipText)
        {
            _updatingIp = true;
            try
            {
                TxtIp.Text = ipText;
            }
            finally
            {
                _updatingIp = false;
            }
        }

        private async void OnConnectClick(object sender, RoutedEventArgs e)
        {
            if (_session != null)
            {
                DisconnectInternal();
                return;
            }

            var cfg = BuildConfigFromUi();
            _isConnecting = true;
            BtnConnect.IsEnabled = false;
            ConnStatusPill.Status = PaneHealthStatus.Reconnecting;
            ConnStatusPill.Text = "连接中...";
            _pane?.SetStatus(PaneHealthStatus.Reconnecting, $"正在连接 {cfg.IpAddress}:{cfg.Port}...");
            try
            {
                var handle = await Task.Run(() => _driver.Connect(cfg));
                if (_disposed)
                {
                    try { handle?.Dispose(); } catch { }
                    return;
                }
                _session = handle;
                _resilience.MarkConnected(handle.Summary);
                BtnConnect.Content = "断开";
                BtnConnect.SetResourceReference(StyleProperty, "Soon502.Style.Button.Danger");
                SetConnectionInputsEnabled(false);
                ConnStatusPill.Status = PaneHealthStatus.Connected;
                ConnStatusPill.Text = "已连接";
                _pane?.SetStatus(PaneHealthStatus.Connected, handle.Summary);
                _pane?.SetSubtitle($"{cfg.Model} · {cfg.IpAddress}:{cfg.Port}");
                Console.AppendSystem($"连接成功: {handle.Summary}");
            }
            catch (Exception ex)
            {
                DisconnectInternal();
                Console.AppendSystem($"连接失败: {ex.Message}", isError: true);
            }
            finally
            {
                _isConnecting = false;
                BtnConnect.IsEnabled = true;
            }
        }

        private void DisconnectInternal()
        {
            _isConnecting = false;
            _pollTimer.Stop();
            var h = _session;
            _session = null;
            if (h != null)
            {
                try { h.Dispose(); } catch { }
            }

            Dispatcher.BeginInvoke(new Action(() =>
            {
                ChkPoll.IsChecked = false;
                BtnConnect.Content = "连接";
                BtnConnect.SetResourceReference(StyleProperty, "Soon502.Style.Button.Primary");
                SetConnectionInputsEnabled(true);
                ConnStatusPill.Status = PaneHealthStatus.Idle;
                ConnStatusPill.Text = "未连接";
                _pane?.SetStatus(PaneHealthStatus.Idle, "已断开");
                _pane?.SetSubtitle(string.Empty);
            }));
        }

        private void SetConnectionInputsEnabled(bool enabled)
        {
            CmbModel.IsEnabled = enabled;
            TxtIp.IsEnabled = enabled;
            TxtPort.IsEnabled = enabled;
            TxtRack.IsEnabled = enabled;
            TxtSlot.IsEnabled = enabled;
            TxtStation.IsEnabled = enabled;
            TxtExtra.IsEnabled = enabled;
            NicSelector.IsEnabled = enabled;
        }

        private async void OnReadClick(object sender, RoutedEventArgs e)
        {
            var addr = TxtAddr.Text?.Trim();
            var type = (CmbType.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Int16";
            var res = await ReadTypedAsync(addr, type);
            if (res.ok)
            {
                TxtVal.Text = res.value;
                Console.AppendSystem($"READ [{type}] {addr} => {res.value} ({res.ms}ms)");
            }
            else
            {
                Console.AppendSystem($"READ [{type}] {addr} 失败: {res.err}", isError: true);
            }
        }

        private async void OnWriteClick(object sender, RoutedEventArgs e)
        {
            var cli = _session?.Client;
            if (cli == null) { Console.AppendSystem("请先连接 PLC。", isError: true); return; }

            var addr = TxtAddr.Text?.Trim();
            var type = (CmbType.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Int16";
            var raw = TxtVal.Text?.Trim() ?? string.Empty;

            await _ioGate.WaitAsync();
            try
            {
                OperateResult r = await Task.Run(() =>
                {
                    switch (type)
                    {
                        case "Bool": return cli.Write(addr, raw == "1" || string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase));
                        case "Int16": return cli.Write(addr, short.Parse(raw));
                        case "UInt16": return cli.Write(addr, ushort.Parse(raw));
                        case "Int32": return cli.Write(addr, int.Parse(raw));
                        case "Float": return cli.Write(addr, float.Parse(raw));
                        case "Double": return cli.Write(addr, double.Parse(raw));
                        case "String": return cli.Write(addr, raw);
                        default: return new OperateResult("不支持的数据类型");
                    }
                });
                Console.AppendSystem(r.IsSuccess ? $"WRITE [{type}] {addr} = {raw} 成功" : $"WRITE 失败: {r.Message}", !r.IsSuccess);
            }
            catch (Exception ex)
            {
                Console.AppendSystem($"WRITE 异常已隔离: {ex.Message}", isError: true);
            }
            finally
            {
                _ioGate.Release();
            }
        }

        private async Task<(bool ok, string value, string err, long ms)> ReadTypedAsync(string addr, string type)
        {
            var cli = _session?.Client;
            if (cli == null) return (false, null, "未连接", 0);
            if (!await _ioGate.WaitAsync(1500)) return (false, null, "通道忙", 0);

            var sw = Stopwatch.StartNew();
            try
            {
                return await Task.Run(() =>
                {
                    switch (type)
                    {
                        case "Bool": { var r = cli.ReadBool(addr); return (r.IsSuccess, r.Content.ToString(), r.Message, sw.ElapsedMilliseconds); }
                        case "Int16": { var r = cli.ReadInt16(addr); return (r.IsSuccess, r.Content.ToString(), r.Message, sw.ElapsedMilliseconds); }
                        case "UInt16": { var r = cli.ReadUInt16(addr); return (r.IsSuccess, r.Content.ToString(), r.Message, sw.ElapsedMilliseconds); }
                        case "Int32": { var r = cli.ReadInt32(addr); return (r.IsSuccess, r.Content.ToString(), r.Message, sw.ElapsedMilliseconds); }
                        case "Float": { var r = cli.ReadFloat(addr); return (r.IsSuccess, r.Content.ToString("F4"), r.Message, sw.ElapsedMilliseconds); }
                        case "Double": { var r = cli.ReadDouble(addr); return (r.IsSuccess, r.Content.ToString("F6"), r.Message, sw.ElapsedMilliseconds); }
                        case "String": { var r = cli.ReadString(addr, 12); return (r.IsSuccess, r.Content, r.Message, sw.ElapsedMilliseconds); }
                        default: return (false, null, "未知类型", sw.ElapsedMilliseconds);
                    }
                });
            }
            catch (Exception ex)
            {
                return (false, null, ex.Message, sw.ElapsedMilliseconds);
            }
            finally
            {
                _ioGate.Release();
            }
        }

        private async Task PollAllAsync()
        {
            if (_pollInFlight || _session == null || _watches.Count == 0) return;
            _pollInFlight = true;
            try
            {
                foreach (var w in _watches)
                {
                    if (_session == null) break;
                    var res = await ReadTypedAsync(w.Address, w.DataType);
                    if (res.ok)
                    {
                        w.Value = res.value;
                        w.Elapsed = $"{res.ms}ms";
                        w.Status = "正常";
                        _resilience.MarkConnected();
                        _pane?.SetStatus(PaneHealthStatus.Connected, "轮询正常");
                    }
                    else
                    {
                        w.Status = $"波动: {res.err}";
                        bool trip = _resilience.RecordFailure(res.err);
                        _pane?.SetStatus(PaneHealthStatus.Warning, $"通信波动 ({_resilience.ConsecutiveFailures}次): {res.err}");
                        if (trip)
                        {
                            _pollTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(2000, _pollTimer.Interval.TotalMilliseconds));
                        }
                    }
                }
            }
            finally
            {
                _pollInFlight = false;
            }
        }

        private PlcConnectionConfig BuildConfigFromUi()
        {
            int.TryParse(TxtPort.Text?.Trim(), out int port);
            byte.TryParse(TxtRack.Text?.Trim(), out byte rack);
            byte.TryParse(TxtSlot.Text?.Trim(), out byte slot);
            byte.TryParse(TxtStation.Text?.Trim(), out byte station);
            return new PlcConnectionConfig
            {
                ProfileName = $"{CmbModel.SelectedItem} @ {TxtIp.Text?.Trim()}:{port}",
                Model = CmbModel.SelectedItem?.ToString() ?? _driver.Models.FirstOrDefault(),
                IpAddress = TxtIp.Text?.Trim(),
                Port = port > 0 ? port : _driver.DefaultPort,
                LocalBindIp = NicSelector.SelectedNic?.IpAddress ?? "0.0.0.0",
                Rack = rack,
                Slot = slot,
                Station = station,
                ExtraParam = TxtExtra.Text?.Trim()
            };
        }

        private void LoadSavedProfiles()
        {
            var saved = _store?.Load<List<PlcConnectionConfig>>(ProfileStoreKey, new List<PlcConnectionConfig>()) ?? new List<PlcConnectionConfig>();
            CmbSavedProfiles.ItemsSource = saved;
            PanelSavedProfiles.Visibility = saved.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void OnExportDllClick(object sender, RoutedEventArgs e)
        {
            var cfg = BuildConfigFromUi();
            var points = _watches.Select(w => new PlcExportPoint
            {
                Name = w.Name,
                Address = w.Address,
                DataType = w.DataType
            }).ToList();

            var dlg = new SaveFileDialog
            {
                Title = $"导出 {_driver.BrandName} 集成 DLL",
                Filter = ".NET 程序集 (*.dll)|*.dll",
                FileName = PlcSdkExporter.SuggestDefaultDllFileName(_driver.BrandId, cfg.Model),
                DefaultExt = ".dll"
            };
            if (dlg.ShowDialog() != true) return;

            string syPath = null;
            var coreInfo = _pluginManager?.GetInstalledPlugins()
                ?.FirstOrDefault(p => string.Equals(p.Metadata?.Id, "502soon.plugin.plc-core", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(coreInfo?.InstallPath))
            {
                var candidate = Path.Combine(coreInfo.InstallPath, "deps", "Sy.Communication.dll");
                if (File.Exists(candidate)) syPath = candidate;
            }

            var req = new PlcSdkExportRequest
            {
                BrandId = _driver.BrandId,
                BrandName = _driver.BrandName,
                Config = cfg,
                WatchPoints = points,
                OutputDllPath = dlg.FileName,
                SyCommunicationDllPath = syPath
            };

            BtnExportDll.IsEnabled = false;
            BtnExportDll.Content = "编译中...";
            try
            {
                var res = await Task.Run(() => PlcSdkExporter.Export(req));
                Console.AppendSystem($"已导出集成 DLL: {res.DllPath}（类 {res.NamespaceName}.{res.ClassName}，含 {res.TypedPointCount} 个强类型点位）");
                var open = MessageBox.Show(
                    $"集成 DLL 编译成功！\n\n程序集：{Path.GetFileName(res.DllPath)}\n目标类：{res.NamespaceName}.{res.ClassName}\n已固化点位：{res.TypedPointCount} 个\n附带文件：XML 智能提示、Sy.Communication.dll、源码与调用示例\n\n是否立即打开输出文件夹？",
                    "导出 DLL 成功",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information);
                if (open == MessageBoxResult.Yes)
                {
                    try { Process.Start("explorer.exe", $"/select,\"{res.DllPath}\""); } catch { }
                }
            }
            catch (Exception ex)
            {
                Console.AppendSystem($"导出 DLL 失败: {ex.Message}", isError: true);
                MessageBox.Show($"导出 DLL 失败：\n{ex.Message}", "导出失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                BtnExportDll.IsEnabled = true;
                BtnExportDll.Content = "导出 DLL";
            }
        }

        private void OnSaveProfileClick(object sender, RoutedEventArgs e)
        {
            if (_store == null) return;
            var cfg = BuildConfigFromUi();
            var list = _store.Load<List<PlcConnectionConfig>>(ProfileStoreKey, new List<PlcConnectionConfig>()) ?? new List<PlcConnectionConfig>();
            list.RemoveAll(p => string.Equals(p.ProfileName, cfg.ProfileName, StringComparison.OrdinalIgnoreCase));
            list.Insert(0, cfg);
            _store.Save(ProfileStoreKey, list.Take(20).ToList());
            LoadSavedProfiles();
            Console.AppendSystem($"已保存常用设备配置: {cfg.ProfileName}");
        }

        private void OnSavedProfileSelected(object sender, SelectionChangedEventArgs e)
        {
            if (!(CmbSavedProfiles.SelectedItem is PlcConnectionConfig cfg)) return;
            CmbModel.SelectedItem = cfg.Model;
            SetIpProgrammatically(cfg.IpAddress);
            _ipUserEdited = true;
            TxtPort.Text = cfg.Port.ToString();
            TxtRack.Text = cfg.Rack.ToString();
            TxtSlot.Text = cfg.Slot.ToString();
            TxtStation.Text = cfg.Station.ToString();
            TxtExtra.Text = cfg.ExtraParam;
            NicSelector.SelectByIp(cfg.LocalBindIp);
        }

        private void OnPollChanged(object sender, RoutedEventArgs e)
        {
            if (ChkPoll.IsChecked == true)
            {
                if (!int.TryParse(TxtPollMs.Text?.Trim(), out int ms) || ms < 100) ms = 500;
                _pollTimer.Interval = TimeSpan.FromMilliseconds(ms);
                _pollTimer.Start();
            }
            else
            {
                _pollTimer.Stop();
            }
        }

        private void OnAddWatchClick(object sender, RoutedEventArgs e)
        {
            var addr = TxtAddr.Text?.Trim();
            var type = (CmbType.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Int16";
            if (string.IsNullOrEmpty(addr)) return;
            _watches.Add(new PlcWatchRow { Name = $"点位 {addr}", Address = addr, DataType = type });
        }

        private void OnRemoveWatchClick(object sender, RoutedEventArgs e)
        {
            if (WatchGrid.SelectedItem is PlcWatchRow row) _watches.Remove(row);
        }
    }
}
