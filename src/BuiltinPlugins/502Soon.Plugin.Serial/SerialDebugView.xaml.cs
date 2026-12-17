using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using Soon502.Harness.Abstractions;
using Soon502.Harness.Core.Resilience;
using Soon502.UI.Kit.Controls;

namespace Soon502.Plugin.Serial
{
    public sealed class SerialWindowDescriptor : IWindowDescriptor
    {
        public string TypeId => "502soon.window.serial";
        public string Title => "串口调试";
        public string Category => "comm";
        public string IconGlyph => "cable";
        public int Order => 10;
        public bool AllowMultipleInstances => true;
        public WindowSizeHint DefaultSize => new WindowSizeHint { Width = 960, Height = 680, MinWidth = 680, MinHeight = 500 };

        public object CreateView(IHarnessContext windowScope, WindowOpenRequest request) => new SerialDebugView(windowScope, request);
    }

    public sealed class SerialPlugin : IHarnessPlugin
    {
        public PluginMetadata Metadata { get; } = new PluginMetadata
        {
            Id = "502soon.plugin.serial",
            Name = "串口调试",
            Version = "1.0.1",
            ContractApiVersion = "1.1",
            MinHostVersion = "1.1.0",
            Category = "comm",
            IconGlyph = "cable",
            Description = "RS-232 / RS-485 串口通信调试",
            IsBuiltin = false
        };

        public IReadOnlyList<string> Inject => new[] { ServiceKeys.Workbench, ServiceKeys.HardwareWatchdog };

        public void Apply(IHarnessContext ctx)
        {
            var workbench = ctx.Get<IWorkbenchService>(ServiceKeys.Workbench);
            var reg = workbench.RegisterWindow(new SerialWindowDescriptor());
            ctx.Effect(() => reg.Dispose(), "UnregisterSerialWindow");

            if (ctx.TryGet<IToolRegistry>(ServiceKeys.ToolRegistry, out var tools))
            {
                var toolReg = tools.RegisterTool(new ToolDefinition
                {
                    Name = "serial.list-ports",
                    PluginId = Metadata.Id,
                    Description = "列出当前系统可用串口设备",
                    Handler = (args, ct) =>
                    {
                        var wd = ctx.Get<IHardwareWatchdogService>(ServiceKeys.HardwareWatchdog);
                        return Task.FromResult<object>(wd.GetSerialPorts());
                    }
                });
                ctx.Effect(() => toolReg.Dispose(), "UnregisterSerialListTool");
            }
        }
    }

    public partial class SerialDebugView : UserControl, IWindowLifecycleAware
    {
        private readonly IHarnessContext _scope;
        private readonly IHardwareWatchdogService _watchdog;
        private readonly IPaneController _pane;
        private readonly ResilientSerialChannel _channel = new ResilientSerialChannel();
        private readonly DispatcherTimer _loopTimer = new DispatcherTimer();
        private readonly string _instanceTag = Guid.NewGuid().ToString("N").Substring(0, 6);
        private bool _uiReady;

        public SerialDebugView(IHarnessContext scope, WindowOpenRequest request)
        {
            InitializeComponent();
            _scope = scope;
            _watchdog = scope.Get<IHardwareWatchdogService>(ServiceKeys.HardwareWatchdog);
            _pane = scope.GetPaneController();

            _channel.DataReceived += OnSerialDataReceived;
            _channel.StatusMessage += msg => Dispatcher.BeginInvoke(new Action(() => Console.AppendSystem(msg)));
            _channel.Resilience.StateChanged += OnResilienceStateChanged;

            _loopTimer.Tick += async (s, e) => await SendCurrentPayloadAsync();

            scope.On<HardwareChangedEvent>(OnHardwareChanged);

            scope.On<BridgeFrameEvent>(OnBridgeFrameReceived);

            scope.Effect(() => _loopTimer.Stop(), "StopSerialLoopTimer");
            scope.Effect(() => _channel.Dispose(), "DisposeResilientSerialChannel");
            scope.Effect(() => Console.Dispose(), "DisposeSerialPacketConsole");

            RefreshPorts();
            var initPort = request?.GetParam<string>("port");
            if (!string.IsNullOrEmpty(initPort))
            {
                SelectPortByName(initPort);
            }
            _uiReady = true;
        }

        private void RefreshPorts()
        {
            var prev = (CmbPort.SelectedItem as SerialPortDescriptor)?.PortName;
            var ports = _watchdog.GetSerialPorts();
            CmbPort.ItemsSource = ports;
            var match = !string.IsNullOrEmpty(prev)
                ? ports.FirstOrDefault(p => string.Equals(p.PortName, prev, StringComparison.OrdinalIgnoreCase))
                : null;
            CmbPort.SelectedItem = match ?? ports.FirstOrDefault();
        }

        private void SelectPortByName(string portName)
        {
            if (CmbPort.ItemsSource is IEnumerable<SerialPortDescriptor> ports)
            {
                var found = ports.FirstOrDefault(p => string.Equals(p.PortName, portName, StringComparison.OrdinalIgnoreCase));
                if (found != null) CmbPort.SelectedItem = found;
            }
        }

        private void OnHardwareChanged(HardwareChangedEvent evt)
        {
            if (evt.Kind == HardwareChangeKind.SerialPortArrived || evt.Kind == HardwareChangeKind.SerialPortRemoved)
            {
                _channel.NotifyHardwareChange(evt.Kind == HardwareChangeKind.SerialPortArrived, evt.DeviceName);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    RefreshPorts();
                    Console.AppendSystem(evt.Detail, isError: evt.Kind == HardwareChangeKind.SerialPortRemoved);
                }));
            }
        }

        private void OnResilienceStateChanged(ResilienceState state, string message)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                ChannelStatusPill.Text = string.IsNullOrWhiteSpace(message) ? "就绪" : message;
                switch (state)
                {
                    case ResilienceState.Connected:
                        ChannelStatusPill.Status = PaneHealthStatus.Connected;
                        BtnToggleOpen.Content = "关闭串口";
                        BtnToggleOpen.SetResourceReference(StyleProperty, "Soon502.Style.Button.Danger");
                        SetPortInputsEnabled(false);
                        _pane?.SetStatus(PaneHealthStatus.Connected, message);
                        _pane?.SetSubtitle($"{_channel.ActivePortName}");
                        break;
                    case ResilienceState.Connecting:
                    case ResilienceState.Reconnecting:
                    case ResilienceState.Degraded:
                    case ResilienceState.CircuitOpen:
                        ChannelStatusPill.Status = PaneHealthStatus.Reconnecting;
                        BtnToggleOpen.Content = "停止重连";
                        BtnToggleOpen.SetResourceReference(StyleProperty, "Soon502.Style.Button.Danger");
                        SetPortInputsEnabled(false);
                        _pane?.SetStatus(PaneHealthStatus.Reconnecting, message);
                        break;
                    default:
                        ChannelStatusPill.Status = PaneHealthStatus.Idle;
                        BtnToggleOpen.Content = "打开串口";
                        BtnToggleOpen.SetResourceReference(StyleProperty, "Soon502.Style.Button.Primary");
                        SetPortInputsEnabled(true);
                        _pane?.SetStatus(PaneHealthStatus.Idle, message);
                        _pane?.SetSubtitle(string.Empty);
                        break;
                }
            }));
        }

        private void OnSerialDataReceived(byte[] frame)
        {
            Console.AppendFrame(PacketDirection.Rx, frame, _channel.ActivePortName);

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
                    SourceKind = "serial",
                    SourceInstanceId = _instanceTag,
                    Payload = frame
                });
            }
        }

        private async void OnBridgeFrameReceived(BridgeFrameEvent evt)
        {
            if (evt == null || evt.Payload == null || evt.SourceInstanceId == _instanceTag) return;
            if (!string.Equals(evt.SourceKind, "network", StringComparison.OrdinalIgnoreCase)) return;

            bool bridgeOn = false;
            string bridgeName = null;
            await Dispatcher.InvokeAsync(() =>
            {
                bridgeOn = ChkBridge.IsChecked == true;
                bridgeName = TxtBridgeChannel.Text?.Trim();
            });

            if (!bridgeOn || !string.Equals(bridgeName, evt.ChannelId, StringComparison.OrdinalIgnoreCase)) return;

            if (await _channel.SendAsync(evt.Payload))
            {
                Console.AppendFrame(PacketDirection.Tx, evt.Payload, $"桥接<-{evt.ChannelId}");
            }
        }

        private void OnToggleOpenClick(object sender, RoutedEventArgs e)
        {
            if (_channel.IsOpen || _channel.Resilience.State == ResilienceState.Reconnecting)
            {
                _loopTimer.Stop();
                ChkLoopSend.IsChecked = false;
                _channel.Close();
                return;
            }

            var selected = CmbPort.SelectedItem as SerialPortDescriptor;
            if (selected == null)
            {
                Console.AppendSystem("未检测到可用串口，请接入 USB 转串口设备后点击刷新。", isError: true);
                return;
            }

            if (!int.TryParse(CmbBaud.Text?.Trim(), out int baud) || baud <= 0) baud = 115200;
            Enum.TryParse((CmbParity.SelectedItem as ComboBoxItem)?.Content?.ToString(), out Parity parity);
            int.TryParse((CmbDataBits.SelectedItem as ComboBoxItem)?.Content?.ToString(), out int dataBits);
            Enum.TryParse((CmbStopBits.SelectedItem as ComboBoxItem)?.Content?.ToString(), out StopBits stopBits);

            try
            {
                _channel.Open(new SerialChannelSettings
                {
                    PortName = selected.PortName,
                    BaudRate = baud,
                    Parity = parity,
                    DataBits = dataBits > 0 ? dataBits : 8,
                    StopBits = stopBits == StopBits.None ? StopBits.One : stopBits,
                    DtrEnable = ChkDtr.IsChecked == true,
                    RtsEnable = ChkRts.IsChecked == true,
                    AutoReconnectOnUnplug = ChkAutoReconnect.IsChecked == true
                });
            }
            catch (Exception ex)
            {
                Console.AppendSystem($"打开串口失败: {ex.Message}", isError: true);
            }
        }

        private async Task SendCurrentPayloadAsync()
        {
            if (!_channel.IsOpen)
            {
                Console.AppendSystem("串口尚未打开，无法发送。", isError: true);
                return;
            }

            var text = TxtSend.Text ?? string.Empty;
            if (string.IsNullOrEmpty(text)) return;

            byte[] bytes;
            try
            {
                bytes = ChkHexSend.IsChecked == true
                    ? HexUtility.ParseHex(text)
                    : Encoding.UTF8.GetBytes(text);
            }
            catch (Exception ex)
            {
                Console.AppendSystem($"发送数据格式错误: {ex.Message}", isError: true);
                return;
            }

            if (CmbSuffix.SelectedIndex == 1)
            {
                bytes = bytes.Concat(new byte[] { 0x0D, 0x0A }).ToArray();
            }
            else if (CmbSuffix.SelectedIndex == 2)
            {
                bytes = HexUtility.AppendModbusCrc16(bytes);
            }

            if (await _channel.SendAsync(bytes))
            {
                Console.AppendFrame(PacketDirection.Tx, bytes, _channel.ActivePortName);
                if (ChkClearAfterSend.IsChecked == true) TxtSend.Clear();
            }
        }

        private void OnHexSendChanged(object sender, RoutedEventArgs e)
        {
            if (!_uiReady || TxtSend == null || string.IsNullOrEmpty(TxtSend.Text)) return;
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

        private async void OnSendFileClick(object sender, RoutedEventArgs e)
        {
            if (!_channel.IsOpen)
            {
                Console.AppendSystem("请先打开串口再发送文件。", isError: true);
                return;
            }

            var dlg = new OpenFileDialog { Title = "选择要发送到串口的数据文件" };
            if (dlg.ShowDialog() != true) return;

            try
            {
                var bytes = File.ReadAllBytes(dlg.FileName);
                if (await _channel.SendAsync(bytes))
                {
                    Console.AppendFrame(PacketDirection.Tx, bytes, $"文件:{Path.GetFileName(dlg.FileName)}");
                }
            }
            catch (Exception ex)
            {
                Console.AppendSystem($"文件发送失败: {ex.Message}", isError: true);
            }
        }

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

        private void SetPortInputsEnabled(bool enabled)
        {
            CmbPort.IsEnabled = enabled;
            BtnRefreshPorts.IsEnabled = enabled;
            CmbBaud.IsEnabled = enabled;
            CmbParity.IsEnabled = enabled;
            CmbDataBits.IsEnabled = enabled;
            CmbStopBits.IsEnabled = enabled;
        }

        public void OnActivated() { }
        public void OnDeactivated() { }

        public bool CanClose(out string reason)
        {
            if (_channel.IsOpen ||
                _channel.Resilience.State == ResilienceState.Connecting ||
                _channel.Resilience.State == ResilienceState.Reconnecting)
            {
                reason = $"串口「{_channel.ActivePortName}」当前处于打开或重连状态。\n\n关闭窗口将立即断开串口并释放端口，是否确认关闭？";
                return false;
            }
            reason = null;
            return true;
        }

        private void OnRefreshPortsClick(object sender, RoutedEventArgs e) => RefreshPorts();
        private void OnClearInputClick(object sender, RoutedEventArgs e) => TxtSend.Clear();
    }
}
