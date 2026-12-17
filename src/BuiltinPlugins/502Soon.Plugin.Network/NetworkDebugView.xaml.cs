using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Soon502.Harness.Abstractions;
using Soon502.Harness.Core.Resilience;
using Soon502.UI.Kit.Controls;

namespace Soon502.Plugin.Network
{
    public sealed class NetworkWindowDescriptor : IWindowDescriptor
    {
        public string TypeId => "502soon.window.network";
        public string Title => "网口调试";
        public string Category => "comm";
        public string IconGlyph => "ethernet-port";
        public int Order => 20;
        public bool AllowMultipleInstances => true;
        public WindowSizeHint DefaultSize => new WindowSizeHint { Width = 960, Height = 680, MinWidth = 680, MinHeight = 500 };

        public object CreateView(IHarnessContext windowScope, WindowOpenRequest request) => new NetworkDebugView(windowScope, request);
    }

    public sealed class NetworkPlugin : IHarnessPlugin
    {
        public PluginMetadata Metadata { get; } = new PluginMetadata
        {
            Id = "502soon.plugin.network",
            Name = "网口调试",
            Version = "1.0.3",
            ContractApiVersion = "1.1",
            MinHostVersion = "1.1.0",
            Category = "comm",
            IconGlyph = "ethernet-port",
            Description = "TCP Server/Client 与 UDP 调试助手，支持指定网卡绑定与串口透传",
            IsBuiltin = false
        };

        public IReadOnlyList<string> Inject => new[] { ServiceKeys.Workbench, ServiceKeys.NetworkInterfaces };

        public void Apply(IHarnessContext ctx)
        {
            var workbench = ctx.Get<IWorkbenchService>(ServiceKeys.Workbench);
            var winReg = workbench.RegisterWindow(new NetworkWindowDescriptor());
            ctx.Effect(() => winReg.Dispose(), "UnregisterNetworkWindow");

            var ctxReg = workbench.RegisterContextAction(new ContextActionContribution
            {
                ActionId = "network.open-tcp-client",
                TargetGroup = "device.endpoint",
                Title = "用网口助手 (TCP Client) 连接此设备",
                IconGlyph = "ethernet-port",
                Order = 10,
                Execute = payload =>
                {
                    var req = new WindowOpenRequest
                    {
                        WindowTypeId = "502soon.window.network",
                        ForceNewInstance = true
                    };
                    if (payload != null)
                    {
                        foreach (var kv in payload) req.Parameters[kv.Key] = kv.Value;
                    }
                    req.Parameters["protocol"] = "tcp-client";
                    workbench.OpenWindow(req);
                }
            });
            ctx.Effect(() => ctxReg.Dispose(), "UnregisterNetworkContextAction");
        }
    }

    public partial class NetworkDebugView : UserControl, IWindowLifecycleAware
    {
        private readonly IHarnessContext _scope;
        private readonly IPaneController _pane;
        private readonly INetworkInterfaceService _nicService;
        private readonly ChannelResilienceGuard _resilience = new ChannelResilienceGuard(1, 3, 1000, 8000);
        private readonly DispatcherTimer _loopTimer = new DispatcherTimer();
        private readonly string _instanceTag = Guid.NewGuid().ToString("N").Substring(0, 6);

        private CancellationTokenSource _cts;
        private TcpListener _tcpServer;
        private readonly ConcurrentDictionary<string, TcpClient> _serverClients = new ConcurrentDictionary<string, TcpClient>();
        private TcpClient _tcpClient;
        private UdpClient _udpClient;
        private volatile bool _running;
        private bool _uiReady;
        private bool _remoteIpUserEdited;
        private bool _updatingRemoteIp;

        public NetworkDebugView(IHarnessContext scope, WindowOpenRequest request)
        {
            InitializeComponent();
            _scope = scope;
            _pane = scope.GetPaneController();
            Console.IsHexDisplay = false;

            _nicService = scope.Get<INetworkInterfaceService>(ServiceKeys.NetworkInterfaces);
            NicSelector.Bind(_nicService, includeAnyOption: true, includeLoopback: true, scope: scope);

            _resilience.StateChanged += OnResilienceChanged;
            _loopTimer.Tick += async (s, e) => await SendCurrentPayloadAsync();

            scope.On<BridgeFrameEvent>(OnBridgeFrameReceived);
            scope.On<HardwareChangedEvent>(evt =>
            {
                if (evt.Kind == HardwareChangeKind.NetworkChanged)
                {
                    Dispatcher.BeginInvoke(new Action(() => Console.AppendSystem("检测到本机网卡配置波动，已自动刷新网卡列表。")));
                }
            });

            scope.Effect(() => _loopTimer.Stop(), "StopNetworkLoopTimer");
            scope.Effect(() => StopInternal(), "StopNetworkSockets");
            scope.Effect(() => Console.Dispose(), "DisposeNetworkPacketConsole");

            ApplyInitialParameters(request);
            NicSelector.SelectedNicChanged += OnSelectedNicChanged;
            SyncRemoteIpToNic(NicSelector.SelectedNic);
            UpdateModeUi();
            _uiReady = true;
        }

        private void ApplyInitialParameters(WindowOpenRequest request)
        {
            if (request == null) return;
            var proto = request.GetParam<string>("protocol");
            if (proto == "tcp-client") CmbProtocol.SelectedIndex = 1;
            else if (proto == "udp") CmbProtocol.SelectedIndex = 2;

            var ip = request.GetParam<string>("ip");
            if (!string.IsNullOrWhiteSpace(ip))
            {
                SetRemoteIpProgrammatically(ip);
                _remoteIpUserEdited = true;
            }

            var port = request.GetParam<int>("port", 0);
            if (port > 0) TxtRemotePort.Text = port.ToString();

            var localIp = request.GetParam<string>("localIp");
            if (!string.IsNullOrWhiteSpace(localIp)) NicSelector.SelectByIp(localIp);
        }

        private void OnSelectedNicChanged(NicInfo nic)
        {
            SyncRemoteIpToNic(nic);
        }

        private void OnRemoteIpTextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_uiReady || _updatingRemoteIp) return;
            _remoteIpUserEdited = true;
        }

        private void SyncRemoteIpToNic(NicInfo nic)
        {
            if (_remoteIpUserEdited || TxtRemoteIp == null) return;
            string targetIp = ResolveDefaultIpForNic(nic);
            if (!string.IsNullOrWhiteSpace(targetIp))
            {
                SetRemoteIpProgrammatically(targetIp);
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

        private void SetRemoteIpProgrammatically(string ipText)
        {
            _updatingRemoteIp = true;
            try
            {
                TxtRemoteIp.Text = ipText;
            }
            finally
            {
                _updatingRemoteIp = false;
            }
        }

        private string SelectedProtocol => (CmbProtocol.SelectedItem as ComboBoxItem)?.Tag as string ?? "tcp-server";

        private void OnProtocolChanged(object sender, SelectionChangedEventArgs e) => UpdateModeUi();

        private void UpdateModeUi()
        {
            if (ClientsCard == null) return;
            var proto = SelectedProtocol;
            bool isServer = proto == "tcp-server";
            bool isClient = proto == "tcp-client";

            ClientsCard.Visibility = isServer ? Visibility.Visible : Visibility.Collapsed;
            ColLocalPort.Width = isClient ? new GridLength(0) : new GridLength(88);
            PanelLocalPort.Visibility = isClient ? Visibility.Collapsed : Visibility.Visible;
            PanelRemoteEndpoint.Visibility = isServer ? Visibility.Collapsed : Visibility.Visible;
            ChkAutoReconnect.Visibility = isClient ? Visibility.Visible : Visibility.Collapsed;

            if (!_running)
            {
                BtnStartStop.Content = isServer ? "开始监听" : (isClient ? "建立连接" : "打开 UDP");
            }
        }

        private void OnResilienceChanged(ResilienceState state, string msg)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                NetStatusPill.Text = string.IsNullOrWhiteSpace(msg) ? "就绪" : msg;
                switch (state)
                {
                    case ResilienceState.Connected:
                        NetStatusPill.Status = PaneHealthStatus.Connected;
                        _pane?.SetStatus(PaneHealthStatus.Connected, msg);
                        break;
                    case ResilienceState.Connecting:
                    case ResilienceState.Reconnecting:
                    case ResilienceState.Degraded:
                    case ResilienceState.CircuitOpen:
                        NetStatusPill.Status = PaneHealthStatus.Reconnecting;
                        _pane?.SetStatus(PaneHealthStatus.Reconnecting, msg);
                        break;
                    default:
                        NetStatusPill.Status = PaneHealthStatus.Idle;
                        _pane?.SetStatus(PaneHealthStatus.Idle, msg);
                        break;
                }
            }));
        }

        private async void OnStartStopClick(object sender, RoutedEventArgs e)
        {
            if (_running)
            {
                StopInternal();
                return;
            }

            if (!IPAddress.TryParse(NicSelector.SelectedNic?.IpAddress ?? "0.0.0.0", out var localIp))
                localIp = IPAddress.Any;
            var proto = SelectedProtocol;
            int localPort = 0;
            if (proto != "tcp-client")
            {
                if (!int.TryParse(TxtLocalPort.Text?.Trim(), out localPort) || localPort < 0 || localPort > 65535)
                {
                    Console.AppendSystem("请输入有效的本地端口号 (0-65535)。", isError: true);
                    return;
                }
            }

            _cts = new CancellationTokenSource();
            _running = true;
            SetRunningButtons(true);

            try
            {
                if (proto == "tcp-server")
                {
                    StartTcpServer(localIp, localPort, _cts.Token);
                }
                else if (proto == "tcp-client")
                {
                    if (!IPAddress.TryParse(TxtRemoteIp.Text?.Trim(), out var remoteIp) ||
                        !int.TryParse(TxtRemotePort.Text?.Trim(), out int remotePort))
                    {
                        throw new ArgumentException("请输入有效的目标 IP 和目标端口。");
                    }
                    _ = Task.Run(() => RunTcpClientLoopAsync(localIp, localPort, remoteIp, remotePort, _cts.Token));
                }
                else
                {
                    StartUdp(localIp, localPort, _cts.Token);
                }
            }
            catch (Exception ex)
            {
                Console.AppendSystem($"启动失败: {ex.Message}", isError: true);
                StopInternal();
            }

            await Task.CompletedTask;
        }

        private void StartTcpServer(IPAddress bindIp, int port, CancellationToken ct)
        {
            _tcpServer = new TcpListener(bindIp, port);
            _tcpServer.ExclusiveAddressUse = true;
            _tcpServer.Start();

            string label = $"TCP Server {bindIp}:{port}";
            _pane?.SetSubtitle(label);
            _resilience.MarkConnected($"正在监听 {bindIp}:{port}");
            Console.AppendSystem($"TCP Server 已启动，绑定网卡 {bindIp}:{port}");

            Task.Run(async () =>
            {
                while (!ct.IsCancellationRequested)
                {
                    try
                    {
                        var client = await _tcpServer.AcceptTcpClientAsync().ConfigureAwait(false);
                        HexUtility.ApplyIndustrialKeepAlive(client.Client);
                        string key = client.Client.RemoteEndPoint?.ToString() ?? Guid.NewGuid().ToString("N");
                        _serverClients[key] = client;
                        RefreshClientListUi();
                        Console.AppendSystem($"客户端连入: {key}");
                        _ = Task.Run(() => ReadTcpClientStreamAsync(client, key, ct));
                    }
                    catch (ObjectDisposedException) { break; }
                    catch (Exception ex)
                    {
                        if (!ct.IsCancellationRequested)
                            Console.AppendSystem($"Accept 波动已隔离: {ex.Message}", isError: true);
                        await Task.Delay(200, ct).ConfigureAwait(false);
                    }
                }
            }, ct);
        }

        private async Task ReadTcpClientStreamAsync(TcpClient client, string key, CancellationToken ct)
        {
            var buf = new byte[8192];
            try
            {
                using (client)
                {
                    var stream = client.GetStream();
                    while (!ct.IsCancellationRequested && client.Connected)
                    {
                        int n = await stream.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false);
                        if (n <= 0) break;
                        var frame = new byte[n];
                        Buffer.BlockCopy(buf, 0, frame, 0, n);
                        HandleIncomingBytes(frame, key);
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
            catch (Exception ex)
            {
                if (!ct.IsCancellationRequested && _running)
                    Console.AppendSystem($"客户端 {key} 链路断开: {ex.Message}");
            }
            finally
            {
                _serverClients.TryRemove(key, out _);
                RefreshClientListUi();
                Console.AppendSystem($"客户端已离线: {key}");
            }
        }

        private async Task RunTcpClientLoopAsync(IPAddress bindIp, int localPort, IPAddress remoteIp, int remotePort, CancellationToken ct)
        {
            bool autoReconnect = true;
            await Dispatcher.InvokeAsync(() => autoReconnect = ChkAutoReconnect.IsChecked == true);

            while (!ct.IsCancellationRequested && _running)
            {
                TcpClient client = null;
                try
                {
                    _resilience.MarkConnecting($"正在通过网卡 {bindIp} 连接 {remoteIp}:{remotePort}...");
                    if (!IPAddress.Any.Equals(bindIp) && !IPAddress.IsLoopback(remoteIp))
                    {
                        client = new TcpClient(new IPEndPoint(bindIp, 0));
                    }
                    else
                    {
                        client = new TcpClient();
                    }

                    HexUtility.ApplyIndustrialKeepAlive(client.Client);
                    _tcpClient = client;

                    var connectTask = client.ConnectAsync(remoteIp, remotePort);
                    var completed = await Task.WhenAny(connectTask, Task.Delay(4000, ct)).ConfigureAwait(false);
                    if (completed != connectTask)
                        throw new TimeoutException("TCP 连接超时 (4000ms)");
                    await connectTask.ConfigureAwait(false);

                    _pane?.SetSubtitle($"{remoteIp}:{remotePort}");
                    _resilience.MarkConnected($"已连接 {remoteIp}:{remotePort} (本机出口 {client.Client.LocalEndPoint})");
                    Console.AppendSystem($"TCP 连接建立成功: {client.Client.LocalEndPoint} -> {remoteIp}:{remotePort}");

                    var stream = client.GetStream();
                    var buf = new byte[8192];
                    while (!ct.IsCancellationRequested && client.Connected)
                    {
                        int n = await stream.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false);
                        if (n <= 0) throw new SocketException((int)SocketError.ConnectionReset);
                        var frame = new byte[n];
                        Buffer.BlockCopy(buf, 0, frame, 0, n);
                        HandleIncomingBytes(frame, $"{remoteIp}:{remotePort}");
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Console.AppendSystem($"TCP 连接波动: {ex.Message}", isError: true);
                    _resilience.RecordFailure(ex.Message);
                }
                finally
                {
                    _tcpClient = null;
                    try { client?.Close(); } catch { }
                }

                await Dispatcher.InvokeAsync(() => autoReconnect = ChkAutoReconnect.IsChecked == true);
                if (!autoReconnect || ct.IsCancellationRequested || !_running)
                {
                    await Dispatcher.InvokeAsync(StopInternal);
                    break;
                }

                var delay = _resilience.BeginReconnectAttempt();
                try { await Task.Delay(delay, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }

        private void StartUdp(IPAddress bindIp, int localPort, CancellationToken ct)
        {
            _udpClient = new UdpClient(new IPEndPoint(bindIp, localPort));
            _udpClient.EnableBroadcast = true;
            _pane?.SetSubtitle($"UDP {bindIp}:{localPort}");
            _resilience.MarkConnected($"UDP 已绑定 {bindIp}:{localPort}");
            Console.AppendSystem($"UDP 套接字已打开: {bindIp}:{localPort}");

            Task.Run(async () =>
            {
                while (!ct.IsCancellationRequested)
                {
                    try
                    {
                        var res = await _udpClient.ReceiveAsync().ConfigureAwait(false);
                        HandleIncomingBytes(res.Buffer, res.RemoteEndPoint.ToString());
                    }
                    catch (ObjectDisposedException) { break; }
                    catch (Exception ex)
                    {
                        if (!ct.IsCancellationRequested)
                            Console.AppendSystem($"UDP 接收波动已隔离: {ex.Message}", isError: true);
                        await Task.Delay(100, ct).ConfigureAwait(false);
                    }
                }
            }, ct);
        }

        private void HandleIncomingBytes(byte[] frame, string endpoint)
        {
            Console.AppendFrame(PacketDirection.Rx, frame, endpoint);

            bool bridgeOn = false;
            string bridgeName = null;
            Dispatcher.Invoke(() =>
            {
                bridgeOn = ChkBridge.IsChecked == true;
                bridgeName = TxtBridgeChannel.Text?.Trim();
            });

            if (bridgeOn && !string.IsNullOrEmpty(bridgeName))
            {
                _scope.Emit(new BridgeFrameEvent
                {
                    ChannelId = bridgeName,
                    SourceKind = "network",
                    SourceInstanceId = _instanceTag,
                    Payload = frame
                });
            }
        }

        private async void OnBridgeFrameReceived(BridgeFrameEvent evt)
        {
            if (evt == null || evt.Payload == null || evt.SourceInstanceId == _instanceTag) return;
            if (!string.Equals(evt.SourceKind, "serial", StringComparison.OrdinalIgnoreCase)) return;

            bool bridgeOn = false;
            string bridgeName = null;
            await Dispatcher.InvokeAsync(() =>
            {
                bridgeOn = ChkBridge.IsChecked == true;
                bridgeName = TxtBridgeChannel.Text?.Trim();
            });

            if (!bridgeOn || !string.Equals(bridgeName, evt.ChannelId, StringComparison.OrdinalIgnoreCase)) return;
            await Dispatcher.InvokeAsync(() => _ = SendBytesAsync(evt.Payload, $"桥接<-{evt.ChannelId}"));
        }

        private async Task SendCurrentPayloadAsync()
        {
            if (!_running)
            {
                Console.AppendSystem("请先启动监听或建立连接。", isError: true);
                return;
            }

            var text = TxtSend.Text ?? string.Empty;
            if (string.IsNullOrEmpty(text)) return;

            byte[] bytes;
            try
            {
                bytes = ChkHexSend.IsChecked == true ? HexUtility.ParseHex(text) : Encoding.UTF8.GetBytes(text);
            }
            catch (Exception ex)
            {
                Console.AppendSystem($"发送格式错误: {ex.Message}", isError: true);
                return;
            }

            if (CmbSuffix.SelectedIndex == 1) bytes = bytes.Concat(new byte[] { 0x0D, 0x0A }).ToArray();
            else if (CmbSuffix.SelectedIndex == 2) bytes = HexUtility.AppendModbusCrc16(bytes);

            await SendBytesAsync(bytes, null);
            if (ChkClearAfterSend.IsChecked == true) TxtSend.Clear();
        }

        private async Task SendBytesAsync(byte[] bytes, string labelOverride)
        {
            if (!_running || bytes == null || bytes.Length == 0) return;
            string proto = SelectedProtocol;

            try
            {
                if (proto == "tcp-server")
                {
                    var selectedKey = ClientList.SelectedItem as string;
                    var targets = !string.IsNullOrEmpty(selectedKey) && _serverClients.TryGetValue(selectedKey, out var single)
                        ? new[] { new KeyValuePair<string, TcpClient>(selectedKey, single) }
                        : _serverClients.ToArray();

                    if (targets.Length == 0)
                    {
                        Console.AppendSystem("当前没有在线客户端。", isError: true);
                        return;
                    }

                    foreach (var kv in targets)
                    {
                        try
                        {
                            var s = kv.Value.GetStream();
                            await s.WriteAsync(bytes, 0, bytes.Length);
                            Console.AppendFrame(PacketDirection.Tx, bytes, labelOverride ?? kv.Key);
                        }
                        catch (Exception ex)
                        {
                            Console.AppendSystem($"发往 {kv.Key} 失败: {ex.Message}", isError: true);
                        }
                    }
                }
                else if (proto == "tcp-client")
                {
                    var c = _tcpClient;
                    if (c == null || !c.Connected)
                    {
                        Console.AppendSystem("TCP Client 未连接。", isError: true);
                        return;
                    }
                    string targetLabel = labelOverride ?? $"{TxtRemoteIp.Text}:{TxtRemotePort.Text}";
                    await c.GetStream().WriteAsync(bytes, 0, bytes.Length);
                    Console.AppendFrame(PacketDirection.Tx, bytes, targetLabel);
                }
                else
                {
                    var u = _udpClient;
                    if (u == null) return;
                    if (!IPAddress.TryParse(TxtRemoteIp.Text?.Trim(), out var targetIp) ||
                        !int.TryParse(TxtRemotePort.Text?.Trim(), out int targetPort))
                    {
                        Console.AppendSystem("UDP 目标 IP 或端口无效。", isError: true);
                        return;
                    }
                    await u.SendAsync(bytes, bytes.Length, new IPEndPoint(targetIp, targetPort));
                    Console.AppendFrame(PacketDirection.Tx, bytes, labelOverride ?? $"{targetIp}:{targetPort}");
                }
            }
            catch (Exception ex)
            {
                Console.AppendSystem($"网络发送异常: {ex.Message}", isError: true);
            }
        }

        private void StopInternal()
        {
            _running = false;
            _loopTimer.Stop();
            var cts = _cts;
            _cts = null;
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
                try { cts.Dispose(); } catch { }
            }

            var srv = _tcpServer;
            _tcpServer = null;
            if (srv != null)
            {
                try { srv.Stop(); } catch { }
                try { srv.Server?.Close(0); } catch { }
            }

            foreach (var kv in _serverClients.ToArray())
            {
                SafeCloseTcpClient(kv.Value);
            }
            _serverClients.Clear();

            var tcp = _tcpClient;
            _tcpClient = null;
            SafeCloseTcpClient(tcp);

            var udp = _udpClient;
            _udpClient = null;
            if (udp != null)
            {
                try { udp.Close(); } catch { }
                try { udp.Dispose(); } catch { }
            }

            _resilience.MarkDisconnected("连接已安全关闭");
            _pane?.SetSubtitle(string.Empty);

            Dispatcher.BeginInvoke(new Action(() =>
            {
                ChkLoopSend.IsChecked = false;
                RefreshClientListUi();
                SetRunningButtons(false);
            }));
        }

        private static void SafeCloseTcpClient(TcpClient client)
        {
            if (client == null) return;
            try
            {
                if (client.Client != null && client.Client.Connected)
                    client.Client.Shutdown(SocketShutdown.Both);
            }
            catch { }
            try { client.Close(); } catch { }
            try { client.Dispose(); } catch { }
        }

        private void SetRunningButtons(bool running)
        {
            CmbProtocol.IsEnabled = !running;
            NicSelector.IsEnabled = !running;
            TxtLocalPort.IsEnabled = !running;
            bool lockRemote = running && SelectedProtocol == "tcp-client";
            TxtRemoteIp.IsEnabled = !lockRemote;
            TxtRemotePort.IsEnabled = !lockRemote;
            if (running)
            {
                BtnStartStop.Content = SelectedProtocol == "tcp-server" ? "停止监听" : (SelectedProtocol == "tcp-client" ? "断开连接" : "关闭 UDP");
                BtnStartStop.SetResourceReference(StyleProperty, "Soon502.Style.Button.Danger");
            }
            else
            {
                BtnStartStop.SetResourceReference(StyleProperty, "Soon502.Style.Button.Primary");
                UpdateModeUi();
            }
        }

        private void RefreshClientListUi()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                ClientList.ItemsSource = _serverClients.Keys.OrderBy(k => k).ToList();
            }));
        }

        public void OnActivated() { }
        public void OnDeactivated() { }

        public bool CanClose(out string reason)
        {
            if (_running)
            {
                reason = "当前网口调试处于连接或监听状态。\n\n关闭窗口将立即断开连接并释放占用端口，是否确认关闭？";
                return false;
            }
            reason = null;
            return true;
        }

        private void OnKickClientClick(object sender, RoutedEventArgs e)
        {
            if (ClientList.SelectedItem is string key && _serverClients.TryRemove(key, out var c))
            {
                try { c.Close(); } catch { }
                RefreshClientListUi();
            }
        }

        private void OnHexSendChanged(object sender, RoutedEventArgs e)
        {
            if (TxtSend == null || string.IsNullOrEmpty(TxtSend.Text)) return;
            if (ChkHexSend.IsChecked == true)
            {
                TxtSend.Text = HexUtility.ToHexString(Encoding.UTF8.GetBytes(TxtSend.Text));
            }
            else if (TryConvertHexToText(TxtSend.Text, out var text, out var reason))
            {
                TxtSend.Text = text;
            }
            else if (!string.IsNullOrEmpty(reason))
            {
                Console?.AppendSystem(reason);
            }
        }

        private static bool TryConvertHexToText(string hexText, out string text, out string reason)
        {
            text = string.Empty;
            reason = null;
            if (string.IsNullOrWhiteSpace(hexText)) return true;

            var cleaned = new StringBuilder(hexText.Length);
            for (int i = 0; i < hexText.Length; i++)
            {
                char c = hexText[i];
                if (c == '0' && i + 1 < hexText.Length && (hexText[i + 1] == 'x' || hexText[i + 1] == 'X'))
                {
                    i++;
                    continue;
                }
                if (char.IsWhiteSpace(c) || c == ',' || c == '-' || c == ';') continue;
                if (!Uri.IsHexDigit(c))
                {
                    reason = "当前内容包含非十六进制字符，已保留原内容";
                    return false;
                }
                cleaned.Append(c);
            }

            if (cleaned.Length == 0) return true;
            if (cleaned.Length % 2 != 0)
            {
                reason = "十六进制字符长度为奇数，已保留原内容";
                return false;
            }

            var bytes = new byte[cleaned.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = Convert.ToByte(cleaned.ToString(i * 2, 2), 16);
                byte b = bytes[i];
                if (b == 0x00 || (b < 0x20 && b != 0x09 && b != 0x0A && b != 0x0D) || b == 0x7F)
                {
                    reason = "当前 HEX 含不可见控制字节，已保留原内容以防数据丢失";
                    return false;
                }
            }

            try
            {
                text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
                return true;
            }
            catch (DecoderFallbackException)
            {
                reason = "当前 HEX 非有效 UTF-8 文本，已保留原内容以防乱码";
                return false;
            }
        }

        private async void OnSendClick(object sender, RoutedEventArgs e) => await SendCurrentPayloadAsync();
        private void OnClearInputClick(object sender, RoutedEventArgs e) => TxtSend.Clear();

        private void OnLoopChanged(object sender, RoutedEventArgs e)
        {
            if (ChkLoopSend.IsChecked == true)
            {
                if (!int.TryParse(TxtLoopInterval.Text?.Trim(), out int ms) || ms < 20) ms = 1000;
                _loopTimer.Interval = TimeSpan.FromMilliseconds(ms);
                _loopTimer.Start();
            }
            else
            {
                _loopTimer.Stop();
            }
        }
    }
}
