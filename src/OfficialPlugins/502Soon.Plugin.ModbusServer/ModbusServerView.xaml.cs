using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Sy.Communication.Core;
using Sy.Communication.ModBus;
using Soon502.Harness.Abstractions;
using Soon502.UI.Kit.Controls;

namespace Soon502.Plugin.ModbusServer
{
    public sealed class ModbusServerWindowDescriptor : IWindowDescriptor
    {
        public string TypeId => "502soon.window.modbus-server";
        public string Title => "Modbus 从站";
        public string Category => "modbus";
        public string IconGlyph => "server";
        public int Order => 50;
        public bool AllowMultipleInstances => true;
        public WindowSizeHint DefaultSize => new WindowSizeHint { Width = 980, Height = 680, MinWidth = 720, MinHeight = 480 };

        public object CreateView(IHarnessContext windowScope, WindowOpenRequest request) => new ModbusServerView(windowScope);
    }

    public sealed class ModbusServerPlugin : IHarnessPlugin
    {
        public PluginMetadata Metadata { get; } = new PluginMetadata
        {
            Id = "502soon.plugin.modbus-server",
            Name = "Modbus 从站",
            Version = "1.0.2",
            ContractApiVersion = "1.0",
            Category = "modbus",
            IconGlyph = "server",
            Description = "基于 Sy.Communication 的 Modbus TCP/RTU 从站仿真服务器"
        };

        public IReadOnlyList<string> Inject => new[] { ServiceKeys.Workbench };

        public void Apply(IHarnessContext ctx)
        {
            var wb = ctx.Get<IWorkbenchService>(ServiceKeys.Workbench);
            var reg = wb.RegisterWindow(new ModbusServerWindowDescriptor());
            ctx.Effect(() => reg.Dispose(), "UnregisterModbusServerWindow");
        }
    }

    public sealed class RegisterRow
    {
        private static readonly Brush ActiveBrush = new SolidColorBrush(Color.FromRgb(217, 119, 87));
        private static readonly Brush ZeroBrush = new SolidColorBrush(Color.FromRgb(148, 163, 184));

        public int Address { get; set; }
        public string ProtocolAddress { get; set; }
        public string SignedValue { get; set; }
        public string UnsignedValue { get; set; }
        public string HexValue { get; set; }
        public string BinaryValue { get; set; }
        public bool IsNonZero { get; set; }
        public Brush ValueBrush => IsNonZero ? ActiveBrush : ZeroBrush;
        public FontWeight ValueWeight => IsNonZero ? FontWeights.SemiBold : FontWeights.Normal;
    }

    public partial class ModbusServerView : UserControl, IWindowLifecycleAware
    {
        private readonly IPaneController _pane;
        private readonly ObservableCollection<RegisterRow> _rows = new ObservableCollection<RegisterRow>();
        private readonly DispatcherTimer _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        private readonly DispatcherTimer _simTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        private ModbusTcpServer _server;
        private int _simTick;

        public void OnActivated() { }
        public void OnDeactivated() { }

        public bool CanClose(out string reason)
        {
            if (_server != null)
            {
                reason = "Modbus 从站服务当前正在监听中。\n\n关闭窗口将立即停止服务并释放监听端口，是否确认关闭？";
                return false;
            }
            reason = null;
            return true;
        }

        public ModbusServerView(IHarnessContext scope)
        {
            InitializeComponent();
            _pane = scope.GetPaneController();
            RegisterGrid.ItemsSource = _rows;

            _refreshTimer.Tick += (s, e) => RefreshRegisterView();
            _simTimer.Tick += OnSimTick;

            scope.Effect(() => _simTimer.Stop(), "StopModbusSimTimer");
            scope.Effect(() => _refreshTimer.Stop(), "StopModbusRefreshTimer");
            scope.Effect(() => StopServerInternal(), "StopModbusTcpServer");
            scope.Effect(() => Console.Dispose(), "DisposeModbusServerConsole");

            RefreshRegisterView();
        }

        private void OnStartStopClick(object sender, RoutedEventArgs e)
        {
            if (_server != null)
            {
                StopServerInternal();
                return;
            }

            if (!int.TryParse(TxtPort.Text?.Trim(), out int port) || port <= 0 || port > 65535)
            {
                Console.AppendSystem("请输入有效端口 (1-65535)。", isError: true);
                return;
            }
            if (!byte.TryParse(TxtStation.Text?.Trim(), out byte station)) station = 1;

            try
            {
                var srv = new ModbusTcpServer
                {
                    Station = station,
                    StationCheck = ChkStationCheck.IsChecked == true,
                    UseModbusRtuOverTcp = ChkRtuOverTcp.IsChecked == true,
                    DataFormat = ParseDataFormat()
                };

                srv.OnDataReceived += (senderObj, source, data) =>
                {
                    if (data != null && data.Length > 0)
                        Console.AppendFrame(PacketDirection.Rx, data, source?.ToString());
                };
                srv.OnDataSend += (senderObj, data) =>
                {
                    if (data != null && data.Length > 0)
                        Console.AppendFrame(PacketDirection.Tx, data, "Slave");
                };

                srv.ServerStart(port);
                _server = srv;

                BtnStartStop.Content = "停止服务";
                BtnStartStop.SetResourceReference(StyleProperty, "Soon502.Style.Button.Danger");
                SetServerConfigEnabled(false);
                ServerStatusPill.Status = PaneHealthStatus.Connected;
                ServerStatusPill.Text = $"运行中 · :{port} · 站{station}";
                _pane?.SetStatus(PaneHealthStatus.Connected, $"Modbus Server :{port}");
                _pane?.SetSubtitle($":{port} (站{station})");

                Console.AppendSystem($"Modbus 服务器已启动：端口 {port}，站号 {station}");
                _refreshTimer.Start();
                RefreshRegisterView();
            }
            catch (Exception ex)
            {
                Console.AppendSystem($"启动 Modbus 服务器失败: {ex.Message}", isError: true);
                StopServerInternal();
            }
        }

        private void StopServerInternal()
        {
            _refreshTimer.Stop();
            _simTimer.Stop();
            var srv = _server;
            _server = null;
            if (srv != null)
            {
                try { srv.ServerClose(); } catch { }
                try { srv.Dispose(); } catch { }
            }

            Dispatcher.BeginInvoke(new Action(() =>
            {
                ChkSimulate.IsChecked = false;
                BtnStartStop.Content = "启动服务";
                BtnStartStop.SetResourceReference(StyleProperty, "Soon502.Style.Button.Primary");
                SetServerConfigEnabled(true);
                ServerStatusPill.Status = PaneHealthStatus.Idle;
                ServerStatusPill.Text = "未启动";
                _pane?.SetStatus(PaneHealthStatus.Idle, "Modbus Server 已停止");
                _pane?.SetSubtitle(string.Empty);
            }));
        }

        private void SetServerConfigEnabled(bool enabled)
        {
            TxtPort.IsEnabled = enabled;
            TxtStation.IsEnabled = enabled;
            CmbDataFormat.IsEnabled = enabled;
            ChkRtuOverTcp.IsEnabled = enabled;
            ChkStationCheck.IsEnabled = enabled;
        }

        private void RefreshRegisterView()
        {
            if (TxtStartAddr == null || TxtCount == null || CmbArea == null) return;
            if (!int.TryParse(TxtStartAddr.Text?.Trim(), out int start) || start < 0) start = 0;
            if (!int.TryParse(TxtCount.Text?.Trim(), out int count) || count <= 0) count = 32;
            count = Math.Min(count, 200);

            string area = (CmbArea.SelectedItem as ComboBoxItem)?.Tag as string ?? "holding";
            var srv = _server;
            _rows.Clear();

            if (srv == null)
            {
                bool isBit = area == "coil" || area == "discrete";
                string pfx = area == "coil" ? "0x" : (area == "discrete" ? "1x" : (area == "input" ? "3x" : "4x"));
                for (int i = 0; i < count; i++)
                {
                    int addr = start + i;
                    _rows.Add(new RegisterRow
                    {
                        Address = addr,
                        ProtocolAddress = $"{pfx}{addr:D4}",
                        SignedValue = isBit ? "FALSE (0)" : "0",
                        UnsignedValue = "0",
                        HexValue = isBit ? "0x00" : "0x0000",
                        BinaryValue = isBit ? "0" : "0000000000000000"
                    });
                }
                return;
            }

            try
            {
                if (area == "coil" || area == "discrete")
                {
                    string prefix = area == "discrete" ? "x=2;" : string.Empty;
                    for (int i = 0; i < count; i++)
                    {
                        int addr = start + i;
                        var res = srv.ReadBool($"{prefix}{addr}");
                        bool val = res.IsSuccess && res.Content;
                        _rows.Add(new RegisterRow
                        {
                            Address = addr,
                            ProtocolAddress = $"{(area == "coil" ? "0x" : "1x")}{addr:D4}",
                            SignedValue = val ? "TRUE (1)" : "FALSE (0)",
                            UnsignedValue = val ? "1" : "0",
                            HexValue = val ? "0x01" : "0x00",
                            BinaryValue = val ? "1" : "0",
                            IsNonZero = val
                        });
                    }
                }
                else
                {
                    string prefix = area == "input" ? "x=4;" : string.Empty;
                    var res = srv.ReadInt16($"{prefix}{start}", (ushort)count);
                    if (res.IsSuccess && res.Content != null)
                    {
                        for (int i = 0; i < res.Content.Length; i++)
                        {
                            int addr = start + i;
                            short s = res.Content[i];
                            ushort u = unchecked((ushort)s);
                            _rows.Add(new RegisterRow
                            {
                                Address = addr,
                                ProtocolAddress = $"{(area == "holding" ? "4x" : "3x")}{addr:D4}",
                                SignedValue = s.ToString(),
                                UnsignedValue = u.ToString(),
                                HexValue = $"0x{u:X4}",
                                BinaryValue = Convert.ToString(u, 2).PadLeft(16, '0'),
                                IsNonZero = u != 0
                            });
                        }
                    }
                }

                ServerStatusPill.Text = $"运行中 · 在线 {srv.OnlineCount}";
            }
            catch (Exception ex)
            {
                Console.AppendSystem($"刷新寄存器视图异常: {ex.Message}", isError: true);
            }
        }

        private void OnWriteSingleClick(object sender, RoutedEventArgs e)
        {
            var srv = _server;
            if (srv == null) { Console.AppendSystem("请先启动 Modbus 服务器。", isError: true); return; }

            var addrText = TxtWriteAddr.Text?.Trim();
            var valText = TxtWriteVal.Text?.Trim();
            string area = (CmbArea.SelectedItem as ComboBoxItem)?.Tag as string ?? "holding";

            try
            {
                if (area == "coil" || area == "discrete")
                {
                    bool bv = valText == "1" || string.Equals(valText, "true", StringComparison.OrdinalIgnoreCase);
                    string fullAddr = area == "discrete" ? $"x=2;{addrText}" : addrText;
                    var r = srv.Write(fullAddr, bv);
                    Console.AppendSystem(r.IsSuccess ? $"已写入 {fullAddr} = {bv}" : $"写入失败: {r.Message}", !r.IsSuccess);
                }
                else
                {
                    short sv = short.Parse(valText);
                    string fullAddr = area == "input" ? $"x=4;{addrText}" : addrText;
                    var r = srv.Write(fullAddr, sv);
                    Console.AppendSystem(r.IsSuccess ? $"已写入 {fullAddr} = {sv}" : $"写入失败: {r.Message}", !r.IsSuccess);
                }
                RefreshRegisterView();
            }
            catch (Exception ex)
            {
                Console.AppendSystem($"写入失败: {ex.Message}", isError: true);
            }
        }

        private void OnSimTick(object sender, EventArgs e)
        {
            var srv = _server;
            if (srv == null) return;
            _simTick++;
            try
            {
                srv.Write("0", (short)(_simTick % 10000));
                srv.Write("1", (short)(Math.Sin(_simTick * 0.25) * 1000));
                srv.Write("2", (float)(20.0 + Math.Cos(_simTick * 0.2) * 5.0));
                srv.Write("4", (short)((_simTick * 7) % 500));
            }
            catch { }
        }

        private void OnSimToggle(object sender, RoutedEventArgs e)
        {
            if (ChkSimulate.IsChecked == true && _server != null) _simTimer.Start();
            else _simTimer.Stop();
        }

        private void OnGridDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (RegisterGrid.SelectedItem is RegisterRow row)
            {
                TxtWriteAddr.Text = row.Address.ToString();
                TxtWriteVal.Text = row.UnsignedValue;
                TxtWriteVal.Focus();
                TxtWriteVal.SelectAll();
            }
        }

        private Sy.Communication.Core.DataFormat ParseDataFormat()
        {
            var text = (CmbDataFormat.SelectedItem as ComboBoxItem)?.Content?.ToString();
            return Enum.TryParse(text, out Sy.Communication.Core.DataFormat fmt) ? fmt : Sy.Communication.Core.DataFormat.CDAB;
        }

        private void OnAreaChanged(object sender, SelectionChangedEventArgs e) => RefreshRegisterView();
        private void OnRefreshGridClick(object sender, RoutedEventArgs e) => RefreshRegisterView();
    }
}
