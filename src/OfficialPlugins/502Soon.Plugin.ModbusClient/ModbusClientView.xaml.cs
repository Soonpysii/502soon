using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Sy.Communication;
using Sy.Communication.Core;
using Sy.Communication.Core.Device;
using Sy.Communication.ModBus;
using Soon502.Harness.Abstractions;
using Soon502.Harness.Core.Resilience;

namespace Soon502.Plugin.ModbusClient
{
    public sealed class ModbusClientWindowDescriptor : IWindowDescriptor
    {
        public string TypeId => "502soon.window.modbus-client";
        public string Title => "Modbus 主站";
        public string Category => "modbus";
        public string IconGlyph => "activity";
        public int Order => 60;
        public bool AllowMultipleInstances => true;
        public WindowSizeHint DefaultSize => new WindowSizeHint { Width = 980, Height = 680, MinWidth = 720, MinHeight = 480 };

        public object CreateView(IHarnessContext windowScope, WindowOpenRequest request) => new ModbusClientView(windowScope, request);
    }

    public sealed class ModbusClientPlugin : IHarnessPlugin
    {
        public PluginMetadata Metadata { get; } = new PluginMetadata
        {
            Id = "502soon.plugin.modbus-client",
            Name = "Modbus 主站",
            Version = "1.0.3",
            ContractApiVersion = "1.0",
            Category = "modbus",
            IconGlyph = "activity",
            Description = "Modbus TCP/RTU/ASCII/UDP 全协议主站调试工具"
        };

        public IReadOnlyList<string> Inject => new[] { ServiceKeys.Workbench };

        public void Apply(IHarnessContext ctx)
        {
            var wb = ctx.Get<IWorkbenchService>(ServiceKeys.Workbench);
            var reg = wb.RegisterWindow(new ModbusClientWindowDescriptor());
            ctx.Effect(() => reg.Dispose(), "UnregisterModbusClientWindow");

            var actReg = wb.RegisterContextAction(new ContextActionContribution
            {
                ActionId = "modbus.open-client",
                TargetGroup = "device.endpoint",
                Title = "用 Modbus 客户端连接此设备 (502)",
                IconGlyph = "activity",
                Order = 20,
                Execute = payload =>
                {
                    var req = new WindowOpenRequest { WindowTypeId = "502soon.window.modbus-client", ForceNewInstance = true };
                    if (payload != null)
                        foreach (var kv in payload) req.Parameters[kv.Key] = kv.Value;
                    req.Parameters["port"] = 502;
                    wb.OpenWindow(req);
                }
            });
            ctx.Effect(() => actReg.Dispose(), "UnregisterModbusContextAction");
        }
    }

    public sealed class WatchPointRow : INotifyPropertyChanged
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

        private string _currentValue = "-";
        private string _elapsedText = "-";
        private string _statusText = "等待读取";

        public string Name { get; set; }
        public string Address { get; set; }
        public string DataType { get; set; }

        public string CurrentValue
        {
            get => _currentValue;
            set { if (_currentValue != value) { _currentValue = value; OnPropertyChanged(); OnPropertyChanged(nameof(ValueBrush)); } }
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

        public Brush ValueBrush => _currentValue == "-" ? IdleTextBrush : LiveValueBrush;
        public Brush StatusFg => _statusText == "正常" ? OkFg : (_statusText.StartsWith("波动") ? WarnFg : IdleTextBrush);
        public Brush StatusBg => _statusText == "正常" ? OkBg : (_statusText.StartsWith("波动") ? WarnBg : IdleBg);
        public Brush StatusBorder => _statusText == "正常" ? OkBorder : (_statusText.StartsWith("波动") ? WarnBorder : IdleBorder);

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public partial class ModbusClientView : UserControl, IWindowLifecycleAware
    {
        private readonly IPaneController _pane;
        private readonly INetworkInterfaceService _nicService;
        private readonly ObservableCollection<WatchPointRow> _watches = new ObservableCollection<WatchPointRow>();
        private readonly SemaphoreSlim _ioGate = new SemaphoreSlim(1, 1);
        private readonly ChannelResilienceGuard _resilience = new ChannelResilienceGuard(2, 5, 1000, 8000);
        private readonly DispatcherTimer _pollTimer = new DispatcherTimer();
        private IReadWriteNet _client;
        private IDisposable _clientDisposable;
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
            if (_isConnecting || _client != null)
            {
                reason = _isConnecting
                    ? "Modbus 主站正在建立连接中。\n\n关闭窗口将中断连接并释放端口，是否确认关闭？"
                    : "Modbus 主站当前已连接设备。\n\n关闭窗口将立即断开连接并释放占用端口，是否确认关闭？";
                return false;
            }
            reason = null;
            return true;
        }

        public ModbusClientView(IHarnessContext scope, WindowOpenRequest request)
        {
            InitializeComponent();
            _pane = scope.GetPaneController();
            WatchGrid.ItemsSource = _watches;
            Console.IsHexDisplay = false;

            if (scope.TryGet<IHardwareWatchdogService>(ServiceKeys.HardwareWatchdog, out var wd))
            {
                CmbSerialPort.ItemsSource = wd.GetSerialPorts();
                if (CmbSerialPort.Items.Count > 0) CmbSerialPort.SelectedIndex = 0;
            }

            _watches.Add(new WatchPointRow { Name = "保持寄存器 0", Address = "0", DataType = "Int16" });
            _watches.Add(new WatchPointRow { Name = "保持寄存器 1", Address = "1", DataType = "Int16" });
            _watches.Add(new WatchPointRow { Name = "浮点值 2", Address = "2", DataType = "Float" });

            scope.TryGet<INetworkInterfaceService>(ServiceKeys.NetworkInterfaces, out _nicService);
            var ip = request?.GetParam<string>("ip");
            if (!string.IsNullOrWhiteSpace(ip))
            {
                SetIpProgrammatically(ip);
                _ipUserEdited = true;
            }
            else
            {
                SyncIpFromActiveNic();
            }

            if (_nicService != null)
            {
                Action onNicChanged = () => Dispatcher.BeginInvoke(new Action(SyncIpFromActiveNic));
                _nicService.InterfacesChanged += onNicChanged;
                scope.Effect(() => _nicService.InterfacesChanged -= onNicChanged, "UnsubscribeModbusNicChanged");
            }
            _uiReady = true;

            var port = request?.GetParam<int>("port", 0) ?? 0;
            if (port > 0) TxtPort.Text = port.ToString();

            _pollTimer.Tick += async (s, e) => await PollAllWatchesAsync();

            scope.Effect(() => _pollTimer.Stop(), "StopModbusPollTimer");
            scope.Effect(() => { _disposed = true; DisconnectInternal(); }, "DisconnectModbusClient");
            scope.Effect(() => Console.Dispose(), "DisposeModbusClientConsole");
        }

        private void OnIpTextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_uiReady || _updatingIp) return;
            _ipUserEdited = true;
        }

        private void SyncIpFromActiveNic()
        {
            if (_ipUserEdited || TxtIp == null) return;
            var firstPhysical = _nicService?.GetActiveIpv4Interfaces(includeLoopback: false)?.FirstOrDefault();
            SetIpProgrammatically(firstPhysical?.IpAddress ?? "127.0.0.1");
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

        private string SelectedMode => (CmbMode.SelectedItem as ComboBoxItem)?.Tag as string ?? "tcp";

        private void OnModeChanged(object sender, SelectionChangedEventArgs e)
        {
            if (TcpParamsPanel == null) return;
            bool isSerial = SelectedMode == "rtu" || SelectedMode == "ascii";
            TcpParamsPanel.Visibility = isSerial ? Visibility.Collapsed : Visibility.Visible;
            SerialParamsPanel.Visibility = isSerial ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void OnConnectClick(object sender, RoutedEventArgs e)
        {
            if (_client != null)
            {
                DisconnectInternal();
                return;
            }

            if (!byte.TryParse(TxtStation.Text?.Trim(), out byte station)) station = 1;
            var format = ParseDataFormat();
            bool zeroBased = ChkZeroBased.IsChecked == true;
            var mode = SelectedMode;
            string ip = TxtIp.Text?.Trim() ?? "127.0.0.1";
            int port = 502;
            if (mode != "rtu" && mode != "ascii")
            {
                if (!int.TryParse(TxtPort.Text?.Trim(), out port) || port <= 0 || port > 65535)
                {
                    Console.AppendSystem("请输入有效端口号 (1-65535)。", isError: true);
                    return;
                }
            }
            string portName = (CmbSerialPort.SelectedItem as SerialPortDescriptor)?.PortName;
            int.TryParse(TxtBaud.Text?.Trim(), out int baud);
            if (baud <= 0) baud = 9600;

            _isConnecting = true;
            BtnConnect.IsEnabled = false;
            ConnStatusPill.Status = PaneHealthStatus.Reconnecting;
            ConnStatusPill.Text = "连接中...";
            _pane?.SetStatus(PaneHealthStatus.Reconnecting, $"正在连接 {ip}:{port}...");
            try
            {
                await Task.Run(() =>
                {
                    if (mode == "tcp")
                    {
                        var c = new ModbusTcpNet(ip, port, station)
                        {
                            DataFormat = format,
                            AddressStartWithZero = zeroBased,
                            ConnectTimeOut = 3000,
                            ReceiveTimeOut = 2500
                        };
                        var r = c.ConnectServer();
                        if (!r.IsSuccess) throw new InvalidOperationException(r.Message);
                        _client = c;
                        _clientDisposable = c;
                    }
                    else if (mode == "rtu-tcp")
                    {
                        var c = new ModbusRtuOverTcp(ip, port, station)
                        {
                            DataFormat = format,
                            AddressStartWithZero = zeroBased,
                            ConnectTimeOut = 3000,
                            ReceiveTimeOut = 2500
                        };
                        var r = c.ConnectServer();
                        if (!r.IsSuccess) throw new InvalidOperationException(r.Message);
                        _client = c;
                        _clientDisposable = c;
                    }
                    else if (mode == "udp")
                    {
                        var c = new ModbusUdpNet(ip, port, station)
                        {
                            DataFormat = format,
                            AddressStartWithZero = zeroBased,
                            ReceiveTimeOut = 2500
                        };
                        _client = c;
                        _clientDisposable = c;
                    }
                    else if (mode == "rtu")
                    {
                        if (string.IsNullOrWhiteSpace(portName)) throw new InvalidOperationException("请选择串口号。");
                        var c = new ModbusRtu(station) { DataFormat = format, AddressStartWithZero = zeroBased };
                        c.SerialPortInni(portName, baud);
                        var r = c.Open();
                        if (!r.IsSuccess) throw new InvalidOperationException(r.Message);
                        _client = c;
                        _clientDisposable = c;
                    }
                    else
                    {
                        if (string.IsNullOrWhiteSpace(portName)) throw new InvalidOperationException("请选择串口号。");
                        var c = new ModbusAscii(station) { DataFormat = format, AddressStartWithZero = zeroBased };
                        c.SerialPortInni(portName, baud);
                        var r = c.Open();
                        if (!r.IsSuccess) throw new InvalidOperationException(r.Message);
                        _client = c;
                        _clientDisposable = c;
                    }
                });

                if (_disposed)
                {
                    DisconnectInternal();
                    return;
                }

                _resilience.MarkConnected("Modbus 主站已就绪");
                BtnConnect.Content = "断开";
                BtnConnect.SetResourceReference(StyleProperty, "Soon502.Style.Button.Danger");
                SetConnectionInputsEnabled(false);
                string subtitle = (mode == "rtu" || mode == "ascii") ? mode.ToUpperInvariant() : $"{ip}:{port}";
                ConnStatusPill.Status = PaneHealthStatus.Connected;
                ConnStatusPill.Text = "已连接";
                _pane?.SetStatus(PaneHealthStatus.Connected, $"已连接 {subtitle}");
                _pane?.SetSubtitle(subtitle);
                Console.AppendSystem($"Modbus 客户端连接成功 ({mode.ToUpperInvariant()} / 站号 {station})");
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
            var d = _clientDisposable;
            _client = null;
            _clientDisposable = null;
            if (d != null)
            {
                try
                {
                    if (d is DeviceTcpNet tcp) tcp.ConnectClose();
                    else if (d is DeviceSerialPort sp) sp.Close();
                    d.Dispose();
                }
                catch { }
            }

            Dispatcher.BeginInvoke(new Action(() =>
            {
                ChkPolling.IsChecked = false;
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
            CmbMode.IsEnabled = enabled;
            TxtIp.IsEnabled = enabled;
            TxtPort.IsEnabled = enabled;
            CmbSerialPort.IsEnabled = enabled;
            TxtBaud.IsEnabled = enabled;
            TxtStation.IsEnabled = enabled;
            CmbFormat.IsEnabled = enabled;
            ChkZeroBased.IsEnabled = enabled;
        }

        private async void OnReadClick(object sender, RoutedEventArgs e)
        {
            var addr = TxtAddr.Text?.Trim();
            var type = (CmbDataType.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Int16";
            var res = await ReadTypedAsync(addr, type);
            if (res.ok)
            {
                TxtValue.Text = res.value;
                Console.AppendSystem($"READ [{type}] {addr} => {res.value} ({res.elapsedMs}ms)");
            }
            else
            {
                Console.AppendSystem($"READ [{type}] {addr} 失败: {res.error}", isError: true);
            }
        }

        private async void OnWriteClick(object sender, RoutedEventArgs e)
        {
            if (_client == null) { Console.AppendSystem("请先连接 Modbus 设备。", isError: true); return; }
            var addr = TxtAddr.Text?.Trim();
            var type = (CmbDataType.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Int16";
            var rawVal = TxtValue.Text?.Trim() ?? string.Empty;

            await _ioGate.WaitAsync();
            try
            {
                OperateResult r = await Task.Run(() =>
                {
                    switch (type)
                    {
                        case "Bool": return _client.Write(addr, rawVal == "1" || string.Equals(rawVal, "true", StringComparison.OrdinalIgnoreCase));
                        case "Int16": return _client.Write(addr, short.Parse(rawVal));
                        case "UInt16": return _client.Write(addr, ushort.Parse(rawVal));
                        case "Int32": return _client.Write(addr, int.Parse(rawVal));
                        case "Float": return _client.Write(addr, float.Parse(rawVal));
                        case "Double": return _client.Write(addr, double.Parse(rawVal));
                        case "String": return _client.Write(addr, rawVal);
                        default: return new OperateResult("不支持的类型");
                    }
                });

                Console.AppendSystem(r.IsSuccess ? $"WRITE [{type}] {addr} = {rawVal} 成功" : $"WRITE 失败: {r.Message}", !r.IsSuccess);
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

        private async Task<(bool ok, string value, string error, long elapsedMs)> ReadTypedAsync(string addr, string type)
        {
            var cli = _client;
            if (cli == null) return (false, null, "未连接", 0);

            if (!await _ioGate.WaitAsync(1500))
                return (false, null, "通信队列忙", 0);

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
                        case "String": { var r = cli.ReadString(addr, 10); return (r.IsSuccess, r.Content, r.Message, sw.ElapsedMilliseconds); }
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

        private async Task PollAllWatchesAsync()
        {
            if (_pollInFlight || _client == null || _watches.Count == 0) return;
            _pollInFlight = true;
            try
            {
                foreach (var row in _watches)
                {
                    if (_client == null) break;
                    var res = await ReadTypedAsync(row.Address, row.DataType);
                    if (res.ok)
                    {
                        row.CurrentValue = res.value;
                        row.ElapsedText = $"{res.elapsedMs}ms";
                        row.StatusText = "正常";
                        _resilience.MarkConnected();
                        _pane?.SetStatus(PaneHealthStatus.Connected, "轮询正常");
                    }
                    else
                    {
                        row.StatusText = $"波动: {res.error}";
                        bool trip = _resilience.RecordFailure(res.error);
                        _pane?.SetStatus(PaneHealthStatus.Warning, $"通信波动 ({_resilience.ConsecutiveFailures}次): {res.error}");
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

        private void OnPollToggle(object sender, RoutedEventArgs e)
        {
            if (ChkPolling.IsChecked == true)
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
            var type = (CmbDataType.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Int16";
            if (string.IsNullOrEmpty(addr)) return;
            _watches.Add(new WatchPointRow { Name = $"点位 {addr}", Address = addr, DataType = type });
        }

        private void OnRemoveWatchClick(object sender, RoutedEventArgs e)
        {
            if (WatchGrid.SelectedItem is WatchPointRow row) _watches.Remove(row);
        }

        private Sy.Communication.Core.DataFormat ParseDataFormat()
        {
            var text = (CmbFormat.SelectedItem as ComboBoxItem)?.Content?.ToString();
            return Enum.TryParse(text, out Sy.Communication.Core.DataFormat fmt) ? fmt : Sy.Communication.Core.DataFormat.CDAB;
        }
    }
}
