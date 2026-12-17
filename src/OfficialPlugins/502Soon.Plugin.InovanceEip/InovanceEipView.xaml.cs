using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Soon502.Harness.Abstractions;

namespace Soon502.Plugin.InovanceEip
{
    public sealed class InovanceEipWindowDescriptor : IWindowDescriptor
    {
        public string TypeId => "502soon.window.inovance-eip";
        public string Title => "汇川 EIP 标签";
        public string Category => "plc";
        public string IconGlyph => "IN";
        public int Order => 42;
        public bool AllowMultipleInstances => true;
        public WindowSizeHint DefaultSize => new WindowSizeHint { Width = 1040, Height = 690, MinWidth = 760, MinHeight = 500 };

        public object CreateView(IHarnessContext windowScope, WindowOpenRequest request) => new InovanceEipView(windowScope, request);
    }

    public sealed class InovanceEipPlugin : IHarnessPlugin
    {
        public PluginMetadata Metadata { get; } = new PluginMetadata
        {
            Id = "502soon.plugin.inovance-eip",
            Name = "汇川 EIP 标签",
            Version = "1.0.0",
            ContractApiVersion = "1.1",
            MinHostVersion = "1.1.0",
            Category = "plc",
            IconGlyph = "IN",
            Description = "基于汇川官方 EIP 标签通信库 V2.0.2.9，支持多网卡绑定、标签读写与数组/结构体批量监控"
        };

        public IReadOnlyList<string> Inject => new[] { ServiceKeys.Workbench, ServiceKeys.NetworkInterfaces };

        public void Apply(IHarnessContext ctx)
        {
            var wb = ctx.Get<IWorkbenchService>(ServiceKeys.Workbench);
            var winReg = wb.RegisterWindow(new InovanceEipWindowDescriptor());
            ctx.Effect(() => winReg.Dispose(), "UnregisterInovanceEipWindow");

            var actReg = wb.RegisterContextAction(new ContextActionContribution
            {
                ActionId = "inovance-eip.open-debugger",
                TargetGroup = "device.endpoint",
                Title = "用「汇川 EIP 标签」连接此 PLC",
                IconGlyph = "IN",
                Order = 25,
                Execute = payload =>
                {
                    var req = new WindowOpenRequest
                    {
                        WindowTypeId = "502soon.window.inovance-eip",
                        ForceNewInstance = true
                    };
                    if (payload != null)
                        foreach (var kv in payload) req.Parameters[kv.Key] = kv.Value;
                    wb.OpenWindow(req);
                }
            });
            ctx.Effect(() => actReg.Dispose(), "UnregisterInovanceEipContextAction");
        }
    }

    public sealed class EipTagWatchRow : INotifyPropertyChanged
    {
        private static readonly Brush IdleBrush = new SolidColorBrush(Color.FromRgb(148, 163, 184));
        private static readonly Brush LiveBrush = new SolidColorBrush(Color.FromRgb(217, 119, 87));
        private static readonly Brush OkFg = new SolidColorBrush(Color.FromRgb(16, 185, 129));
        private static readonly Brush OkBg = new SolidColorBrush(Color.FromArgb(24, 16, 185, 129));
        private static readonly Brush OkBorder = new SolidColorBrush(Color.FromArgb(72, 16, 185, 129));
        private static readonly Brush WarnFg = new SolidColorBrush(Color.FromRgb(217, 119, 6));
        private static readonly Brush WarnBg = new SolidColorBrush(Color.FromArgb(26, 245, 158, 11));
        private static readonly Brush WarnBorder = new SolidColorBrush(Color.FromArgb(80, 245, 158, 11));
        private static readonly Brush IdleBg = new SolidColorBrush(Color.FromArgb(16, 148, 163, 184));
        private static readonly Brush IdleBorder = new SolidColorBrush(Color.FromArgb(48, 148, 163, 184));

        private string _detectedType = "-";
        private string _displayValue = "-";
        private string _hexValue = "-";
        private string _elapsedText = "-";
        private string _statusText = "等待读取";

        public string TagName { get; set; }
        public int ElementCount { get; set; } = 1;

        public string DetectedType
        {
            get => _detectedType;
            set { if (_detectedType != value) { _detectedType = value; OnPropertyChanged(); } }
        }

        public string DisplayValue
        {
            get => _displayValue;
            set { if (_displayValue != value) { _displayValue = value; OnPropertyChanged(); OnPropertyChanged(nameof(ValueBrush)); } }
        }

        public string HexValue
        {
            get => _hexValue;
            set { if (_hexValue != value) { _hexValue = value; OnPropertyChanged(); } }
        }

        public string ElapsedText
        {
            get => _elapsedText;
            set { if (_elapsedText != value) { _elapsedText = value; OnPropertyChanged(); } }
        }

        public string StatusText
        {
            get => _statusText;
            set
            {
                if (_statusText != value)
                {
                    _statusText = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(StatusFg));
                    OnPropertyChanged(nameof(StatusBg));
                    OnPropertyChanged(nameof(StatusBorder));
                }
            }
        }

        public Brush ValueBrush => _displayValue == "-" ? IdleBrush : LiveBrush;
        public Brush StatusFg => _statusText == "正常" ? OkFg : (_statusText.StartsWith("异常") ? WarnFg : IdleBrush);
        public Brush StatusBg => _statusText == "正常" ? OkBg : (_statusText.StartsWith("异常") ? WarnBg : IdleBg);
        public Brush StatusBorder => _statusText == "正常" ? OkBorder : (_statusText.StartsWith("异常") ? WarnBorder : IdleBorder);

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public partial class InovanceEipView : UserControl, IWindowLifecycleAware
    {
        private readonly INetworkInterfaceService _nicService;
        private readonly IPluginManagerService _pluginManager;
        private readonly IPaneController _pane;
        private readonly ObservableCollection<EipTagWatchRow> _watches = new ObservableCollection<EipTagWatchRow>();
        private readonly SemaphoreSlim _ioGate = new SemaphoreSlim(1, 1);
        private readonly DispatcherTimer _pollTimer = new DispatcherTimer();

        private int _instanceId;
        private volatile bool _isConnecting;
        private volatile bool _disposed;
        private bool _pollInFlight;
        private bool _uiReady;
        private bool _ipUserEdited;
        private bool _updatingIp;

        public void OnActivated() { }
        public void OnDeactivated() { }

        public bool CanClose(out string reason)
        {
            if (_isConnecting || _instanceId > 0)
            {
                reason = _isConnecting
                    ? "汇川 EIP 标签连接正在建立中。\n\n关闭窗口将中断连接并释放协议栈端口，是否确认关闭？"
                    : $"汇川 EIP 标签（实例 #{_instanceId}）当前已连接。\n\n关闭窗口将断开 Class 3 连接并释放 44818 端口，是否确认关闭？";
                return false;
            }
            reason = null;
            return true;
        }

        public InovanceEipView(IHarnessContext scope, WindowOpenRequest request)
        {
            InitializeComponent();
            _nicService = scope.Get<INetworkInterfaceService>(ServiceKeys.NetworkInterfaces);
            scope.TryGet<IPluginManagerService>(ServiceKeys.PluginManager, out _pluginManager);
            _pane = scope.GetPaneController();
            Console.IsHexDisplay = false;
            WatchGrid.ItemsSource = _watches;

            NicSelector.Bind(_nicService, includeAnyOption: false, includeLoopback: false, scope: scope);

            var initIp = request?.GetParam<string>("ip");
            if (!string.IsNullOrWhiteSpace(initIp))
            {
                SetPlcIpProgrammatically(initIp);
                _ipUserEdited = true;
            }
            var initLocal = request?.GetParam<string>("localIp");
            if (!string.IsNullOrWhiteSpace(initLocal)) NicSelector.SelectByIp(initLocal);

            NicSelector.SelectedNicChanged += nic => SyncPlcIpToNic(nic);
            SyncPlcIpToNic(NicSelector.SelectedNic);

            _watches.Add(new EipTagWatchRow { TagName = "TagA", ElementCount = 1 });
            _watches.Add(new EipTagWatchRow { TagName = "TagB", ElementCount = 1 });

            _pollTimer.Tick += async (s, e) => await PollBatchAsync();

            scope.Effect(() => _pollTimer.Stop(), "StopInovanceEipPollTimer");
            scope.Effect(() => { _disposed = true; DisconnectInternal(); }, "DisconnectInovanceEip");
            scope.Effect(() => Console.Dispose(), "DisposeInovanceEipConsole");

            _uiReady = true;
        }

        private void OnPlcIpTextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_uiReady || _updatingIp) return;
            _ipUserEdited = true;
        }

        private void SyncPlcIpToNic(NicInfo nic)
        {
            if (_ipUserEdited || TxtPlcIp == null) return;
            string target = nic?.IpAddress
                ?? _nicService?.GetActiveIpv4Interfaces(includeLoopback: false)?.FirstOrDefault()?.IpAddress
                ?? "127.0.0.1";
            SetPlcIpProgrammatically(target);
        }

        private void SetPlcIpProgrammatically(string ipText)
        {
            _updatingIp = true;
            try { TxtPlcIp.Text = ipText; }
            finally { _updatingIp = false; }
        }

        private EipAlignType SelectedAlign =>
            ((CmbAlign.SelectedItem as ComboBoxItem)?.Tag as string) == "inoproshop"
                ? EipAlignType.InoProShop
                : EipAlignType.Default;

        private string ResolveInstallDir()
        {
            var info = _pluginManager?.GetInstalledPlugins()
                ?.FirstOrDefault(p => string.Equals(p.Metadata?.Id, "502soon.plugin.inovance-eip", StringComparison.OrdinalIgnoreCase));
            return info?.InstallPath;
        }

        private async void OnConnectClick(object sender, RoutedEventArgs e)
        {
            if (_instanceId > 0)
            {
                DisconnectInternal();
                return;
            }

            string hostIp = NicSelector.SelectedNic?.IpAddress;
            string plcIp = TxtPlcIp.Text?.Trim();
            if (!IPAddress.TryParse(hostIp, out _))
            {
                Console.AppendSystem("请选择有效的本机出口网卡（汇川 EIP 协议栈需绑定具体本机 IP）。", isError: true);
                return;
            }
            if (!IPAddress.TryParse(plcIp, out _))
            {
                Console.AppendSystem("请输入有效的目标 PLC IP 地址。", isError: true);
                return;
            }

            string installDir = ResolveInstallDir();
            _isConnecting = true;
            BtnConnect.IsEnabled = false;
            ConnStatusPill.Status = PaneHealthStatus.Reconnecting;
            ConnStatusPill.Text = "连接中...";
            _pane?.SetStatus(PaneHealthStatus.Reconnecting, $"正在建立 EIP Class 3 → {plcIp}...");

            try
            {
                int id = await Task.Run(() => InovanceEipNativeBridge.OpenSession(installDir, hostIp, plcIp));
                if (_disposed)
                {
                    InovanceEipNativeBridge.CloseSession(id);
                    return;
                }

                _instanceId = id;
                BtnConnect.Content = "断开";
                BtnConnect.SetResourceReference(StyleProperty, "Soon502.Style.Button.Danger");
                NicSelector.IsEnabled = false;
                TxtPlcIp.IsEnabled = false;
                ConnStatusPill.Status = PaneHealthStatus.Connected;
                ConnStatusPill.Text = $"已连接 #{id}";
                _pane?.SetStatus(PaneHealthStatus.Connected, $"EIP Class 3 #{id} · {plcIp}");
                _pane?.SetSubtitle($"{plcIp} · #{id}");
                Console.AppendSystem($"汇川 EIP Class 3 连接成功 (网卡 {hostIp} → PLC {plcIp}, 实例 ID={id}, {(Environment.Is64BitProcess ? "x64" : "x86")})");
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
            int id = Interlocked.Exchange(ref _instanceId, 0);
            if (id > 0)
            {
                try { InovanceEipNativeBridge.CloseSession(id); } catch { }
            }

            Dispatcher.BeginInvoke(new Action(() =>
            {
                ChkPolling.IsChecked = false;
                BtnConnect.Content = "连接";
                BtnConnect.SetResourceReference(StyleProperty, "Soon502.Style.Button.Primary");
                NicSelector.IsEnabled = true;
                TxtPlcIp.IsEnabled = true;
                ConnStatusPill.Status = PaneHealthStatus.Idle;
                ConnStatusPill.Text = "未连接";
                _pane?.SetStatus(PaneHealthStatus.Idle, "已断开");
                _pane?.SetSubtitle(string.Empty);
            }));
        }

        private void OnResetCacheClick(object sender, RoutedEventArgs e)
        {
            try
            {
                InovanceEipNativeBridge.ClearTagCache();
                Console.AppendSystem("已调用 ResetTagInfo() 清理本地标签元信息缓存。");
            }
            catch (Exception ex)
            {
                Console.AppendSystem($"清理缓存失败: {ex.Message}", isError: true);
            }
        }

        private async void OnReadSingleClick(object sender, RoutedEventArgs e)
        {
            int id = _instanceId;
            if (id <= 0) { Console.AppendSystem("请先建立汇川 EIP 连接。", isError: true); return; }

            string tag = TxtTagName.Text?.Trim();
            if (string.IsNullOrEmpty(tag)) return;
            if (!int.TryParse(TxtElemCount.Text?.Trim(), out int count) || count < 1) count = 1;
            var align = SelectedAlign;

            await _ioGate.WaitAsync();
            var sw = Stopwatch.StartNew();
            try
            {
                var res = await Task.Run(() => InovanceEipNativeBridge.ReadSingleTag(id, tag, count, align));
                TxtWriteVal.Text = res.DisplayValue;
                Console.AppendSystem($"READ [{InovanceEipValueCodec.TypeName(res.DataType)}] {tag}({count}) => {res.DisplayValue}  |  HEX: {res.HexValue} ({sw.ElapsedMilliseconds}ms)");
            }
            catch (Exception ex)
            {
                Console.AppendSystem($"READ {tag} 失败: {ex.Message}", isError: true);
            }
            finally
            {
                _ioGate.Release();
            }
        }

        private async void OnWriteSingleClick(object sender, RoutedEventArgs e)
        {
            int id = _instanceId;
            if (id <= 0) { Console.AppendSystem("请先建立汇川 EIP 连接。", isError: true); return; }

            string tag = TxtTagName.Text?.Trim();
            if (string.IsNullOrEmpty(tag)) return;
            string typeKey = (CmbWriteType.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "INT";
            string rawVal = TxtWriteVal.Text ?? string.Empty;
            int.TryParse(TxtElemCount.Text?.Trim(), out int reqCount);
            var align = SelectedAlign;

            byte[] payload;
            EipTagType hintType;
            int count;
            try
            {
                payload = InovanceEipValueCodec.EncodeWriteValue(typeKey, rawVal, out hintType, out int inferred);
                count = reqCount > 0 ? Math.Max(reqCount, inferred) : inferred;
            }
            catch (Exception ex)
            {
                Console.AppendSystem($"写入数据格式错误: {ex.Message}", isError: true);
                return;
            }

            await _ioGate.WaitAsync();
            var sw = Stopwatch.StartNew();
            try
            {
                await Task.Run(() => InovanceEipNativeBridge.WriteSingleTag(id, tag, payload, count, hintType, align));
                Console.AppendSystem($"WRITE [{typeKey}] {tag}({count}) = {rawVal} ({payload.Length} B) 成功 ({sw.ElapsedMilliseconds}ms)");
            }
            catch (Exception ex)
            {
                Console.AppendSystem($"WRITE {tag} 失败: {ex.Message}", isError: true);
            }
            finally
            {
                _ioGate.Release();
            }
        }

        private async void OnBatchReadOnceClick(object sender, RoutedEventArgs e) => await PollBatchAsync();

        private async Task PollBatchAsync()
        {
            int id = _instanceId;
            if (_pollInFlight || id <= 0 || _watches.Count == 0) return;
            _pollInFlight = true;

            var snapshot = _watches.ToList();
            var reqList = snapshot
                .Where(w => !string.IsNullOrWhiteSpace(w.TagName))
                .Select(w => (w.TagName.Trim(), Math.Max(1, w.ElementCount)))
                .ToList();
            var align = SelectedAlign;

            if (reqList.Count == 0) { _pollInFlight = false; return; }

            await _ioGate.WaitAsync();
            var sw = Stopwatch.StartNew();
            try
            {
                var results = await Task.Run(() => InovanceEipNativeBridge.ReadTagBatch(id, reqList, align, singleMode: reqList.Count == 1));
                long ms = sw.ElapsedMilliseconds;
                for (int i = 0; i < results.Count && i < snapshot.Count; i++)
                {
                    var row = snapshot[i];
                    var r = results[i];
                    row.DetectedType = InovanceEipValueCodec.TypeName(r.DataType);
                    row.DisplayValue = r.DisplayValue;
                    row.HexValue = r.HexValue;
                    row.ElapsedText = $"{ms}ms";
                    row.StatusText = "正常";
                }
                _pane?.SetStatus(PaneHealthStatus.Connected, $"批量轮询正常 ({results.Count} 标签 · {ms}ms)");
            }
            catch (Exception ex)
            {
                foreach (var row in snapshot) row.StatusText = $"异常: {ex.Message}";
                _pane?.SetStatus(PaneHealthStatus.Warning, $"通信波动: {ex.Message}");
                Console.AppendSystem($"批量读取异常: {ex.Message}", isError: true);
            }
            finally
            {
                _ioGate.Release();
                _pollInFlight = false;
            }
        }

        private void OnPollToggle(object sender, RoutedEventArgs e)
        {
            if (ChkPolling.IsChecked == true)
            {
                if (!int.TryParse(TxtPollMs.Text?.Trim(), out int ms) || ms < 50) ms = 300;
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
            string tag = TxtTagName.Text?.Trim();
            if (string.IsNullOrEmpty(tag)) return;
            if (!int.TryParse(TxtElemCount.Text?.Trim(), out int count) || count < 1) count = 1;
            _watches.Add(new EipTagWatchRow { TagName = tag, ElementCount = count });
        }

        private void OnRemoveWatchClick(object sender, RoutedEventArgs e)
        {
            if (WatchGrid.SelectedItem is EipTagWatchRow row) _watches.Remove(row);
        }
    }
}
