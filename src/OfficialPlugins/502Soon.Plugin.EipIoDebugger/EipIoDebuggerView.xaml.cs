using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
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
using Soon502.Harness.Core.Resilience;

namespace Soon502.Plugin.EipIoDebugger
{
    public sealed class EipIoWindowDescriptor : IWindowDescriptor
    {
        public string TypeId => "502soon.window.eip-io";
        public string Title => "EtherNet/IP I/O 调试";
        public string Category => "network";
        public string IconGlyph => "layers";
        public int Order => 45;
        public bool AllowMultipleInstances => true;
        public WindowSizeHint DefaultSize => new WindowSizeHint { Width = 1040, Height = 700, MinWidth = 760, MinHeight = 520 };

        public object CreateView(IHarnessContext windowScope, WindowOpenRequest request) => new EipIoDebuggerView(windowScope, request);
    }

    public sealed class EipIoDebuggerPlugin : IHarnessPlugin
    {
        public PluginMetadata Metadata { get; } = new PluginMetadata
        {
            Id = "502soon.plugin.eip-io",
            Name = "EtherNet/IP I/O 调试",
            Version = "1.0.0",
            ContractApiVersion = "1.1",
            MinHostVersion = "1.1.0",
            Category = "network",
            IconGlyph = "layers",
            Description = "ODVA EtherNet/IP Class 1 隐式循环 I/O、显式 CIP 对象读写与 EDS 导入调试工具"
        };

        public IReadOnlyList<string> Inject => new[] { ServiceKeys.Workbench, ServiceKeys.NetworkInterfaces };

        public void Apply(IHarnessContext ctx)
        {
            var wb = ctx.Get<IWorkbenchService>(ServiceKeys.Workbench);
            var winReg = wb.RegisterWindow(new EipIoWindowDescriptor());
            ctx.Effect(() => winReg.Dispose(), "UnregisterEipIoWindow");

            var actReg = wb.RegisterContextAction(new ContextActionContribution
            {
                ActionId = "eip-io.open-debugger",
                TargetGroup = "device.endpoint",
                Title = "用 EtherNet/IP I/O 调试此器件",
                IconGlyph = "layers",
                Order = 15,
                Execute = payload =>
                {
                    var req = new WindowOpenRequest
                    {
                        WindowTypeId = "502soon.window.eip-io",
                        ForceNewInstance = true
                    };
                    if (payload != null)
                        foreach (var kv in payload) req.Parameters[kv.Key] = kv.Value;
                    wb.OpenWindow(req);
                }
            });
            ctx.Effect(() => actReg.Dispose(), "UnregisterEipIoContextAction");
        }
    }

    public partial class EipIoDebuggerView : UserControl, IWindowLifecycleAware
    {
        private const int MaxVisualBytes = 32;
        private static readonly Brush BitOffBg = new SolidColorBrush(Color.FromArgb(24, 148, 163, 184));
        private static readonly Brush BitOffBorder = new SolidColorBrush(Color.FromArgb(72, 148, 163, 184));
        private static readonly Brush BitOffFg = new SolidColorBrush(Color.FromRgb(120, 128, 140));
        private static readonly Brush DoOnBg = new SolidColorBrush(Color.FromRgb(217, 119, 87));
        private static readonly Brush DoOnBorder = new SolidColorBrush(Color.FromRgb(194, 98, 68));
        private static readonly Brush DiOnBg = new SolidColorBrush(Color.FromRgb(16, 185, 129));
        private static readonly Brush DiOnBorder = new SolidColorBrush(Color.FromRgb(5, 150, 105));

        private readonly INetworkInterfaceService _nicService;
        private readonly IPaneController _pane;
        private readonly DispatcherTimer _uiRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };

        private EipClass1ScannerSession _ioSession;
        private byte[] _outBuffer = new byte[4];
        private byte[] _inBuffer = new byte[4];
        private readonly List<Button[]> _doBitButtons = new List<Button[]>();
        private readonly List<TextBlock> _doRowValues = new List<TextBlock>();
        private readonly List<Border[]> _diBitLeds = new List<Border[]>();
        private readonly List<TextBlock> _diRowValues = new List<TextBlock>();
        private volatile bool _isStarting;
        private volatile bool _disposed;
        private bool _uiReady;
        private bool _ipUserEdited;
        private bool _updatingIp;
        private volatile bool _inputDirty;

        public void OnActivated() { }
        public void OnDeactivated() { }

        public bool CanClose(out string reason)
        {
            if (_isStarting || (_ioSession != null && _ioSession.IsRunning))
            {
                reason = "当前 EtherNet/IP Class 1 I/O 扫描连接正在运行。\n\n关闭窗口将发送 ForwardClose 并释放 UDP 2222 端口，器件输出将进入安全态，是否确认关闭？";
                return false;
            }
            reason = null;
            return true;
        }

        public EipIoDebuggerView(IHarnessContext scope, WindowOpenRequest request)
        {
            InitializeComponent();
            _nicService = scope.Get<INetworkInterfaceService>(ServiceKeys.NetworkInterfaces);
            _pane = scope.GetPaneController();
            Console.IsHexDisplay = false;

            NicSelector.Bind(_nicService, includeAnyOption: true, includeLoopback: true, scope: scope);

            var initIp = request?.GetParam<string>("ip");
            if (!string.IsNullOrWhiteSpace(initIp))
            {
                SetDeviceIpProgrammatically(initIp);
                _ipUserEdited = true;
            }
            var initLocal = request?.GetParam<string>("localIp");
            if (!string.IsNullOrWhiteSpace(initLocal)) NicSelector.SelectByIp(initLocal);

            NicSelector.SelectedNicChanged += nic => SyncDeviceIpToNic(nic);
            SyncDeviceIpToNic(NicSelector.SelectedNic);

            RebuildBitMatrices(4, 4);

            _uiRefreshTimer.Tick += OnUiRefreshTick;
            _uiRefreshTimer.Start();

            scope.Effect(() => _uiRefreshTimer.Stop(), "StopEipIoUiTimer");
            scope.Effect(() => { _disposed = true; StopIoInternal(); }, "StopEipIoScanner");
            scope.Effect(() => Console.Dispose(), "DisposeEipIoConsole");

            _uiReady = true;
        }

        private void OnDeviceIpTextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_uiReady || _updatingIp) return;
            _ipUserEdited = true;
        }

        private void SyncDeviceIpToNic(NicInfo nic)
        {
            if (_ipUserEdited || TxtDeviceIp == null) return;
            string target = null;
            if (nic != null && IPAddress.TryParse(nic.IpAddress, out var ip) && !IPAddress.Any.Equals(ip))
                target = nic.IpAddress;
            else
                target = _nicService?.GetActiveIpv4Interfaces(includeLoopback: false)?.FirstOrDefault()?.IpAddress ?? "127.0.0.1";
            SetDeviceIpProgrammatically(target);
        }

        private void SetDeviceIpProgrammatically(string ipText)
        {
            _updatingIp = true;
            try { TxtDeviceIp.Text = ipText; }
            finally { _updatingIp = false; }
        }

        private void OnIoByteCountChanged(object sender, TextChangedEventArgs e)
        {
            if (!_uiReady || (_ioSession != null && _ioSession.IsRunning)) return;
            if (int.TryParse(TxtOutBytes.Text?.Trim(), out int ob) && int.TryParse(TxtInBytes.Text?.Trim(), out int ib))
            {
                ob = Math.Max(0, Math.Min(500, ob));
                ib = Math.Max(0, Math.Min(500, ib));
                RebuildBitMatrices(ob, ib);
            }
        }

        private void RebuildBitMatrices(int outLen, int inLen)
        {
            var newOut = new byte[outLen];
            if (_outBuffer != null && _outBuffer.Length > 0 && outLen > 0)
                Buffer.BlockCopy(_outBuffer, 0, newOut, 0, Math.Min(_outBuffer.Length, outLen));
            _outBuffer = newOut;
            _inBuffer = new byte[inLen];

            OutputMatrixPanel.Children.Clear();
            _doBitButtons.Clear();
            _doRowValues.Clear();

            int showOut = Math.Min(outLen, MaxVisualBytes);
            for (int b = 0; b < showOut; b++)
            {
                var row = BuildByteRow(b, isOutput: true, out var buttons, out _, out var valTxt);
                OutputMatrixPanel.Children.Add(row);
                _doBitButtons.Add(buttons);
                _doRowValues.Add(valTxt);
            }
            if (outLen > MaxVisualBytes)
            {
                OutputMatrixPanel.Children.Add(new TextBlock
                {
                    Text = $"共 {outLen} 字节（前 {MaxVisualBytes} 字节按位可视化，完整数据请使用下方 HEX 框）",
                    FontSize = 11.5,
                    Margin = new Thickness(0, 6, 0, 0),
                    Foreground = TryFindResource("Soon502.Brush.TextMuted") as Brush ?? Brushes.Gray
                });
            }

            InputMatrixPanel.Children.Clear();
            _diBitLeds.Clear();
            _diRowValues.Clear();

            int showIn = Math.Min(inLen, MaxVisualBytes);
            for (int b = 0; b < showIn; b++)
            {
                var row = BuildByteRow(b, isOutput: false, out _, out var leds, out var valTxt);
                InputMatrixPanel.Children.Add(row);
                _diBitLeds.Add(leds);
                _diRowValues.Add(valTxt);
            }
            if (inLen > MaxVisualBytes)
            {
                InputMatrixPanel.Children.Add(new TextBlock
                {
                    Text = $"共 {inLen} 字节（前 {MaxVisualBytes} 字节按位可视化，完整数据见下方 HEX 框）",
                    FontSize = 11.5,
                    Margin = new Thickness(0, 6, 0, 0),
                    Foreground = TryFindResource("Soon502.Brush.TextMuted") as Brush ?? Brushes.Gray
                });
            }

            RefreshOutputMatrixVisuals();
            RefreshInputMatrixVisuals();
        }

        private Grid BuildByteRow(int byteIndex, bool isOutput, out Button[] doButtons, out Border[] diLeds, out TextBlock valueText)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 5) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });

            var lbl = new TextBlock
            {
                Text = $"B{byteIndex:D2}",
                FontFamily = TryFindResource("Soon502.Font.Mono") as FontFamily ?? new FontFamily("Consolas"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = TryFindResource("Soon502.Brush.TextSecondary") as Brush ?? Brushes.Gray,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(lbl, 0);
            grid.Children.Add(lbl);

            var bitsPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            doButtons = isOutput ? new Button[8] : null;
            diLeds = isOutput ? null : new Border[8];

            for (int bit = 7; bit >= 0; bit--)
            {
                int capturedByte = byteIndex;
                int capturedBit = bit;
                if (isOutput)
                {
                    var btn = new Button
                    {
                        Content = bit.ToString(),
                        Width = 26,
                        Height = 24,
                        Margin = new Thickness(0, 0, 4, 0),
                        Padding = new Thickness(0),
                        FontFamily = TryFindResource("Soon502.Font.Mono") as FontFamily ?? new FontFamily("Consolas"),
                        FontSize = 11.5,
                        FontWeight = FontWeights.SemiBold,
                        Cursor = System.Windows.Input.Cursors.Hand,
                        ToolTip = $"Byte {byteIndex} · Bit {bit}（点击切换 0/1）",
                        Background = BitOffBg,
                        BorderBrush = BitOffBorder,
                        BorderThickness = new Thickness(1),
                        Foreground = BitOffFg
                    };
                    btn.Click += (s, e) => ToggleOutputBit(capturedByte, capturedBit);
                    doButtons[bit] = btn;
                    bitsPanel.Children.Add(btn);
                }
                else
                {
                    var led = new Border
                    {
                        Width = 26,
                        Height = 24,
                        CornerRadius = new CornerRadius(5),
                        Margin = new Thickness(0, 0, 4, 0),
                        Background = BitOffBg,
                        BorderBrush = BitOffBorder,
                        BorderThickness = new Thickness(1),
                        ToolTip = $"Byte {byteIndex} · Bit {bit}",
                        Child = new TextBlock
                        {
                            Text = bit.ToString(),
                            FontFamily = TryFindResource("Soon502.Font.Mono") as FontFamily ?? new FontFamily("Consolas"),
                            FontSize = 11.5,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = BitOffFg,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center
                        }
                    };
                    diLeds[bit] = led;
                    bitsPanel.Children.Add(led);
                }
            }
            Grid.SetColumn(bitsPanel, 1);
            grid.Children.Add(bitsPanel);

            valueText = new TextBlock
            {
                Text = "0x00 (0)",
                FontFamily = TryFindResource("Soon502.Font.Mono") as FontFamily ?? new FontFamily("Consolas"),
                FontSize = 11.5,
                Foreground = TryFindResource("Soon502.Brush.TextMuted") as Brush ?? Brushes.Gray,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            Grid.SetColumn(valueText, 2);
            grid.Children.Add(valueText);

            return grid;
        }

        private void ToggleOutputBit(int byteIdx, int bitIdx)
        {
            if (byteIdx < 0 || byteIdx >= _outBuffer.Length) return;
            bool next = ((_outBuffer[byteIdx] >> bitIdx) & 1) == 0;
            if (next) _outBuffer[byteIdx] |= (byte)(1 << bitIdx);
            else _outBuffer[byteIdx] &= (byte)~(1 << bitIdx);

            _ioSession?.SetOutputBit(byteIdx, bitIdx, next);
            RefreshOutputMatrixVisuals();
        }

        private void RefreshOutputMatrixVisuals()
        {
            for (int b = 0; b < _doBitButtons.Count && b < _outBuffer.Length; b++)
            {
                byte val = _outBuffer[b];
                for (int bit = 0; bit < 8; bit++)
                {
                    bool on = ((val >> bit) & 1) != 0;
                    var btn = _doBitButtons[b][bit];
                    btn.Background = on ? DoOnBg : BitOffBg;
                    btn.BorderBrush = on ? DoOnBorder : BitOffBorder;
                    btn.Foreground = on ? Brushes.White : BitOffFg;
                }
                _doRowValues[b].Text = $"0x{val:X2} ({val})";
            }
            TxtOutputHex.Text = HexUtility.ToHexString(_outBuffer);
        }

        private void RefreshInputMatrixVisuals()
        {
            for (int b = 0; b < _diBitLeds.Count && b < _inBuffer.Length; b++)
            {
                byte val = _inBuffer[b];
                for (int bit = 0; bit < 8; bit++)
                {
                    bool on = ((val >> bit) & 1) != 0;
                    var led = _diBitLeds[b][bit];
                    led.Background = on ? DiOnBg : BitOffBg;
                    led.BorderBrush = on ? DiOnBorder : BitOffBorder;
                    if (led.Child is TextBlock tb) tb.Foreground = on ? Brushes.White : BitOffFg;
                }
                _diRowValues[b].Text = $"0x{val:X2} ({val})";
            }
            TxtInputHex.Text = HexUtility.ToHexString(_inBuffer);
        }

        private void OnUiRefreshTick(object sender, EventArgs e)
        {
            if (_ioSession != null && _ioSession.IsRunning)
            {
                TxtIoStats.Text = $"TX: {_ioSession.TxCount:N0}  ·  RX: {_ioSession.RxCount:N0}";
            }
            if (_inputDirty)
            {
                _inputDirty = false;
                RefreshInputMatrixVisuals();
            }
        }

        private async void OnStartStopIoClick(object sender, RoutedEventArgs e)
        {
            if (_ioSession != null && _ioSession.IsRunning)
            {
                StopIoInternal();
                return;
            }

            string ip = TxtDeviceIp.Text?.Trim();
            if (!IPAddress.TryParse(ip, out _))
            {
                Console.AppendSystem("请输入有效的目标设备 IP 地址。", isError: true);
                return;
            }
            if (!int.TryParse(TxtPort.Text?.Trim(), out int port) || port <= 0 || port > 65535) port = 44818;
            if (!ushort.TryParse(TxtOutInst.Text?.Trim(), out ushort outInst)) outInst = 100;
            if (!int.TryParse(TxtOutBytes.Text?.Trim(), out int outBytes) || outBytes < 0) outBytes = 4;
            if (!ushort.TryParse(TxtInInst.Text?.Trim(), out ushort inInst)) inInst = 101;
            if (!int.TryParse(TxtInBytes.Text?.Trim(), out int inBytes) || inBytes < 0) inBytes = 4;
            if (!ushort.TryParse(TxtCfgInst.Text?.Trim(), out ushort cfgInst)) cfgInst = 0;
            if (!int.TryParse(TxtRpiMs.Text?.Trim(), out int rpiMs) || rpiMs < 5) rpiMs = 50;

            RebuildBitMatrices(outBytes, inBytes);

            var cfg = new Class1IoConfig
            {
                DeviceIp = ip,
                TcpPort = port,
                LocalBindIp = NicSelector.SelectedNic?.IpAddress ?? "0.0.0.0",
                ConfigInstance = cfgInst,
                OutputInstance = outInst,
                OutputBytes = outBytes,
                InputInstance = inInst,
                InputBytes = inBytes,
                RpiMs = rpiMs,
                IncludeO2TRunIdleHeader = ChkO2THeader.IsChecked == true
            };

            _isStarting = true;
            BtnStartStopIo.IsEnabled = false;
            ConnStatusPill.Status = PaneHealthStatus.Reconnecting;
            ConnStatusPill.Text = "建链中...";
            _pane?.SetStatus(PaneHealthStatus.Reconnecting, $"正在建立 ForwardOpen → {ip}...");

            var session = new EipClass1ScannerSession(cfg) { RunMode = ChkRunEnable.IsChecked == true };
            session.SetOutputBuffer(_outBuffer);
            session.StatusLog += (msg, err) => Dispatcher.BeginInvoke(new Action(() => Console.AppendSystem(msg, err)));
            session.HealthChanged += (ok, label) => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_ioSession != session) return;
                ConnStatusPill.Status = ok ? PaneHealthStatus.Connected : PaneHealthStatus.Warning;
                ConnStatusPill.Text = label;
                _pane?.SetStatus(ok ? PaneHealthStatus.Connected : PaneHealthStatus.Warning, label);
            }));
            session.InputDataUpdated += data =>
            {
                if (data == null) return;
                var copy = new byte[_inBuffer.Length];
                Buffer.BlockCopy(data, 0, copy, 0, Math.Min(data.Length, copy.Length));
                _inBuffer = copy;
                _inputDirty = true;
            };

            try
            {
                await Task.Run(() => session.StartAsync(CancellationToken.None));
                if (_disposed)
                {
                    session.Dispose();
                    return;
                }
                _ioSession = session;
                SetIoInputsLocked(true);
                BtnStartStopIo.Content = "断开 I/O";
                BtnStartStopIo.SetResourceReference(StyleProperty, "Soon502.Style.Button.Danger");
                _pane?.SetSubtitle($"{ip} · Out:{outInst}/In:{inInst}");
            }
            catch (Exception ex)
            {
                session.Dispose();
                ConnStatusPill.Status = PaneHealthStatus.Idle;
                ConnStatusPill.Text = "未连接";
                _pane?.SetStatus(PaneHealthStatus.Idle, "建链失败");
                Console.AppendSystem($"Class 1 I/O 启动失败: {ex.Message}", isError: true);
            }
            finally
            {
                _isStarting = false;
                BtnStartStopIo.IsEnabled = true;
            }
        }

        private void StopIoInternal()
        {
            _isStarting = false;
            var s = _ioSession;
            _ioSession = null;
            if (s != null)
            {
                try { s.Dispose(); } catch { }
            }

            Dispatcher.BeginInvoke(new Action(() =>
            {
                SetIoInputsLocked(false);
                BtnStartStopIo.Content = "建立 I/O 连接";
                BtnStartStopIo.SetResourceReference(StyleProperty, "Soon502.Style.Button.Primary");
                ConnStatusPill.Status = PaneHealthStatus.Idle;
                ConnStatusPill.Text = "已断开";
                _pane?.SetStatus(PaneHealthStatus.Idle, "已断开");
                _pane?.SetSubtitle(string.Empty);
                Console.AppendSystem("Class 1 I/O 连接已关闭并释放 UDP 2222 端口。");
            }));
        }

        private void SetIoInputsLocked(bool locked)
        {
            NicSelector.IsEnabled = !locked;
            TxtDeviceIp.IsEnabled = !locked;
            TxtPort.IsEnabled = !locked;
            TxtOutInst.IsEnabled = !locked;
            TxtOutBytes.IsEnabled = !locked;
            TxtInInst.IsEnabled = !locked;
            TxtInBytes.IsEnabled = !locked;
            TxtCfgInst.IsEnabled = !locked;
            TxtRpiMs.IsEnabled = !locked;
            ChkO2THeader.IsEnabled = !locked;
        }

        private void OnRunEnableChanged(object sender, RoutedEventArgs e)
        {
            if (_ioSession != null)
            {
                bool run = ChkRunEnable.IsChecked == true;
                _ioSession.RunMode = run;
                Console.AppendSystem(run ? "输出模式切换为 RUN (0x00000001)" : "输出模式切换为 IDLE (0x00000000 · 安全态)");
            }
        }

        private void OnAllOutZeroClick(object sender, RoutedEventArgs e)
        {
            Array.Clear(_outBuffer, 0, _outBuffer.Length);
            _ioSession?.SetOutputBuffer(_outBuffer);
            RefreshOutputMatrixVisuals();
        }

        private void OnAllOutOneClick(object sender, RoutedEventArgs e)
        {
            for (int i = 0; i < _outBuffer.Length; i++) _outBuffer[i] = 0xFF;
            _ioSession?.SetOutputBuffer(_outBuffer);
            RefreshOutputMatrixVisuals();
        }

        private void OnApplyOutputHexClick(object sender, RoutedEventArgs e)
        {
            try
            {
                var parsed = HexUtility.ParseHex(TxtOutputHex.Text);
                Array.Clear(_outBuffer, 0, _outBuffer.Length);
                Buffer.BlockCopy(parsed, 0, _outBuffer, 0, Math.Min(parsed.Length, _outBuffer.Length));
                _ioSession?.SetOutputBuffer(_outBuffer);
                RefreshOutputMatrixVisuals();
            }
            catch (Exception ex)
            {
                Console.AppendSystem($"HEX 解析失败: {ex.Message}", isError: true);
            }
        }

        private void OnImportEdsClick(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "选择 EtherNet/IP 器件 EDS 描述文件",
                Filter = "EDS 文件 (*.eds)|*.eds|所有文件 (*.*)|*.*"
            };
            if (dlg.ShowDialog() != true) return;

            try
            {
                var doc = EdsFileParser.ParseFile(dlg.FileName);
                string devName = !string.IsNullOrWhiteSpace(doc.ProductName) ? doc.ProductName : System.IO.Path.GetFileNameWithoutExtension(dlg.FileName);
                TxtEdsDevice.Text = $"EDS: {devName}" + (string.IsNullOrWhiteSpace(doc.VendorName) ? string.Empty : $" ({doc.VendorName})");

                if (doc.Connections.Count > 0)
                {
                    CmbEdsProfiles.ItemsSource = doc.Connections;
                    CmbEdsProfiles.SelectedIndex = 0;
                    EdsBanner.Visibility = Visibility.Visible;
                    ApplyEdsProfile(doc.Connections[0]);
                    Console.AppendSystem($"已解析 EDS「{devName}」：发现 {doc.Connections.Count} 个连接模板，{doc.Assemblies.Count} 个 Assembly 定义。");
                }
                else
                {
                    EdsBanner.Visibility = Visibility.Collapsed;
                    Console.AppendSystem($"已读取 EDS「{devName}」，但未找到 Connection Manager 连接模板，请手动填写实例号。", isError: true);
                }
            }
            catch (Exception ex)
            {
                Console.AppendSystem($"EDS 解析失败: {ex.Message}", isError: true);
            }
        }

        private void OnEdsProfileChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CmbEdsProfiles.SelectedItem is EdsConnectionProfile profile)
                ApplyEdsProfile(profile);
        }

        private void OnApplyEdsProfileClick(object sender, RoutedEventArgs e)
        {
            if (CmbEdsProfiles.SelectedItem is EdsConnectionProfile profile)
                ApplyEdsProfile(profile);
        }

        private void ApplyEdsProfile(EdsConnectionProfile profile)
        {
            if (profile == null || (_ioSession != null && _ioSession.IsRunning)) return;
            TxtOutInst.Text = profile.OutputInstance.ToString();
            TxtOutBytes.Text = profile.OutputBytes.ToString();
            TxtInInst.Text = profile.InputInstance.ToString();
            TxtInBytes.Text = profile.InputBytes.ToString();
            TxtCfgInst.Text = profile.ConfigInstance.ToString();
            ChkO2THeader.IsChecked = profile.IncludeRunIdleHeader;
            RebuildBitMatrices(profile.OutputBytes, profile.InputBytes);
        }

        private void OnCipPresetChanged(object sender, SelectionChangedEventArgs e)
        {
            if (TxtCipService == null) return;
            var tag = (CmbCipPreset.SelectedItem as ComboBoxItem)?.Tag as string;
            switch (tag)
            {
                case "asm-read":
                    TxtCipService.Text = "0E"; TxtCipClass.Text = "04"; TxtCipInstance.Text = TxtInInst.Text; TxtCipAttr.Text = "3"; TxtCipPayload.Text = string.Empty;
                    break;
                case "asm-write":
                    TxtCipService.Text = "10"; TxtCipClass.Text = "04"; TxtCipInstance.Text = TxtOutInst.Text; TxtCipAttr.Text = "3"; TxtCipPayload.Text = TxtOutputHex.Text;
                    break;
                case "identity":
                    TxtCipService.Text = "01"; TxtCipClass.Text = "01"; TxtCipInstance.Text = "1"; TxtCipAttr.Text = string.Empty; TxtCipPayload.Text = string.Empty;
                    break;
                case "tcpip":
                    TxtCipService.Text = "0E"; TxtCipClass.Text = "F5"; TxtCipInstance.Text = "1"; TxtCipAttr.Text = "5"; TxtCipPayload.Text = string.Empty;
                    break;
                case "ethlink":
                    TxtCipService.Text = "01"; TxtCipClass.Text = "F6"; TxtCipInstance.Text = "1"; TxtCipAttr.Text = string.Empty; TxtCipPayload.Text = string.Empty;
                    break;
            }
        }

        private async void OnSendExplicitCipClick(object sender, RoutedEventArgs e)
        {
            string ipStr = TxtDeviceIp.Text?.Trim();
            if (!IPAddress.TryParse(ipStr, out var remoteIp))
            {
                Console.AppendSystem("请输入有效的目标 IP。", isError: true);
                return;
            }
            if (!int.TryParse(TxtPort.Text?.Trim(), out int port) || port <= 0 || port > 65535) port = 44818;
            if (!byte.TryParse(TxtCipService.Text?.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte svc))
            {
                Console.AppendSystem("服务码必须是十六进制字节（如 0E / 10 / 01）。", isError: true);
                return;
            }
            if (!ushort.TryParse(TxtCipClass.Text?.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort cls))
            {
                Console.AppendSystem("Class 必须是十六进制数（如 04 / 01 / F5）。", isError: true);
                return;
            }
            if (!ushort.TryParse(TxtCipInstance.Text?.Trim(), out ushort inst))
            {
                Console.AppendSystem("Instance 必须是整数（如 1 / 100 / 101）。", isError: true);
                return;
            }

            ushort? attr = null;
            if (!string.IsNullOrWhiteSpace(TxtCipAttr.Text))
            {
                if (ushort.TryParse(TxtCipAttr.Text.Trim(), out ushort a)) attr = a;
                else { Console.AppendSystem("Attribute 必须是整数或留空。", isError: true); return; }
            }

            byte[] payload = string.IsNullOrWhiteSpace(TxtCipPayload.Text) ? Array.Empty<byte>() : HexUtility.ParseHex(TxtCipPayload.Text);
            string localIpStr = NicSelector.SelectedNic?.IpAddress ?? "0.0.0.0";

            BtnSendCip.IsEnabled = false;
            try
            {
                var reply = await Task.Run(async () =>
                {
                    using (var cts = new CancellationTokenSource(4000))
                    {
                        TcpClient tcp = (IPAddress.TryParse(localIpStr, out var bindIp) && !IPAddress.Any.Equals(bindIp) && !IPAddress.IsLoopback(remoteIp))
                            ? new TcpClient(new IPEndPoint(bindIp, 0))
                            : new TcpClient();
                        using (tcp)
                        {
                            await tcp.ConnectAsync(remoteIp, port).ConfigureAwait(false);
                            var stream = tcp.GetStream();
                            var reg = await EipIoCodec.SendAndReadEncapAsync(stream, EipIoCodec.BuildRegisterSession(), cts.Token).ConfigureAwait(false);
                            uint handle = EipIoCodec.ReadUInt32(reg, 4);
                            try
                            {
                                var cipReq = EipIoCodec.BuildExplicitCipRequest(svc, cls, inst, attr, payload);
                                var rr = await EipIoCodec.SendAndReadEncapAsync(stream, EipIoCodec.BuildSendRRData(handle, cipReq), cts.Token).ConfigureAwait(false);
                                return EipIoCodec.ParseSendRRDataReply(rr);
                            }
                            finally
                            {
                                try
                                {
                                    var u = EipIoCodec.BuildUnregisterSession(handle);
                                    await stream.WriteAsync(u, 0, u.Length, cts.Token).ConfigureAwait(false);
                                }
                                catch { }
                            }
                        }
                    }
                });

                TxtCipStatus.Text = reply.StatusDescription;
                TxtCipResult.Text = FormatCipDecode(reply);
                Console.AppendSystem($"CIP Svc=0x{svc:X2} Cls=0x{cls:X2} Inst={inst} => {reply.StatusDescription} ({reply.Data.Length} B)", !reply.IsSuccess);
            }
            catch (Exception ex)
            {
                TxtCipStatus.Text = "通信异常";
                TxtCipResult.Text = ex.Message;
                Console.AppendSystem($"显式 CIP 请求失败: {ex.Message}", isError: true);
            }
            finally
            {
                BtnSendCip.IsEnabled = true;
            }
        }

        private static string FormatCipDecode(CipExplicitResponse reply)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"状态: {reply.StatusDescription}");
            sb.AppendLine($"长度: {reply.Data.Length} 字节");
            if (reply.Data.Length == 0) return sb.ToString();

            sb.AppendLine();
            sb.AppendLine("HEX:");
            sb.AppendLine(HexUtility.ToHexString(reply.Data));

            var ascii = new StringBuilder(reply.Data.Length);
            foreach (byte b in reply.Data) ascii.Append(b >= 0x20 && b <= 0x7E ? (char)b : '.');
            sb.AppendLine();
            sb.AppendLine("ASCII:");
            sb.AppendLine(ascii.ToString());

            if (reply.Data.Length >= 1)
            {
                sb.AppendLine();
                sb.AppendLine("数值预览 (Little-Endian):");
                sb.AppendLine($"  Byte[0]   = {reply.Data[0]} (0x{reply.Data[0]:X2}, BIN={Convert.ToString(reply.Data[0], 2).PadLeft(8, '0')})");
                if (reply.Data.Length >= 2)
                    sb.AppendLine($"  Int16[0]  = {BitConverter.ToInt16(reply.Data, 0)}  |  UInt16[0] = {BitConverter.ToUInt16(reply.Data, 0)}");
                if (reply.Data.Length >= 4)
                    sb.AppendLine($"  Int32[0]  = {BitConverter.ToInt32(reply.Data, 0)}  |  Float[0]  = {BitConverter.ToSingle(reply.Data, 0):G6}");
            }

            return sb.ToString();
        }
    }
}
