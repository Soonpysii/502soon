using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Soon502.Harness.Abstractions;

namespace Soon502.Plugin.EtherNetIp
{
    public sealed class EtherNetIpWindowDescriptor : IWindowDescriptor
    {
        public string TypeId => "502soon.window.eip-scanner";
        public string Title => "EtherNet/IP 检索";
        public string Category => "network";
        public string IconGlyph => "network";
        public int Order => 40;
        public bool AllowMultipleInstances => true;
        public WindowSizeHint DefaultSize => new WindowSizeHint { Width = 1000, Height = 660, MinWidth = 700, MinHeight = 440 };

        public object CreateView(IHarnessContext windowScope, WindowOpenRequest request) => new EtherNetIpView(windowScope);
    }

    public sealed class EtherNetIpPlugin : IHarnessPlugin
    {
        public PluginMetadata Metadata { get; } = new PluginMetadata
        {
            Id = "502soon.plugin.eip-scanner",
            Name = "EtherNet/IP 器件检索",
            Version = "1.0.5",
            ContractApiVersion = "1.1",
            Category = "network",
            IconGlyph = "network",
            Description = "ODVA EtherNet/IP 广播/范围扫描与 CIP 0xF5 在线 IP 设定工具"
        };

        public IReadOnlyList<string> Inject => new[] { ServiceKeys.Workbench, ServiceKeys.NetworkInterfaces };

        public void Apply(IHarnessContext ctx)
        {
            var workbench = ctx.Get<IWorkbenchService>(ServiceKeys.Workbench);
            var reg = workbench.RegisterWindow(new EtherNetIpWindowDescriptor());
            ctx.Effect(() => reg.Dispose(), "UnregisterEtherNetIpWindow");
        }
    }

    public partial class EtherNetIpView : UserControl, IWindowLifecycleAware
    {
        private readonly IWorkbenchService _workbench;
        private readonly IPaneController _pane;
        private readonly ObservableCollection<EtherNetIpDeviceInfo> _devices = new ObservableCollection<EtherNetIpDeviceInfo>();
        private readonly DispatcherTimer _progressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        private readonly Stopwatch _scanWatch = new Stopwatch();
        private CancellationTokenSource _cts;
        private string _scanModeLabel = "广播扫描";
        private int _totalTargets;
        private int _sentTargets;
        private int _listenDurationMs;
        private bool _sendingFinished;
        private int _scanGeneration;
        private bool _uiReady;
        private bool _rangeUserEdited;
        private bool _updatingRange;

        public void OnActivated() { }
        public void OnDeactivated() { }

        public bool CanClose(out string reason)
        {
            if (_cts != null && BtnStopScan.IsEnabled)
            {
                reason = "当前正在执行 EtherNet/IP 器件扫描。\n\n关闭窗口将立即中断扫描，是否确认关闭？";
                return false;
            }
            reason = null;
            return true;
        }

        public EtherNetIpView(IHarnessContext scope)
        {
            InitializeComponent();
            _workbench = scope.Get<IWorkbenchService>(ServiceKeys.Workbench);
            var nicSvc = scope.Get<INetworkInterfaceService>(ServiceKeys.NetworkInterfaces);
            _pane = scope.GetPaneController();

            DeviceGrid.ItemsSource = _devices;
            _progressTimer.Tick += OnProgressTick;

            NicSelector.SelectedNicChanged += nic =>
            {
                if (!_rangeUserEdited && nic != null && IPAddress.TryParse(nic.IpAddress, out var ip))
                {
                    var b = ip.GetAddressBytes();
                    if (b.Length == 4)
                    {
                        SetRangeIpsProgrammatically($"{b[0]}.{b[1]}.{b[2]}.1", $"{b[0]}.{b[1]}.{b[2]}.254");
                    }
                }
            };
            NicSelector.Bind(nicSvc, includeAnyOption: false, includeLoopback: false, scope: scope);
            _uiReady = true;

            scope.Effect(() => StopScanInternal(updateUi: false), "CancelEtherNetIpScan");
        }

        private void OnRangeIpTextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_uiReady || _updatingRange) return;
            _rangeUserEdited = true;
        }

        private void SetRangeIpsProgrammatically(string startIp, string endIp)
        {
            _updatingRange = true;
            try
            {
                TxtStartIp.Text = startIp;
                TxtEndIp.Text = endIp;
            }
            finally
            {
                _updatingRange = false;
            }
        }

        private async void OnBroadcastScanClick(object sender, RoutedEventArgs e)
        {
            var localIpStr = NicSelector.SelectedNic?.IpAddress ?? "0.0.0.0";
            if (!IPAddress.TryParse(localIpStr, out var localIp)) localIp = IPAddress.Any;

            var targets = new[] { IPAddress.Broadcast, ComputeSubnetBroadcast(localIp, NicSelector.SelectedNic?.SubnetMask) }.Distinct().ToList();
            await RunScanAsync("广播扫描", localIp, targets, 2200);
        }

        private async void OnRangeScanClick(object sender, RoutedEventArgs e)
        {
            if (!IPAddress.TryParse(TxtStartIp.Text?.Trim(), out var startIp) ||
                !IPAddress.TryParse(TxtEndIp.Text?.Trim(), out var endIp))
            {
                ScanStatusPill.Status = PaneHealthStatus.Warning;
                ScanStatusPill.Text = "IP 无效";
                TxtScanDetail.Text = "请输入有效的起止 IP 地址";
                return;
            }

            var targets = EnumerateRange(startIp, endIp, 512);
            var localIpStr = NicSelector.SelectedNic?.IpAddress ?? "0.0.0.0";
            if (!IPAddress.TryParse(localIpStr, out var localIp)) localIp = IPAddress.Any;

            await RunScanAsync("范围扫描", localIp, targets, 2400);
        }

        private void OnStopScanClick(object sender, RoutedEventArgs e) => StopScanInternal(updateUi: true);

        private void OnProgressTick(object sender, EventArgs e)
        {
            double elapsedMs = _scanWatch.Elapsed.TotalMilliseconds;
            int total = Math.Max(1, _totalTargets);
            int sent = Volatile.Read(ref _sentTargets);
            double pct;
            if (!_sendingFinished && total > 4)
            {
                pct = Math.Min(45.0, (double)sent / total * 45.0);
            }
            else
            {
                double basePct = total > 4 ? 45.0 : 10.0;
                double listenRatio = Math.Min(1.0, elapsedMs / Math.Max(400.0, _listenDurationMs + (total > 4 ? 400.0 : 0.0)));
                pct = Math.Min(99.0, basePct + listenRatio * (100.0 - basePct));
            }

            ScanProgress.Value = pct;
            ScanStatusPill.Text = $"扫描中 {pct:F0}%";
            string stage = _sendingFinished ? "监听响应中" : $"发包 {sent}/{total}";
            TxtScanDetail.Text = $"{_scanModeLabel}  │  {stage}  │  已发现: {_devices.Count} 台  │  {elapsedMs / 1000.0:F1}s";
            _pane?.SetSubtitle($"{_devices.Count} 台器件");
        }

        private async Task RunScanAsync(string modeLabel, IPAddress bindIp, List<IPAddress> targets, int listenMs)
        {
            StopScanInternal(updateUi: false);
            int scanId = Interlocked.Increment(ref _scanGeneration);
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;

            _devices.Clear();
            _scanModeLabel = modeLabel;
            _totalTargets = targets.Count;
            _sentTargets = 0;
            _listenDurationMs = listenMs;
            _sendingFinished = false;

            BtnBroadcastScan.IsEnabled = false;
            BtnRangeScan.IsEnabled = false;
            BtnStopScan.IsEnabled = true;
            ScanProgress.Value = 4;

            EmptyStateOverlay.Visibility = Visibility.Visible;
            TxtEmptyTitle.Text = $"正在执行{modeLabel}，监听 UDP 44818 响应...";
            TxtEmptySub.Text = $"出口网卡：{bindIp} · 目标数：{targets.Count}";

            ScanStatusPill.Status = PaneHealthStatus.Connected;
            ScanStatusPill.Text = "扫描中 0%";
            TxtScanDetail.Text = $"{modeLabel}  │  准备发包 0/{targets.Count}  │  已发现: 0 台";
            _pane?.SetStatus(PaneHealthStatus.Connected, $"正在{modeLabel} EtherNet/IP 器件...");

            _scanWatch.Restart();
            _progressTimer.Start();

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool cancelled = false;
            string errorMsg = null;

            try
            {
                using (var udp = new UdpClient(new IPEndPoint(bindIp, 0)))
                using (ct.Register(() => { try { udp.Close(); } catch { } }))
                {
                    udp.EnableBroadcast = true;
                    var req = EtherNetIpCodec.BuildListIdentityRequest();

                    var listenCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    var recvTask = Task.Run(async () =>
                    {
                        while (!listenCts.IsCancellationRequested)
                        {
                            try
                            {
                                var receiveAsync = udp.ReceiveAsync();
                                var done = await Task.WhenAny(receiveAsync, Task.Delay(200, listenCts.Token)).ConfigureAwait(false);
                                if (done != receiveAsync) continue;

                                var res = await receiveAsync.ConfigureAwait(false);
                                var info = EtherNetIpCodec.ParseListIdentityResponse(res.Buffer, res.RemoteEndPoint.Address);
                                if (info != null && seen.Add($"{info.IpAddress}:{info.SerialNumber}"))
                                {
                                    info.MacAddress = EipArpHelper.ResolveMac(info.IpAddress);
                                    await Dispatcher.InvokeAsync(() =>
                                    {
                                        if (Volatile.Read(ref _scanGeneration) != scanId) return;
                                        _devices.Add(info);
                                        EmptyStateOverlay.Visibility = Visibility.Collapsed;
                                    });
                                }
                            }
                            catch (ObjectDisposedException) { break; }
                            catch (OperationCanceledException) { break; }
                            catch { }
                        }
                    }, listenCts.Token);

                    foreach (var target in targets)
                    {
                        if (ct.IsCancellationRequested) break;
                        try
                        {
                            await udp.SendAsync(req, req.Length, new IPEndPoint(target, EtherNetIpCodec.DefaultPort));
                        }
                        catch { }
                        Interlocked.Increment(ref _sentTargets);
                    }

                    _sendingFinished = true;
                    if (!ct.IsCancellationRequested)
                    {
                        await Task.Delay(listenMs, ct);
                    }

                    listenCts.Cancel();
                    try { udp.Close(); } catch { }
                    await Task.WhenAny(recvTask, Task.Delay(250));
                }
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }
            catch (Exception ex)
            {
                errorMsg = ex.Message;
            }
            finally
            {
                if (Volatile.Read(ref _scanGeneration) == scanId)
                {
                    _progressTimer.Stop();
                    _scanWatch.Stop();
                    BtnBroadcastScan.IsEnabled = true;
                    BtnRangeScan.IsEnabled = true;
                    BtnStopScan.IsEnabled = false;

                    string elapsed = $"{_scanWatch.Elapsed.TotalSeconds:F1}s";
                    if (!string.IsNullOrEmpty(errorMsg))
                    {
                        ScanProgress.Value = 0;
                        ScanStatusPill.Status = PaneHealthStatus.Faulted;
                        ScanStatusPill.Text = "扫描异常";
                        TxtScanDetail.Text = $"{modeLabel}异常：{errorMsg}";
                        TxtEmptyTitle.Text = "扫描发生网络异常";
                        TxtEmptySub.Text = errorMsg;
                        EmptyStateOverlay.Visibility = _devices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                        _pane?.SetStatus(PaneHealthStatus.Faulted, TxtScanDetail.Text);
                    }
                    else if (cancelled || ct.IsCancellationRequested)
                    {
                        ScanStatusPill.Status = PaneHealthStatus.Warning;
                        ScanStatusPill.Text = "已停止";
                        TxtScanDetail.Text = $"{modeLabel}已停止  │  已发现: {_devices.Count} 台  │  用时 {elapsed}";
                        if (_devices.Count == 0)
                        {
                            TxtEmptyTitle.Text = "扫描已停止，未发现 EtherNet/IP 器件";
                            TxtEmptySub.Text = "可重新点击「广播扫描」或「范围扫描」";
                            EmptyStateOverlay.Visibility = Visibility.Visible;
                        }
                        _pane?.SetStatus(PaneHealthStatus.Idle, TxtScanDetail.Text);
                    }
                    else
                    {
                        ScanProgress.Value = 100;
                        if (_devices.Count > 0)
                        {
                            ScanStatusPill.Status = PaneHealthStatus.Connected;
                            ScanStatusPill.Text = $"发现 {_devices.Count} 台";
                            TxtScanDetail.Text = $"{modeLabel}完成  │  共发现 {_devices.Count} 台 EtherNet/IP 器件  │  用时 {elapsed}";
                            EmptyStateOverlay.Visibility = Visibility.Collapsed;
                        }
                        else
                        {
                            ScanStatusPill.Status = PaneHealthStatus.Warning;
                            ScanStatusPill.Text = "未发现设备";
                            TxtScanDetail.Text = $"{modeLabel}完成（0 台响应）  │  出口 {bindIp}  │  用时 {elapsed}";
                            TxtEmptyTitle.Text = $"{modeLabel}已完成，未发现 EtherNet/IP 器件";
                            TxtEmptySub.Text = "请确认器件已上电、支持 EtherNet/IP (UDP 44818)、网线接入所选网卡，或尝试切换「范围扫描」";
                            EmptyStateOverlay.Visibility = Visibility.Visible;
                        }
                        _pane?.SetSubtitle($"{_devices.Count} 台器件");
                        _pane?.SetStatus(PaneHealthStatus.Idle, TxtScanDetail.Text);
                    }
                }
            }
        }

        private void StopScanInternal(bool updateUi)
        {
            Interlocked.Increment(ref _scanGeneration);
            _progressTimer.Stop();
            _scanWatch.Stop();

            var cts = _cts;
            _cts = null;
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
                try { cts.Dispose(); } catch { }
            }

            if (updateUi)
            {
                BtnBroadcastScan.IsEnabled = true;
                BtnRangeScan.IsEnabled = true;
                BtnStopScan.IsEnabled = false;
                ScanStatusPill.Status = PaneHealthStatus.Warning;
                ScanStatusPill.Text = "已停止";
                TxtScanDetail.Text = $"{_scanModeLabel}已停止  │  已发现: {_devices.Count} 台";
                if (_devices.Count == 0)
                {
                    TxtEmptyTitle.Text = "扫描已停止，未发现 EtherNet/IP 器件";
                    TxtEmptySub.Text = "可重新点击「广播扫描」或「范围扫描」";
                    EmptyStateOverlay.Visibility = Visibility.Visible;
                }
                _pane?.SetStatus(PaneHealthStatus.Idle, TxtScanDetail.Text);
            }
        }

        private async void OnApplyIpClick(object sender, RoutedEventArgs e)
        {
            var currentIp = TxtTargetCurrentIp.Text?.Trim();
            if (!IPAddress.TryParse(currentIp, out _) ||
                !IPAddress.TryParse(TxtNewIp.Text?.Trim(), out var newIp) ||
                !IPAddress.TryParse(TxtNewMask.Text?.Trim(), out var newMask))
            {
                MessageBox.Show("请填写有效的当前 IP、新 IP 和子网掩码。", "参数校验", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            IPAddress.TryParse(TxtNewGateway.Text?.Trim(), out var newGw);
            uint mode = uint.Parse((CmbBootMode.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "0");

            if (MessageBox.Show(
                    $"确认通过 CIP 0xF5 修改设备 {currentIp} 的网络配置为：\nIP: {newIp}\n掩码: {newMask}\n网关: {newGw}\n\n请确保该设备当前处于允许改参的调试状态。",
                    "高危工控操作二次确认",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            try
            {
                var msg = await EtherNetIpCodec.ApplyDeviceIpOverCipAsync(currentIp, newIp, newMask, newGw, mode, CancellationToken.None);
                ScanStatusPill.Status = PaneHealthStatus.Connected;
                ScanStatusPill.Text = "IP 已写入";
                TxtScanDetail.Text = msg;
                MessageBox.Show(msg, "IP 设定成功", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"修改设备 IP 失败:\n{ex.Message}", "IP 设定失败", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OnDeviceSelected(object sender, SelectionChangedEventArgs e)
        {
            if (DeviceGrid.SelectedItem is EtherNetIpDeviceInfo dev)
            {
                TxtTargetCurrentIp.Text = dev.IpAddress;
                TxtNewIp.Text = dev.IpAddress;
            }
        }

        private void OnGridContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            RowContextMenu.Items.Clear();
            if (!(DeviceGrid.SelectedItem is EtherNetIpDeviceInfo dev)) { e.Handled = true; return; }

            var setIp = new MenuItem { Header = $"设定 {dev.IpAddress} 的 IP 地址..." };
            setIp.Click += (s, _) =>
            {
                TxtTargetCurrentIp.Text = dev.IpAddress;
                TxtNewIp.Text = dev.IpAddress;
                IpConfigPanel.Visibility = Visibility.Visible;
            };
            RowContextMenu.Items.Add(setIp);

            var actions = _workbench.GetContextActions("device.endpoint");
            if (actions.Count > 0)
            {
                RowContextMenu.Items.Add(new Separator());
                foreach (var act in actions)
                {
                    var mi = new MenuItem { Header = act.Title };
                    mi.Click += (s, _) => act.Execute?.Invoke(new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["ip"] = dev.IpAddress,
                        ["port"] = dev.Port,
                        ["localIp"] = NicSelector.SelectedNic?.IpAddress
                    });
                    RowContextMenu.Items.Add(mi);
                }
            }
        }

        private void OnToggleIpPanelClick(object sender, RoutedEventArgs e)
        {
            IpConfigPanel.Visibility = IpConfigPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        }

        private void OnDetailToggle(object sender, RoutedEventArgs e)
        {
            if (ColType == null) return;
            var vis = ChkDetail.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            ColType.Visibility = vis;
            ColRev.Visibility = vis;
            ColSerial.Visibility = vis;
            ColStatus.Visibility = vis;
        }

        private static IPAddress ComputeSubnetBroadcast(IPAddress ip, string maskStr)
        {
            if (!IPAddress.TryParse(maskStr, out var mask)) return IPAddress.Broadcast;
            var a = ip.GetAddressBytes();
            var m = mask.GetAddressBytes();
            return new IPAddress(new[]
            {
                (byte)(a[0] | ~m[0]),
                (byte)(a[1] | ~m[1]),
                (byte)(a[2] | ~m[2]),
                (byte)(a[3] | ~m[3])
            });
        }

        private static List<IPAddress> EnumerateRange(IPAddress start, IPAddress end, int max)
        {
            var sb = start.GetAddressBytes();
            var eb = end.GetAddressBytes();
            uint s = ((uint)sb[0] << 24) | ((uint)sb[1] << 16) | ((uint)sb[2] << 8) | sb[3];
            uint e = ((uint)eb[0] << 24) | ((uint)eb[1] << 16) | ((uint)eb[2] << 8) | eb[3];
            if (e < s) { var t = s; s = e; e = t; }
            var list = new List<IPAddress>();
            for (uint cur = s; cur <= e && list.Count < max; cur++)
            {
                list.Add(new IPAddress(new[] { (byte)(cur >> 24), (byte)(cur >> 16), (byte)(cur >> 8), (byte)cur }));
            }
            return list;
        }
    }
}
