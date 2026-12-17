using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Soon502.Harness.Abstractions;

namespace Soon502.Plugin.IpScanner
{
    public sealed class IpScannerWindowDescriptor : IWindowDescriptor
    {
        public string TypeId => "502soon.window.ip-scanner";
        public string Title => "网络检索";
        public string Category => "network";
        public string IconGlyph => "radar";
        public int Order => 30;
        public bool AllowMultipleInstances => true;
        public WindowSizeHint DefaultSize => new WindowSizeHint { Width = 1040, Height = 660, MinWidth = 740, MinHeight = 440 };

        public object CreateView(IHarnessContext windowScope, WindowOpenRequest request) => new IpScannerView(windowScope);
    }

    public sealed class IpScannerPlugin : IHarnessPlugin
    {
        public PluginMetadata Metadata { get; } = new PluginMetadata
        {
            Id = "502soon.plugin.ip-scanner",
            Name = "网络检索",
            Version = "1.0.4",
            ContractApiVersion = "1.0",
            Category = "network",
            IconGlyph = "radar",
            Description = "局域网高速并发扫描、完整 IEEE OUI 厂商识别与工控端口探测"
        };

        public IReadOnlyList<string> Inject => new[] { ServiceKeys.Workbench, ServiceKeys.NetworkInterfaces };

        public void Apply(IHarnessContext ctx)
        {
            var workbench = ctx.Get<IWorkbenchService>(ServiceKeys.Workbench);
            var reg = workbench.RegisterWindow(new IpScannerWindowDescriptor());
            ctx.Effect(() => reg.Dispose(), "UnregisterIpScannerWindow");
        }
    }

    public sealed class ScannedHostRow
    {
        private static readonly Brush FastBrush = new SolidColorBrush(Color.FromRgb(16, 185, 129));
        private static readonly Brush MidBrush = new SolidColorBrush(Color.FromRgb(107, 114, 128));
        private static readonly Brush SlowBrush = new SolidColorBrush(Color.FromRgb(217, 119, 6));

        public string StatusText { get; set; } = "在线";
        public string Ip { get; set; }
        public uint IpSortKey { get; set; }
        public long LatencyMs { get; set; }
        public string LatencyText => LatencyMs >= 0 ? $"{LatencyMs} ms" : "-";
        public Brush LatencyBrush => LatencyMs < 0 ? MidBrush : (LatencyMs <= 15 ? FastBrush : (LatencyMs <= 60 ? MidBrush : SlowBrush));
        public string Mac { get; set; }
        public string Vendor { get; set; }
        public string HostName { get; set; }
        public string OpenPorts { get; set; }
        public bool IsFavorite { get; set; }
        public string FavoriteStar => IsFavorite ? "★" : "";
    }

    public partial class IpScannerView : UserControl, IWindowLifecycleAware
    {
        private static readonly int[] IndustrialPorts = { 502, 102, 44818, 9600, 5007, 80, 443 };
        private readonly IWorkbenchService _workbench;
        private readonly INetworkInterfaceService _nicService;
        private readonly IProfileStoreService _store;
        private readonly IPaneController _pane;
        private readonly List<ScannedHostRow> _allRows = new List<ScannedHostRow>();
        private readonly ObservableCollection<ScannedHostRow> _filteredRows = new ObservableCollection<ScannedHostRow>();
        private readonly ConcurrentQueue<ScannedHostRow> _pendingRows = new ConcurrentQueue<ScannedHostRow>();
        private readonly DispatcherTimer _uiFlushTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        private HashSet<string> _favorites;
        private CancellationTokenSource _cts;
        private int _scanGeneration;
        private int _totalCount;
        private int _doneCount;
        private int _onlineCount;
        private bool _uiReady;
        private bool _rangeUserEdited;
        private bool _updatingRange;

        public void OnActivated() { }
        public void OnDeactivated() { }

        public bool CanClose(out string reason)
        {
            if (_cts != null && !BtnScan.IsEnabled)
            {
                reason = "当前正在执行局域网扫描。\n\n关闭窗口将立即中断扫描，是否确认关闭？";
                return false;
            }
            reason = null;
            return true;
        }

        public IpScannerView(IHarnessContext scope)
        {
            InitializeComponent();
            _workbench = scope.Get<IWorkbenchService>(ServiceKeys.Workbench);
            _nicService = scope.Get<INetworkInterfaceService>(ServiceKeys.NetworkInterfaces);
            scope.TryGet<IProfileStoreService>(ServiceKeys.ProfileStore, out _store);
            _pane = scope.GetPaneController();

            _favorites = new HashSet<string>(_store?.Load<List<string>>("ipscanner-favorites", new List<string>()) ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            ResultsGrid.ItemsSource = _filteredRows;
            _uiFlushTimer.Tick += OnUiFlushTick;

            NicSelector.SelectedNicChanged += nic =>
            {
                if (nic != null && !_rangeUserEdited)
                {
                    SetRangeProgrammatically(_nicService.SuggestScanRange(nic));
                }
            };
            NicSelector.Bind(_nicService, includeAnyOption: false, includeLoopback: false, scope: scope);
            _uiReady = true;

            scope.Effect(() => StopScanInternal(updateUi: false), "CancelIpScan");
        }

        private void OnRangeTextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_uiReady || _updatingRange) return;
            _rangeUserEdited = true;
        }

        private void SetRangeProgrammatically(string rangeText)
        {
            _updatingRange = true;
            try
            {
                TxtRange.Text = rangeText;
            }
            finally
            {
                _updatingRange = false;
            }
        }

        private async void OnScanClick(object sender, RoutedEventArgs e)
        {
            var targets = IpRangeParser.Parse(TxtRange.Text);
            if (targets.Count == 0)
            {
                TxtSummary.Text = "未解析出有效 IP 地址，请输入如 192.168.1.1-254 或 192.168.1.0/24";
                return;
            }

            StopScanInternal(updateUi: false);
            int scanId = Interlocked.Increment(ref _scanGeneration);
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;

            while (_pendingRows.TryDequeue(out _)) { }
            _allRows.Clear();
            _filteredRows.Clear();

            _totalCount = targets.Count;
            _doneCount = 0;
            _onlineCount = 0;

            BtnScan.IsEnabled = false;
            BtnStop.IsEnabled = true;
            ScanProgress.Value = 0;
            ScanStatusPill.Status = PaneHealthStatus.Connected;
            ScanStatusPill.Text = "扫描中";
            TxtSummary.Text = $"0/{_totalCount} · 在线 0 台";
            _pane?.SetStatus(PaneHealthStatus.Connected, $"正在扫描 {_totalCount} 个 IP...");

            bool probePorts = ChkProbePorts.IsChecked == true;
            bool resolveHost = ChkResolveHost.IsChecked == true;
            var selectedNic = NicSelector.SelectedNic;
            IPAddress.TryParse(selectedNic?.IpAddress, out var localNicIp);
            string localNicMac = NormalizeMac(selectedNic?.MacAddress);

            _uiFlushTimer.Start();

            using (var semaphore = new SemaphoreSlim(64, 64))
            {
                var tasks = targets.Select(async ip =>
                {
                    try
                    {
                        await semaphore.WaitAsync(ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }

                    try
                    {
                        if (ct.IsCancellationRequested || Volatile.Read(ref _scanGeneration) != scanId)
                            return;

                        var row = await ProbeHostAsync(ip, localNicIp, localNicMac, probePorts, resolveHost, ct).ConfigureAwait(false);
                        if (ct.IsCancellationRequested || Volatile.Read(ref _scanGeneration) != scanId)
                            return;

                        Interlocked.Increment(ref _doneCount);
                        if (row != null)
                        {
                            Interlocked.Increment(ref _onlineCount);
                            row.IsFavorite = _favorites.Contains(row.Ip);
                            _pendingRows.Enqueue(row);
                        }
                    }
                    catch (OperationCanceledException) { }
                    catch { }
                    finally
                    {
                        try { semaphore.Release(); } catch { }
                    }
                }).ToList();

                try
                {
                    var allTask = Task.WhenAll(tasks);
                    var cancelSignal = Task.Delay(Timeout.Infinite, ct);
                    await Task.WhenAny(allTask, cancelSignal);
                }
                catch (OperationCanceledException) { }
            }

            if (Volatile.Read(ref _scanGeneration) == scanId)
            {
                _uiFlushTimer.Stop();
                FlushPendingToUi();
                int online = Volatile.Read(ref _onlineCount);
                int done = Volatile.Read(ref _doneCount);
                ScanProgress.Value = 100;
                ScanStatusPill.Status = PaneHealthStatus.Idle;
                ScanStatusPill.Text = "已完成";
                TxtSummary.Text = $"{done}/{_totalCount}  │  在线: {online} 台  │  离线: {Math.Max(0, done - online)} 台";
                BtnScan.IsEnabled = true;
                BtnStop.IsEnabled = false;
                _pane?.SetStatus(PaneHealthStatus.Idle, $"扫描完成 · 在线 {online} 台");
                _pane?.SetSubtitle($"{online} 在线");
            }
        }

        private void OnUiFlushTick(object sender, EventArgs e)
        {
            FlushPendingToUi();
            int total = Math.Max(1, _totalCount);
            int done = Volatile.Read(ref _doneCount);
            int online = Volatile.Read(ref _onlineCount);
            double pct = Math.Min(100.0, (double)done / total * 100.0);
            ScanProgress.Value = pct;
            ScanStatusPill.Text = $"扫描中 {pct:F0}%";
            TxtSummary.Text = $"{done}/{total}  │  在线: {online} 台  │  离线: {Math.Max(0, done - online)} 台";
            _pane?.SetSubtitle($"{online} 在线");
        }

        private void FlushPendingToUi()
        {
            bool added = false;
            string q = (TxtFilter.Text ?? string.Empty).Trim();
            bool favOnly = ChkFavoritesOnly.IsChecked == true;

            while (_pendingRows.TryDequeue(out var row))
            {
                _allRows.Add(row);
                if (MatchesFilter(row, q, favOnly))
                {
                    InsertSorted(_filteredRows, row);
                }
                added = true;
            }

            if (added && _filteredRows.Count == 0 && !favOnly && string.IsNullOrEmpty(q))
                ApplyFilter();
        }

        private static void InsertSorted(ObservableCollection<ScannedHostRow> list, ScannedHostRow item)
        {
            int lo = 0;
            int hi = list.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (list[mid].IpSortKey < item.IpSortKey) lo = mid + 1;
                else hi = mid;
            }
            list.Insert(lo, item);
        }

        private static async Task<ScannedHostRow> ProbeHostAsync(IPAddress ip, IPAddress localNicIp, string localNicMac, bool probePorts, bool resolveHost, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            long latency = -1;
            bool alive = false;

            using (var ping = new Ping())
            using (ct.Register(() => { try { ping.SendAsyncCancel(); } catch { } }))
            {
                try
                {
                    var reply = await ping.SendPingAsync(ip, 400).ConfigureAwait(false);
                    if (reply != null && reply.Status == IPStatus.Success)
                    {
                        alive = true;
                        latency = reply.RoundtripTime;
                    }
                }
                catch { }
            }

            ct.ThrowIfCancellationRequested();

            string mac;
            if (localNicIp != null && ip.Equals(localNicIp) && !string.IsNullOrEmpty(localNicMac))
            {
                mac = localNicMac;
                alive = true;
                if (latency < 0) latency = 0;
            }
            else
            {
                mac = await NativeArp.ResolveMacAsync(ip, localNicIp, ct).ConfigureAwait(false);
                if (!alive && !string.IsNullOrEmpty(mac))
                {
                    alive = true;
                }
            }

            if (!alive || ct.IsCancellationRequested) return null;

            string hostName = string.Empty;
            if (resolveHost && !ct.IsCancellationRequested)
            {
                try
                {
                    var dnsTask = Dns.GetHostEntryAsync(ip);
                    if (await Task.WhenAny(dnsTask, Task.Delay(320, ct)).ConfigureAwait(false) == dnsTask)
                    {
                        hostName = (await dnsTask.ConfigureAwait(false)).HostName;
                    }
                }
                catch { }
            }

            var openPorts = new List<string>();
            if (probePorts && !ct.IsCancellationRequested)
            {
                var portTasks = IndustrialPorts.Select(async p =>
                {
                    if (await TryTcpConnectAsync(ip, p, 240, ct).ConfigureAwait(false))
                        return FormatPortTag(p);
                    return null;
                });
                var found = await Task.WhenAll(portTasks).ConfigureAwait(false);
                openPorts.AddRange(found.Where(x => x != null));
            }

            return new ScannedHostRow
            {
                Ip = ip.ToString(),
                IpSortKey = IpRangeParser.ToUInt32(ip),
                LatencyMs = latency,
                Mac = mac,
                Vendor = IndustrialOuiDatabase.LookupVendor(mac),
                HostName = hostName,
                OpenPorts = string.Join(", ", openPorts)
            };
        }

        private static string NormalizeMac(string mac)
        {
            if (string.IsNullOrWhiteSpace(mac)) return string.Empty;
            var hex = new StringBuilder(12);
            foreach (char c in mac)
            {
                if ((c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f'))
                    hex.Append(char.ToUpperInvariant(c));
            }
            if (hex.Length != 12) return mac.Replace('-', ':').ToUpperInvariant();
            string s = hex.ToString();
            return $"{s.Substring(0, 2)}:{s.Substring(2, 2)}:{s.Substring(4, 2)}:{s.Substring(6, 2)}:{s.Substring(8, 2)}:{s.Substring(10, 2)}";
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
            catch
            {
                return false;
            }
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

        private static bool MatchesFilter(ScannedHostRow r, string q, bool favOnly)
        {
            if (favOnly && !r.IsFavorite) return false;
            if (string.IsNullOrEmpty(q)) return true;
            return (r.Ip?.IndexOf(q, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 ||
                   (r.Mac?.IndexOf(q, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 ||
                   (r.Vendor?.IndexOf(q, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 ||
                   (r.HostName?.IndexOf(q, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 ||
                   (r.OpenPorts?.IndexOf(q, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0;
        }

        private void ApplyFilter()
        {
            string q = (TxtFilter.Text ?? string.Empty).Trim();
            bool favOnly = ChkFavoritesOnly.IsChecked == true;

            _filteredRows.Clear();
            foreach (var r in _allRows.OrderBy(x => x.IpSortKey))
            {
                if (!MatchesFilter(r, q, favOnly)) continue;
                _filteredRows.Add(r);
            }
        }

        private void OnGridContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            RowContextMenu.Items.Clear();
            var row = ResultsGrid.SelectedItem as ScannedHostRow;
            if (row == null) { e.Handled = true; return; }

            var copyIp = new MenuItem { Header = $"复制 IP ({row.Ip})" };
            copyIp.Click += (s, _) => { try { Clipboard.SetText(row.Ip); } catch { } };
            RowContextMenu.Items.Add(copyIp);

            if (!string.IsNullOrEmpty(row.Mac))
            {
                var copyMac = new MenuItem { Header = $"复制 MAC ({row.Mac})" };
                copyMac.Click += (s, _) => { try { Clipboard.SetText(row.Mac); } catch { } };
                RowContextMenu.Items.Add(copyMac);
            }

            var toggleFav = new MenuItem { Header = row.IsFavorite ? "取消收藏 ★" : "加入收藏夹 ☆" };
            toggleFav.Click += (s, _) =>
            {
                row.IsFavorite = !row.IsFavorite;
                if (row.IsFavorite) _favorites.Add(row.Ip); else _favorites.Remove(row.Ip);
                _store?.Save("ipscanner-favorites", _favorites.ToList());
                ApplyFilter();
            };
            RowContextMenu.Items.Add(toggleFav);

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

        private void OnExportClick(object sender, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog { Filter = "CSV 文件 (*.csv)|*.csv", FileName = $"ip-scan-{DateTime.Now:yyyyMMdd-HHmmss}.csv" };
            if (dlg.ShowDialog() != true) return;
            var sb = new StringBuilder();
            sb.AppendLine("IP,LatencyMs,MAC,Vendor,HostName,OpenPorts");
            foreach (var r in _filteredRows)
            {
                sb.AppendLine($"\"{r.Ip}\",{r.LatencyMs},\"{r.Mac}\",\"{r.Vendor}\",\"{r.HostName}\",\"{r.OpenPorts}\"");
            }
            File.WriteAllText(dlg.FileName, sb.ToString(), Encoding.UTF8);
        }

        private void StopScanInternal(bool updateUi)
        {
            Interlocked.Increment(ref _scanGeneration);
            _uiFlushTimer.Stop();

            var cts = _cts;
            _cts = null;
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
                try { cts.Dispose(); } catch { }
            }

            if (updateUi)
            {
                FlushPendingToUi();
                int done = Volatile.Read(ref _doneCount);
                int online = Volatile.Read(ref _onlineCount);
                BtnScan.IsEnabled = true;
                BtnStop.IsEnabled = false;
                ScanStatusPill.Status = PaneHealthStatus.Warning;
                ScanStatusPill.Text = "已停止";
                TxtSummary.Text = $"{done}/{_totalCount}  │  在线: {online} 台  │  离线: {Math.Max(0, done - online)} 台";
                _pane?.SetStatus(PaneHealthStatus.Idle, $"已停止 · 在线 {online} 台");
                _pane?.SetSubtitle($"{online} 在线");
            }
        }

        private void OnStopClick(object sender, RoutedEventArgs e) => StopScanInternal(updateUi: true);
        private void OnFilterChanged(object sender, EventArgs e) => ApplyFilter();
    }
}
