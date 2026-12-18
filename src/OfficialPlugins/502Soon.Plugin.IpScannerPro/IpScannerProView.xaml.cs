using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using Soon502.Harness.Abstractions;
using Soon502.Plugin.IpScannerPro.Engine;

namespace Soon502.Plugin.IpScannerPro
{
    public sealed class IpScannerProWindowDescriptor : IWindowDescriptor
    {
        public string TypeId => "502soon.window.ip-scanner-pro";
        public string Title => "网络检索 PRO";
        public string Category => "network";
        public string IconGlyph => "radar";
        public int Order => 31;
        public bool AllowMultipleInstances => true;
        public WindowSizeHint DefaultSize => new WindowSizeHint { Width = 1180, Height = 700, MinWidth = 860, MinHeight = 500 };

        public object CreateView(IHarnessContext windowScope, WindowOpenRequest request) => new IpScannerProView(windowScope);
    }

    public sealed class IpScannerProPlugin : IHarnessPlugin
    {
        public PluginMetadata Metadata { get; } = new PluginMetadata
        {
            Id = "502soon.plugin.ip-scanner-pro",
            Name = "网络检索 PRO",
            Version = "1.0.1",
            ContractApiVersion = "1.1",
            MinHostVersion = "1.1.0",
            Category = "network",
            IconGlyph = "radar",
            Description = "局域网二层 ARP 扫描、任意网段发现、EtherNet/IP 与 mDNS 被动监听、IP 冲突检测、设备角色识别与历史导出"
        };

        public IReadOnlyList<string> Inject => new[] { ServiceKeys.Workbench, ServiceKeys.NetworkInterfaces };

        public void Apply(IHarnessContext ctx)
        {
            var workbench = ctx.Get<IWorkbenchService>(ServiceKeys.Workbench);
            var reg = workbench.RegisterWindow(new IpScannerProWindowDescriptor());
            ctx.Effect(() => reg.Dispose(), "UnregisterIpScannerProWindow");
        }
    }

    public partial class IpScannerProView : UserControl, IWindowLifecycleAware
    {
        private static readonly int[] IndustrialPorts = { 502, 102, 44818, 9600, 5007, 80, 443 };
        private readonly IWorkbenchService _workbench;
        private readonly INetworkInterfaceService _nicService;
        private readonly IProfileStoreService _store;
        private readonly IPaneController _pane;
        private readonly DeviceStore _deviceStore = new DeviceStore();
        private readonly ObservableCollection<DeviceRow> _filteredRows = new ObservableCollection<DeviceRow>();
        private readonly List<DeviceRow> _displayRows = new List<DeviceRow>();
        private readonly List<ScanHistoryEntry> _history = new List<ScanHistoryEntry>();
        private readonly HashSet<string> _favorites;
        private readonly DispatcherTimer _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        private CancellationTokenSource _cts;
        private PassiveDiscovery _passive;
        private RawArpScanner _rawScanner;
        private ScanRangePlan _plan;
        private ScanMode _mode = ScanMode.Quick;
        private bool _uiReady;
        private bool _viewingHistory;
        private bool _rangeAuto = true;
        private bool _updatingRange;
        private long _totalCount;
        private long _doneCount;
        private int _lastStoreVersion = -1;
        private ScanHistoryEntry _selectedHistory;

        public void OnActivated() { }
        public void OnDeactivated() { }

        public bool CanClose(out string reason)
        {
            if (_cts != null)
            {
                reason = "当前正在执行网络扫描或被动监听。\n\n关闭窗口将立即中断扫描并释放网卡监听，是否确认关闭？";
                return false;
            }
            reason = null;
            return true;
        }

        public IpScannerProView(IHarnessContext scope)
        {
            InitializeComponent();
            _workbench = scope.Get<IWorkbenchService>(ServiceKeys.Workbench);
            _nicService = scope.Get<INetworkInterfaceService>(ServiceKeys.NetworkInterfaces);
            scope.TryGet<IProfileStoreService>(ServiceKeys.ProfileStore, out _store);
            _pane = scope.GetPaneController();

            _favorites = new HashSet<string>(_store?.Load<List<string>>("ipscannerpro-favorites", new List<string>()) ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            var savedHistory = _store?.Load<List<ScanHistoryEntry>>("ipscannerpro-history", new List<ScanHistoryEntry>());
            if (savedHistory != null) _history.AddRange(savedHistory.Take(10));
            HistoryList.ItemsSource = _history;

            ResultsGrid.ItemsSource = _filteredRows;
            _uiTimer.Tick += OnUiTimerTick;
            _uiTimer.Start();

            NicSelector.SelectedNicChanged += nic =>
            {
                if (nic != null && _rangeAuto && _uiReady)
                {
                    SetRangeForMode();
                }
            };
            NicSelector.Bind(_nicService, includeAnyOption: false, includeLoopback: false, scope: scope);
            _uiReady = true;
            SetRangeForMode();
            scope.Effect(() => StopScanInternal(false), "CancelIpScannerProScan");
        }

        private ScanMode GetSelectedMode()
        {
            var item = CmbMode.SelectedItem as ComboBoxItem;
            string tag = item?.Tag as string ?? "quick";
            if (tag == "full") return ScanMode.Full;
            if (tag == "custom") return ScanMode.Custom;
            return ScanMode.Quick;
        }

        private void OnModeChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_uiReady) return;
            _mode = GetSelectedMode();
            _rangeAuto = _mode != ScanMode.Custom;
            SetRangeForMode();
        }

        private void SetRangeForMode()
        {
            if (!_uiReady) return;
            _updatingRange = true;
            try
            {
                if (_mode == ScanMode.Quick) TxtRange.Text = "192.168.0.0/16";
                else if (_mode == ScanMode.Full) TxtRange.Text = "10.0.0.0/8,172.16.0.0/12,192.168.0.0/16";
                else if (string.IsNullOrWhiteSpace(TxtRange.Text) || TxtRange.Text == "192.168.0.0/16" || TxtRange.Text.StartsWith("10.0.0.0/8"))
                    TxtRange.Text = _nicService != null && NicSelector.SelectedNic != null ? _nicService.SuggestScanRange(NicSelector.SelectedNic) : "192.168.1.0/24";
            }
            finally
            {
                _updatingRange = false;
            }
        }

        private void OnRangeTextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_uiReady || _updatingRange) return;
            if (_mode == ScanMode.Custom) _rangeAuto = false;
        }

        private void OnFilterChanged(object sender, RoutedEventArgs e)
        {
            if (_uiReady) ApplyFilter();
        }

        private void OnUiTimerTick(object sender, EventArgs e)
        {
            if (!_uiReady) return;
            if (!_viewingHistory && _deviceStore.Version != _lastStoreVersion)
            {
                _lastStoreVersion = _deviceStore.Version;
                _displayRows.Clear();
                _displayRows.AddRange(_deviceStore.Snapshot());
                ApplyFilter();
            }
            int online = _displayRows.Count;
            int conflicts = _displayRows.Count(r => r.IsConflict);
            if (_cts != null)
            {
                double pct = _totalCount > 0 ? Math.Min(100.0, _doneCount * 100.0 / _totalCount) : 0;
                ScanProgress.Value = pct;
                if (_doneCount > 0 && _totalCount > 0)
                    ScanStatusPill.Text = $"扫描中 {pct:F0}%";
            }
            TxtSummary.Text = $"{_doneCount}/{_totalCount}  │  在线: {online} 台  │  冲突: {conflicts} 台";
            _pane?.SetSubtitle($"{online} 在线");
        }

        private void ApplyFilter()
        {
            string q = (TxtFilter.Text ?? string.Empty).Trim();
            bool conflictOnly = ChkConflictOnly.IsChecked == true;
            bool favOnly = ChkFavoritesOnly.IsChecked == true;
            _filteredRows.Clear();
            foreach (var r in _displayRows.OrderBy(x => x.SortKey))
            {
                r.IsFavorite = _favorites.Contains(r.Ip);
                if (conflictOnly && !r.IsConflict) continue;
                if (favOnly && !r.IsFavorite) continue;
                if (!string.IsNullOrEmpty(q))
                {
                    bool match = (r.Ip?.IndexOf(q, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 ||
                                 (r.Mac?.IndexOf(q, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 ||
                                 (r.Vendor?.IndexOf(q, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 ||
                                 (r.DeviceRole?.IndexOf(q, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 ||
                                 (r.HostName?.IndexOf(q, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 ||
                                 (r.OpenPorts?.IndexOf(q, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 ||
                                 (r.EipProduct?.IndexOf(q, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0;
                    if (!match) continue;
                }
                _filteredRows.Add(r);
            }
        }

        private async void OnScanClick(object sender, RoutedEventArgs e)
        {
            _mode = GetSelectedMode();
            if (_mode == ScanMode.Full)
            {
                var confirm = MessageBox.Show(
                    "全扫档将扫描 10.0.0.0/8、172.16.0.0/12、192.168.0.0/16，共约 1770 万个地址，预计需要 5~6 分钟。\n\n确认继续执行全扫吗？",
                    "全扫确认",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning,
                    MessageBoxResult.No);
                if (confirm != MessageBoxResult.Yes) return;
            }
            var plan = ScanRangePlanner.Create(_mode, TxtRange.Text);
            if (plan.TotalCount <= 0)
            {
                TxtSummary.Text = "未解析出有效范围，请输入 CIDR 或起止 IP";
                return;
            }
            var nic = NicSelector.SelectedNic;
            if (nic == null)
            {
                MessageBox.Show("请先选择本机网卡。", "网络检索 PRO", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            bool pcapAvailable = PcapNative.IsAvailable();
            if (!pcapAvailable)
            {
                string prompt = _mode == ScanMode.Full
                    ? "全扫档需要安装 Npcap 才能发送原始 ARP 请求。\n\n是否打开 Npcap 官方下载页面？"
                    : "未检测到 Npcap，将降级为当前网卡同网段 Ping/SendARP 扫描（不支持任意网段二层 ARP）。\n\n是否打开 Npcap 官方下载页面？";
                var openDl = MessageBox.Show(prompt, "未检测到 Npcap", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.Yes);
                if (openDl == MessageBoxResult.Yes)
                {
                    try { Process.Start("https://npcap.com/#download"); } catch { }
                }
                if (_mode == ScanMode.Full) return;
                if (_mode == ScanMode.Custom && plan.TotalCount > 4096)
                {
                    MessageBox.Show("降级模式自定义范围最多支持 4096 个地址。", "降级模式限制", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }

            StopScanInternal(false);
            _viewingHistory = false;
            _selectedHistory = null;
            HistoryPanel.Visibility = Visibility.Collapsed;
            _deviceStore.Clear();
            _displayRows.Clear();
            _filteredRows.Clear();
            _plan = plan;
            _totalCount = plan.TotalCount;
            _doneCount = 0;
            _lastStoreVersion = -1;

            var cts = new CancellationTokenSource();
            _cts = cts;
            var ct = cts.Token;
            BtnScan.IsEnabled = false;
            BtnStop.IsEnabled = true;
            ScanProgress.Value = 0;
            ScanStatusPill.Status = PaneHealthStatus.Connected;
            ScanStatusPill.Text = "准备中";
            bool passive = ChkPassive.IsChecked == true;
            bool probePorts = ChkProbePorts.IsChecked == true;
            bool resolveHost = ChkResolveHost.IsChecked == true;
            IPAddress.TryParse(nic.IpAddress, out var localIp);

            _rawScanner = null;
            bool rawOpened = false;
            if (pcapAvailable)
            {
                try
                {
                    _rawScanner = new RawArpScanner(PcapNative.GetDeviceName(nic), nic.MacAddress, localIp);
                    rawOpened = _rawScanner.Open();
                    if (rawOpened)
                    {
                        _rawScanner.StartReceive((ip, mac, ttl, src) =>
                        {
                            _deviceStore.Observe(new DeviceObservation { Ip = ip, Mac = mac, Source = src, Ttl = ttl });
                        });
                    }
                }
                catch { rawOpened = false; }
            }

            if (passive)
            {
                _passive = new PassiveDiscovery();
                _passive.Observed += obs => _deviceStore.Observe(obs);
                _passive.Warning += msg => Dispatcher.BeginInvoke(new Action(() => { TxtSummary.Text = msg; }));
                try { _passive.Start(); } catch { }
            }

            try
            {
                if (passive)
                {
                    int preListenMs = 10000;
                    ScanStatusPill.Text = $"被动监听 {preListenMs / 1000}s";
                    await Task.Delay(preListenMs, ct).ConfigureAwait(true);
                }

                IEnumerable<uint> targets;
                long effectiveTotal = plan.TotalCount;
                if (rawOpened)
                {
                    targets = plan.Enumerate();
                    ScanStatusPill.Text = "主动 ARP 扫描中";
                }
                else
                {
                    if (_mode == ScanMode.Quick)
                    {
                        var fallback = BuildFallback24(localIp, nic);
                        targets = fallback.Enumerate();
                        effectiveTotal = fallback.TotalCount;
                        _totalCount = effectiveTotal;
                        TxtSummary.Text = "未检测到 Npcap，已降级为当前 /24 网段扫描";
                    }
                    else
                    {
                        targets = plan.Enumerate();
                    }
                    ScanStatusPill.Status = PaneHealthStatus.Warning;
                    ScanStatusPill.Text = "降级扫描中";
                }

                if (rawOpened)
                {
                    await _rawScanner.ScanAsync(targets, (ip, mac, ttl, src) =>
                    {
                        _deviceStore.Observe(new DeviceObservation { Ip = ip, Mac = mac, Source = src, Ttl = ttl });
                    }, _mode == ScanMode.Full ? 50000 : 16000, sent =>
                    {
                        _doneCount = Math.Min(sent, long.MaxValue);
                    }, ct).ConfigureAwait(false);
                    _doneCount = _totalCount;
                    await Task.Delay(1200, ct).ConfigureAwait(false);
                }
                else
                {
                    await FallbackScanAsync(targets, localIp, nic.MacAddress, probePorts, resolveHost, ct).ConfigureAwait(false);
                }

                var ips = _deviceStore.Snapshot().Select(r => r.Ip).ToList();
                if (ips.Count > 0 && (probePorts || resolveHost))
                {
                    ScanStatusPill.Text = "补充主机名与端口";
                    await EnrichAsync(ips, localIp, probePorts, resolveHost, ct).ConfigureAwait(false);
                }

                _doneCount = _totalCount;
                if (!ct.IsCancellationRequested)
                {
                    SaveHistory();
                    ScanProgress.Value = 100;
                    ScanStatusPill.Status = PaneHealthStatus.Idle;
                    ScanStatusPill.Text = "已完成";
                    int online = _deviceStore.Count;
                    int conflicts = _deviceStore.ConflictCount;
                    TxtSummary.Text = $"扫描完成  │  在线: {online} 台  │  冲突: {conflicts} 台";
                    _pane?.SetStatus(PaneHealthStatus.Idle, $"扫描完成 · 在线 {online} 台 · 冲突 {conflicts} 台");
                }
            }
            catch (OperationCanceledException)
            {
                if (_cts == cts)
                {
                    ScanStatusPill.Status = PaneHealthStatus.Warning;
                    ScanStatusPill.Text = "已停止";
                }
            }
            catch (Exception ex)
            {
                if (_cts == cts)
                {
                    ScanStatusPill.Status = PaneHealthStatus.Faulted;
                    ScanStatusPill.Text = "扫描失败";
                    TxtSummary.Text = "扫描失败: " + ex.Message;
                }
            }
            finally
            {
                if (_cts == cts)
                {
                    StopResources();
                    _cts = null;
                    BtnScan.IsEnabled = true;
                    BtnStop.IsEnabled = false;
                    try { cts.Dispose(); } catch { }
                }
            }
        }

        private static ScanRangePlan BuildFallback24(IPAddress localIp, NicInfo nic)
        {
            if (localIp != null)
            {
                var b = localIp.GetAddressBytes();
                return ScanRangePlanner.Create(ScanMode.Custom, $"{b[0]}.{b[1]}.{b[2]}.0/24");
            }
            return ScanRangePlanner.Create(ScanMode.Custom, "192.168.1.0/24");
        }

        private async Task FallbackScanAsync(IEnumerable<uint> targets, IPAddress localIp, string localMac, bool probePorts, bool resolveHost, CancellationToken ct)
        {
            var list = targets.ToList();
            _totalCount = list.Count;
            int done = 0;
            using (var sem = new SemaphoreSlim(64, 64))
            {
                var tasks = list.Select(async value =>
                {
                    try { await sem.WaitAsync(ct).ConfigureAwait(false); } catch { return; }
                    try
                    {
                        if (ct.IsCancellationRequested) return;
                        var ip = IPAddress.Parse(IpMath.ToIpString(value));
                        var obs = await ProbeHostAsync(ip, localIp, localMac, probePorts, resolveHost, ct).ConfigureAwait(false);
                        if (obs != null) _deviceStore.Observe(obs);
                        Interlocked.Increment(ref done);
                        _doneCount = Volatile.Read(ref done);
                    }
                    catch (OperationCanceledException) { }
                    catch { }
                    finally { try { sem.Release(); } catch { } }
                }).ToList();
                try { await Task.WhenAll(tasks).ConfigureAwait(false); } catch { }
            }
        }

        private static async Task<DeviceObservation> ProbeHostAsync(IPAddress ip, IPAddress localIp, string localMac, bool probePorts, bool resolveHost, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            long latency = -1;
            bool alive = false;
            using (var ping = new Ping())
            using (ct.Register(() => { try { ping.SendAsyncCancel(); } catch { } }))
            {
                try
                {
                    var reply = await ping.SendPingAsync(ip, 350).ConfigureAwait(false);
                    if (reply != null && reply.Status == IPStatus.Success)
                    {
                        alive = true;
                        latency = reply.RoundtripTime;
                    }
                }
                catch { }
            }
            ct.ThrowIfCancellationRequested();
            string mac = NativeArp.ResolveMac(ip, localIp);
            if (!alive && !string.IsNullOrEmpty(mac)) alive = true;
            if (!alive) return null;
            string host = string.Empty;
            if (resolveHost)
            {
                try
                {
                    var dns = Dns.GetHostEntryAsync(ip);
                    if (await Task.WhenAny(dns, Task.Delay(300, ct)).ConfigureAwait(false) == dns)
                        host = (await dns.ConfigureAwait(false)).HostName;
                }
                catch { }
            }
            var ports = new List<string>();
            if (probePorts)
            {
                var found = await Task.WhenAll(IndustrialPorts.Select(async p =>
                {
                    if (await TryTcpConnectAsync(ip, p, 200, ct).ConfigureAwait(false)) return FormatPortTag(p);
                    return null;
                })).ConfigureAwait(false);
                ports.AddRange(found.Where(x => x != null));
            }
            return new DeviceObservation
            {
                Ip = ip.ToString(),
                Mac = mac,
                Source = DiscoverySource.Ping,
                HostName = host,
                LatencyMs = latency,
                OpenPorts = ports
            };
        }

        private async Task EnrichAsync(List<string> ips, IPAddress localIp, bool probePorts, bool resolveHost, CancellationToken ct)
        {
            using (var sem = new SemaphoreSlim(32, 32))
            {
                var tasks = ips.Select(async ipText =>
                {
                    try { await sem.WaitAsync(ct).ConfigureAwait(false); } catch { return; }
                    try
                    {
                        if (ct.IsCancellationRequested) return;
                        var ip = IPAddress.Parse(ipText);
                        string host = string.Empty;
                        if (resolveHost)
                        {
                            try
                            {
                                var dns = Dns.GetHostEntryAsync(ip);
                                if (await Task.WhenAny(dns, Task.Delay(300, ct)).ConfigureAwait(false) == dns)
                                    host = (await dns.ConfigureAwait(false)).HostName;
                            }
                            catch { }
                        }
                        var ports = new List<string>();
                        if (probePorts)
                        {
                            var found = await Task.WhenAll(IndustrialPorts.Select(async p =>
                            {
                                if (await TryTcpConnectAsync(ip, p, 200, ct).ConfigureAwait(false)) return FormatPortTag(p);
                                return null;
                            })).ConfigureAwait(false);
                            ports.AddRange(found.Where(x => x != null));
                        }
                        string mac = NativeArp.ResolveMac(ip, localIp);
                        _deviceStore.Observe(new DeviceObservation
                        {
                            Ip = ipText,
                            Mac = mac,
                            Source = DiscoverySource.ActiveArp,
                            HostName = host,
                            OpenPorts = ports
                        });
                    }
                    catch { }
                    finally { try { sem.Release(); } catch { } }
                }).ToList();
                try { await Task.WhenAll(tasks).ConfigureAwait(false); } catch { }
            }
        }

        private static async Task<bool> TryTcpConnectAsync(IPAddress ip, int port, int timeoutMs, CancellationToken ct)
        {
            if (ct.IsCancellationRequested) return false;
            try
            {
                using (var client = new TcpClient())
                using (ct.Register(() => { try { client.Close(); } catch { } }))
                {
                    var task = client.ConnectAsync(ip, port);
                    var done = await Task.WhenAny(task, Task.Delay(timeoutMs, ct)).ConfigureAwait(false);
                    return done == task && !ct.IsCancellationRequested && client.Connected;
                }
            }
            catch { return false; }
        }

        private static string FormatPortTag(int port)
        {
            switch (port)
            {
                case 502: return "502(Modbus)";
                case 102: return "102(S7)";
                case 44818: return "44818(EIP)";
                case 9600: return "9600(FINS)";
                case 5007: return "5007(MC)";
                default: return port.ToString();
            }
        }

        private void SaveHistory()
        {
            try
            {
                var snapshot = _deviceStore.Snapshot();
                foreach (var r in snapshot) r.IsFavorite = _favorites.Contains(r.Ip);
                var entry = new ScanHistoryEntry
                {
                    Timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    Mode = _mode == ScanMode.Quick ? "快速" : (_mode == ScanMode.Full ? "全扫" : "自定义"),
                    InterfaceName = NicSelector.SelectedNic?.Name ?? string.Empty,
                    RangeText = _plan?.RangeText ?? string.Empty,
                    OnlineCount = snapshot.Count,
                    ConflictCount = snapshot.Count(r => r.IsConflict),
                    Rows = snapshot
                };
                _history.Insert(0, entry);
                while (_history.Count > 10) _history.RemoveAt(_history.Count - 1);
                HistoryList.ItemsSource = null;
                HistoryList.ItemsSource = _history;
                _store?.Save("ipscannerpro-history", _history);
            }
            catch { }
        }

        private void StopResources()
        {
            try { _rawScanner?.Dispose(); } catch { }
            _rawScanner = null;
            try { _passive?.Dispose(); } catch { }
            _passive = null;
        }

        private void StopScanInternal(bool updateUi)
        {
            var cts = _cts;
            _cts = null;
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
            }
            StopResources();
            if (updateUi)
            {
                BtnScan.IsEnabled = true;
                BtnStop.IsEnabled = false;
                ScanStatusPill.Status = PaneHealthStatus.Warning;
                ScanStatusPill.Text = "已停止";
                _displayRows.Clear();
                _displayRows.AddRange(_deviceStore.Snapshot());
                ApplyFilter();
                TxtSummary.Text = $"已停止  │  在线: {_displayRows.Count} 台  │  冲突: {_displayRows.Count(r => r.IsConflict)} 台";
                _pane?.SetStatus(PaneHealthStatus.Idle, "扫描已停止");
            }
            try { cts?.Dispose(); } catch { }
        }

        private void OnStopClick(object sender, RoutedEventArgs e) => StopScanInternal(true);

        private void OnExportClick(object sender, RoutedEventArgs e)
        {
            var rows = _filteredRows.ToList();
            if (rows.Count == 0)
            {
                TxtSummary.Text = "当前没有可导出的设备";
                return;
            }
            var dlg = new SaveFileDialog { Filter = "CSV 文件 (*.csv)|*.csv", FileName = $"ip-scan-pro-{DateTime.Now:yyyyMMdd-HHmmss}.csv" };
            if (dlg.ShowDialog() != true) return;
            CsvExporter.Export(dlg.FileName, rows);
            TxtSummary.Text = $"已导出 {rows.Count} 条记录到 {dlg.FileName}";
        }

        private void OnGridContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            RowContextMenu.Items.Clear();
            var row = ResultsGrid.SelectedItem as DeviceRow;
            if (row == null) { e.Handled = true; return; }
            var copyIp = new MenuItem { Header = "复制 IP (" + row.Ip + ")" };
            copyIp.Click += (s, _) => { try { Clipboard.SetText(row.Ip); } catch { } };
            RowContextMenu.Items.Add(copyIp);
            if (!string.IsNullOrEmpty(row.Mac))
            {
                var copyMac = new MenuItem { Header = "复制 MAC (" + row.Mac + ")" };
                copyMac.Click += (s, _) => { try { Clipboard.SetText(row.Mac); } catch { } };
                RowContextMenu.Items.Add(copyMac);
            }
            var fav = new MenuItem { Header = row.IsFavorite ? "取消收藏" : "加入收藏" };
            fav.Click += (s, _) =>
            {
                if (_favorites.Contains(row.Ip)) _favorites.Remove(row.Ip); else _favorites.Add(row.Ip);
                _store?.Save("ipscannerpro-favorites", _favorites.ToList());
                ApplyFilter();
            };
            RowContextMenu.Items.Add(fav);
            var actions = _workbench.GetContextActions("device.endpoint");
            if (actions.Count > 0)
            {
                RowContextMenu.Items.Add(new Separator());
                foreach (var act in actions)
                {
                    var mi = new MenuItem { Header = act.Title };
                    mi.Click += (s, _) =>
                    {
                        var payload = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["ip"] = row.Ip,
                            ["mac"] = row.Mac,
                            ["localIp"] = NicSelector.SelectedNic?.IpAddress
                        };
                        act.Execute?.Invoke(payload);
                    };
                    RowContextMenu.Items.Add(mi);
                }
            }
        }

        private void OnToggleHistoryClick(object sender, RoutedEventArgs e)
        {
            HistoryPanel.Visibility = HistoryPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        }

        private void OnCloseHistoryClick(object sender, RoutedEventArgs e)
        {
            HistoryPanel.Visibility = Visibility.Collapsed;
        }

        private void OnHistorySelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _selectedHistory = HistoryList.SelectedItem as ScanHistoryEntry;
        }

        private void OnLoadHistoryClick(object sender, RoutedEventArgs e)
        {
            if (_selectedHistory == null)
            {
                TxtSummary.Text = "请先选择一条历史记录";
                return;
            }
            _viewingHistory = true;
            _displayRows.Clear();
            _displayRows.AddRange(_selectedHistory.Rows ?? new List<DeviceRow>());
            ApplyFilter();
            TxtSummary.Text = $"已载入历史记录  │  在线: {_displayRows.Count} 台  │  冲突: {_displayRows.Count(r => r.IsConflict)} 台";
        }

        private void OnExportSelectedHistoryClick(object sender, RoutedEventArgs e)
        {
            if (_selectedHistory == null)
            {
                TxtSummary.Text = "请先选择一条历史记录";
                return;
            }
            var dlg = new SaveFileDialog { Filter = "CSV 文件 (*.csv)|*.csv", FileName = $"ip-scan-pro-history-{DateTime.Now:yyyyMMdd-HHmmss}.csv" };
            if (dlg.ShowDialog() != true) return;
            CsvExporter.Export(dlg.FileName, _selectedHistory.Rows ?? new List<DeviceRow>());
            TxtSummary.Text = $"已导出历史记录到 {dlg.FileName}";
        }
    }

    internal static class NativeArp
    {
        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern int SendARP(int destIp, int srcIp, byte[] macAddr, ref uint physicalAddrLen);

        public static string ResolveMac(IPAddress target, IPAddress sourceIp = null)
        {
            try
            {
                int dest = BitConverter.ToInt32(target.GetAddressBytes(), 0);
                int src = sourceIp != null && !IPAddress.Any.Equals(sourceIp) ? BitConverter.ToInt32(sourceIp.GetAddressBytes(), 0) : 0;
                var mac = new byte[6];
                uint len = 6;
                if (SendARP(dest, src, mac, ref len) == 0 && len == 6)
                    return $"{mac[0]:X2}:{mac[1]:X2}:{mac[2]:X2}:{mac[3]:X2}:{mac[4]:X2}:{mac[5]:X2}";
            }
            catch { }
            return string.Empty;
        }
    }
}
