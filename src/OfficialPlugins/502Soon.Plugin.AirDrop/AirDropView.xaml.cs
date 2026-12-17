using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Soon502.Harness.Abstractions;
using Soon502.Plugin.AirDrop.Controls;
using Soon502.Plugin.AirDrop.Engine;
using Soon502.Plugin.AirDrop.Protocol;
using Soon502.UI.Kit;

namespace Soon502.Plugin.AirDrop
{
    public sealed class AirDropWindowDescriptor : IWindowDescriptor
    {
        public string TypeId => "502soon.window.airdrop";
        public string Title => "隔空快传";
        public string Category => "network";
        public string IconGlyph => "radar";
        public int Order => 25;
        public bool AllowMultipleInstances => true;
        public WindowSizeHint DefaultSize => new WindowSizeHint { Width = 980, Height = 660, MinWidth = 720, MinHeight = 500 };

        public object CreateView(IHarnessContext windowScope, WindowOpenRequest request) => new AirDropView(windowScope);
    }

    public sealed class AirDropPlugin : IHarnessPlugin
    {
        public PluginMetadata Metadata { get; } = new PluginMetadata
        {
            Id = "502soon.plugin.airdrop",
            Name = "隔空快传",
            Version = "1.0.1",
            ContractApiVersion = "1.1",
            MinHostVersion = "1.1.0",
            Category = "network",
            IconGlyph = "radar",
            Description = "局域网自动发现与鸿蒙圆球拖拽快传，支持大文件多通道并发条带直写、海量小文件连续帧流与剪贴板秒投"
        };

        public IReadOnlyList<string> Inject => new[] { ServiceKeys.Workbench, ServiceKeys.NetworkInterfaces };

        public void Apply(IHarnessContext ctx)
        {
            var workbench = ctx.Get<IWorkbenchService>(ServiceKeys.Workbench);
            var reg = workbench.RegisterWindow(new AirDropWindowDescriptor());
            ctx.Effect(() => reg.Dispose(), "UnregisterAirDropWindow");
        }
    }

    public partial class AirDropView : UserControl, IWindowLifecycleAware
    {
        private sealed class OrbVisual
        {
            public PeerNode Peer;
            public FrameworkElement Container;
            public OrbProgressRing Ring;
            public Border Circle;
            public TextBlock NameText;
            public TextBlock IpText;
            public TextBlock MetaText;
            public Brush AccentBrush;
            public ScaleTransform Scale;
            public bool Transferring;
            public string SpeedText;
        }

        private const double OrbBoxWidth = 120.0;
        private const double OrbBoxHeight = 142.0;
        private const double OrbCenterOffsetX = 60.0;
        private const double OrbCenterOffsetY = 56.0;
        private const double SelfOrbSize = 112.0;
        private static readonly Color[] OrbPalette = new[]
        {
            Color.FromRgb(0x2F, 0x80, 0xED),
            Color.FromRgb(0x2F, 0x9E, 0x66),
            Color.FromRgb(0xE6, 0x7E, 0x22),
            Color.FromRgb(0x9B, 0x51, 0xE0),
            Color.FromRgb(0xD6, 0x45, 0x7A),
            Color.FromRgb(0x16, 0xA2, 0xB8),
            Color.FromRgb(0xC0, 0x39, 0x2B),
            Color.FromRgb(0xB7, 0x95, 0x0B),
            Color.FromRgb(0x4F, 0x46, 0xE5),
            Color.FromRgb(0x0F, 0x8A, 0x8A)
        };

        private sealed class HistoryEntry
        {
            public bool IsSending;
            public string PeerName;
            public string Summary;
            public string StatusText;
            public string SpeedText;
            public string TimeText;
            public string LocalPath;
            public string ClipboardText;
            public bool Success;
            public bool IsClipboard;
        }

        private readonly IHarnessContext _scope;
        private readonly IWorkbenchService _workbench;
        private readonly INetworkInterfaceService _nicService;
        private readonly IProfileStoreService _store;
        private readonly IPaneController _pane;
        private readonly Dictionary<string, OrbVisual> _orbs = new Dictionary<string, OrbVisual>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _trusted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Queue<IncomingOfferEventArgs> _incomingQueue = new Queue<IncomingOfferEventArgs>();
        private readonly List<HistoryEntry> _history = new List<HistoryEntry>();
        private string _instanceId;
        private string _deviceId;
        private string _deviceName;
        private string _saveDir;
        private int _maxStreams;
        private int _disposed;
        private bool _sending;
        private bool _uiReady;
        private PeerNode _selectedPeer;
        private PeerNode _dragHoverPeer;
        private IncomingOfferEventArgs _currentIncoming;
        private WarpTransferServer _server;
        private PeerDiscoveryService _discovery;
        private WarpTransferClient _client;
        private CancellationTokenSource _activeSendCts;
        private DispatcherTimer _rippleTimer;
        private double _ripplePhase;
        private readonly Ellipse[] _linkPulses;
        private OrbVisual _linkVisual;
        private double _linkPhase;

        public void OnActivated() { }
        public void OnDeactivated() { }

        public bool CanClose(out string reason)
        {
            bool busy = _sending || (_server != null && _server.HasActiveTransfers) ||
                        _currentIncoming != null || _incomingQueue.Count > 0;
            if (busy)
            {
                reason = "当前正在高速传输文件或存在待确认的接收请求，关闭将中断传输并清理未完成文件，是否确认关闭？";
                return false;
            }
            reason = null;
            return true;
        }

        public AirDropView(IHarnessContext scope)
        {
            InitializeComponent();
            _linkPulses = new[] { LinkPulse0, LinkPulse1, LinkPulse2, LinkPulse3 };
            foreach (var pulse in _linkPulses)
            {
                pulse.Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 0, Opacity = 0.9, Color = Colors.White };
            }
            _scope = scope;
            IWorkbenchService workbenchService;
            scope.TryGet(ServiceKeys.Workbench, out workbenchService);
            _workbench = workbenchService;
            INetworkInterfaceService nicInterfaceService;
            scope.TryGet(ServiceKeys.NetworkInterfaces, out nicInterfaceService);
            _nicService = nicInterfaceService;
            IProfileStoreService profileStoreService;
            scope.TryGet(ServiceKeys.ProfileStore, out profileStoreService);
            _store = profileStoreService;
            _pane = scope.GetPaneController();

            LoadSettings();
            _instanceId = Guid.NewGuid().ToString("N").Substring(0, 12);

            if (_nicService != null)
            {
                NicSelector.Bind(_nicService, includeAnyOption: true, includeLoopback: false, scope: scope);
                NicSelector.SelectedNicChanged += OnNicChanged;
            }

            _server = new WarpTransferServer(_instanceId, _deviceName);
            _server.OfferReceived += OnServerOfferReceived;
            _server.ProgressChanged += OnServerProgressChanged;
            _server.SessionCompleted += OnServerSessionCompleted;

            int port = 0;
            try
            {
                port = _server.Start();
            }
            catch (Exception ex)
            {
                TxtStatus.Text = "监听启动失败: " + ex.Message;
            }

            _client = new WarpTransferClient(_instanceId, _deviceName, _deviceId);

            if (port > 0)
            {
                _discovery = new PeerDiscoveryService(_instanceId, _deviceName, port, WarpConstants.DiscoveryPort, _deviceId);
                _discovery.UpdateDeviceInfo(_deviceName, GetSelectedNicFilter());
                _discovery.PeersChanged += OnDiscoveryPeersChanged;
                _server.BeaconProvider = () => _discovery != null ? _discovery.BuildBeacon() : null;
                try { _discovery.Start(); } catch (Exception ex) { TxtStatus.Text = "发现服务启动失败: " + ex.Message; }
            }

            CmbStreams.SelectedIndex = _maxStreams == 4 ? 1 : (_maxStreams == 8 ? 2 : 0);

            _rippleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            _rippleTimer.Tick += OnRippleTick;
            _rippleTimer.Start();

            _uiReady = true;
            UpdateLocalUi();
            UpdateSelectionText();
            UpdateCancelButtonVisibility();
            UpdatePaneStatus();
            scope.Effect(DisposeAll, "DisposeAirDropWindow");
        }

        private string GetSelectedNicFilter()
        {
            var nic = NicSelector.SelectedNic;
            if (nic == null) return string.Empty;
            if (string.IsNullOrEmpty(nic.IpAddress) || nic.IpAddress == "0.0.0.0") return string.Empty;
            return nic.IpAddress;
        }

        private void LoadSettings()
        {
            _deviceId = _store?.Load<string>("airdrop-device-id", null);
            if (string.IsNullOrWhiteSpace(_deviceId))
            {
                _deviceId = Guid.NewGuid().ToString("N").Substring(0, 16);
                try { _store?.Save("airdrop-device-id", _deviceId); } catch { }
            }
            _deviceName = _store?.Load<string>("airdrop-device-name", Environment.MachineName) ?? Environment.MachineName;
            if (string.IsNullOrWhiteSpace(_deviceName)) _deviceName = Environment.MachineName;
            _saveDir = _store?.Load<string>("airdrop-save-dir", null);
            if (string.IsNullOrWhiteSpace(_saveDir))
            {
                _saveDir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "502SoonAirDrop");
            }
            _maxStreams = _store?.Load<int>("airdrop-max-streams", 0) ?? 0;
            if (_maxStreams != 4 && _maxStreams != 8) _maxStreams = 0;
            var trusted = _store?.Load<List<string>>("airdrop-trusted", new List<string>());
            _trusted.Clear();
            if (trusted != null)
            {
                foreach (var id in trusted)
                {
                    if (!string.IsNullOrWhiteSpace(id)) _trusted.Add(id);
                }
            }
        }

        private void SaveTrusted()
        {
            try { _store?.Save("airdrop-trusted", _trusted.ToList()); } catch { }
        }

        private void UpdateLocalUi()
        {
            if (!_uiReady) return;
            TxtDeviceName.Text = _deviceName;
            TxtSelfName.Text = _deviceName;
            UpdateSaveDirHint();
            string ip = null;
            var nic = NicSelector.SelectedNic;
            if (nic != null && !string.IsNullOrEmpty(nic.IpAddress) && nic.IpAddress != "0.0.0.0") ip = nic.IpAddress;
            if (string.IsNullOrEmpty(ip) && _discovery != null)
            {
                var eps = _discovery.GetLocalEndpoints();
                if (eps.Count > 0) ip = eps[0].Ip;
            }
            if (string.IsNullOrEmpty(ip)) ip = "127.0.0.1";
            TxtSelfIp.Text = ip;
            ApplySelfAccent();
        }

        private void UpdateSaveDirHint()
        {
            string tip = "接收文件保存到：\n" + _saveDir;
            BtnSaveDir.ToolTip = tip;
            BtnOpenDir.ToolTip = _saveDir;
        }

        private static Effect CreateOrbShadow()
        {
            var shadow = new DropShadowEffect
            {
                BlurRadius = 18,
                ShadowDepth = 2,
                Direction = 270,
                Opacity = 0.16,
                Color = Color.FromRgb(0x18, 0x18, 0x1B)
            };
            shadow.Freeze();
            return shadow;
        }

        private static Color GetOrbColor(string key)
        {
            if (string.IsNullOrEmpty(key)) key = "502soon";
            uint hash = 2166136261;
            for (int i = 0; i < key.Length; i++)
            {
                hash ^= key[i];
                hash *= 16777619;
            }
            return OrbPalette[hash % (uint)OrbPalette.Length];
        }

        private static Brush CreateAccentBrush(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private static Brush CreateTintBrush(Color color)
        {
            var brush = new SolidColorBrush(Color.FromArgb(30, color.R, color.G, color.B));
            brush.Freeze();
            return brush;
        }

        private void ApplySelfAccent()
        {
            Color color = GetOrbColor(_deviceId);
            Brush accent = CreateAccentBrush(color);
            SelfOrb.BorderBrush = accent;
            SelfOrb.Background = CreateTintBrush(color);
            SelfRipple1.Stroke = accent;
            SelfRipple2.Stroke = accent;
        }

        private void OnDeviceNameTextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_uiReady) return;
            string value = (TxtDeviceName.Text ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(value) || value == _deviceName) return;
            _deviceName = value;
            try { _store?.Save("airdrop-device-name", _deviceName); } catch { }
            _client?.UpdateDeviceName(_deviceName);
            _discovery?.UpdateDeviceInfo(_deviceName, GetSelectedNicFilter());
            TxtSelfName.Text = _deviceName;
        }

        private void OnDeviceNameLostFocus(object sender, RoutedEventArgs e)
        {
            ApplyDeviceName();
        }

        private void OnDeviceNameKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                ApplyDeviceName();
                Keyboard.ClearFocus();
            }
        }

        private void ApplyDeviceName()
        {
            string value = (TxtDeviceName.Text ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(value))
            {
                TxtDeviceName.Text = _deviceName;
                return;
            }
            if (value == _deviceName) return;
            _deviceName = value;
            _store?.Save("airdrop-device-name", _deviceName);
            _client?.UpdateDeviceName(_deviceName);
            _discovery?.UpdateDeviceInfo(_deviceName, GetSelectedNicFilter());
            UpdateLocalUi();
        }

        private void OnStreamsChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_uiReady) return;
            int index = CmbStreams.SelectedIndex;
            _maxStreams = index == 1 ? 4 : (index == 2 ? 8 : 0);
            _store?.Save("airdrop-max-streams", _maxStreams);
        }

        private void OnNicChanged(NicInfo nic)
        {
            if (!_uiReady) return;
            _discovery?.UpdateDeviceInfo(_deviceName, GetSelectedNicFilter());
            UpdateLocalUi();
        }

        private void OnRippleTick(object sender, EventArgs e)
        {
            if (_disposed != 0) return;
            double w = OrbCanvas.ActualWidth;
            double h = OrbCanvas.ActualHeight;
            if (w <= 0 || h <= 0) return;
            double cx = w / 2.0;
            double cy = h / 2.0;
            _ripplePhase = (_ripplePhase + 0.012) % 1.0;
            SetRipple(SelfRipple1, cx, cy, _ripplePhase);
            SetRipple(SelfRipple2, cx, cy, (_ripplePhase + 0.5) % 1.0);
            UpdateLinkAnimation();
        }

        private static void SetRipple(Ellipse el, double cx, double cy, double phase)
        {
            double radius = 58.0 + phase * 46.0;
            el.Width = radius * 2.0;
            el.Height = radius * 2.0;
            Canvas.SetLeft(el, cx - radius);
            Canvas.SetTop(el, cy - radius);
            el.Opacity = (1.0 - phase) * 0.32;
        }

        private void OnOrbCanvasSizeChanged(object sender, SizeChangedEventArgs e)
        {
            ApplyCanvasLayout();
        }

        private void ApplyCanvasLayout()
        {
            double w = OrbCanvas.ActualWidth;
            double h = OrbCanvas.ActualHeight;
            if (w <= 1 || h <= 1) return;
            double cx = w / 2.0;
            double cy = h / 2.0;
            Canvas.SetLeft(SelfOrb, cx - SelfOrbSize / 2.0);
            Canvas.SetTop(SelfOrb, cy - SelfOrbSize / 2.0);

            double maxRx = Math.Max(60.0, w / 2.0 - 88.0);
            double maxRy = Math.Max(50.0, h / 2.0 - 100.0);
            double rx = Math.Min(Math.Max(120.0, w * 0.32), maxRx);
            double ry = Math.Min(Math.Max(96.0, h * 0.30), maxRy);
            SetEllipse(OrbitRingOuter, cx, cy, rx, ry);
            SetEllipse(OrbitRingInner, cx, cy, rx * 0.62, ry * 0.62);

            var peers = _orbs.Values.ToList();
            int n = peers.Count;
            if (n > 0)
            {
                bool twoRings = false;
                if (n > 6)
                {
                    double chord = 2.0 * Math.Min(rx, ry) * Math.Sin(Math.PI / n);
                    if (chord < 108.0 && rx * 0.58 > 132.0 && ry * 0.58 > 102.0) twoRings = true;
                }
                if (twoRings)
                {
                    int outerCount = (n + 1) / 2;
                    PlaceRing(peers.Take(outerCount).ToList(), cx, cy, rx, ry, -90.0, w, h);
                    PlaceRing(peers.Skip(outerCount).ToList(), cx, cy, rx * 0.58, ry * 0.58, -90.0 + 180.0 / Math.Max(1, n - outerCount), w, h);
                }
                else
                {
                    PlaceRing(peers, cx, cy, rx, ry, -90.0, w, h);
                }
            }
            UpdateLinkLine();
        }

        private static void SetEllipse(Ellipse el, double cx, double cy, double rx, double ry)
        {
            el.Width = rx * 2.0;
            el.Height = ry * 2.0;
            Canvas.SetLeft(el, cx - rx);
            Canvas.SetTop(el, cy - ry);
        }

        private void PlaceRing(List<OrbVisual> visuals, double cx, double cy, double rx, double ry, double startDeg, double canvasW, double canvasH)
        {
            int count = visuals.Count;
            if (count <= 0) return;
            for (int i = 0; i < count; i++)
            {
                double angle = startDeg + i * 360.0 / count;
                double rad = angle * Math.PI / 180.0;
                double x = cx + rx * Math.Cos(rad);
                double y = cy + ry * Math.Sin(rad);
                x = Math.Max(OrbCenterOffsetX, Math.Min(canvasW - OrbCenterOffsetX, x));
                y = Math.Max(OrbCenterOffsetY, Math.Min(canvasH - 94.0, y));
                Canvas.SetLeft(visuals[i].Container, x - OrbCenterOffsetX);
                Canvas.SetTop(visuals[i].Container, y - OrbCenterOffsetY);
            }
        }

        private Point GetOrbCenter(OrbVisual visual)
        {
            double left = Canvas.GetLeft(visual.Container);
            double top = Canvas.GetTop(visual.Container);
            return new Point(left + OrbCenterOffsetX, top + OrbCenterOffsetY);
        }

        private void UpdateLinkLine()
        {
            double w = OrbCanvas.ActualWidth;
            double h = OrbCanvas.ActualHeight;
            foreach (var orb in _orbs.Values)
            {
                if (orb.MetaText != null) orb.MetaText.Visibility = Visibility.Visible;
            }
            if (w <= 1 || h <= 1)
            {
                HideLinkVisuals();
                return;
            }
            double cx = w / 2.0;
            double cy = h / 2.0;

            PeerNode target = _dragHoverPeer ?? FindTransferringPeer() ?? _selectedPeer;
            OrbVisual visual = null;
            if (target != null) _orbs.TryGetValue(target.InstanceId, out visual);
            if (visual == null)
            {
                HideLinkVisuals();
                return;
            }

            Point p = GetOrbCenter(visual);
            double dx = p.X - cx;
            double dy = p.Y - cy;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            const double OrbLinkRadius = 58.0;
            if (dist <= OrbLinkRadius * 2.0 + 8.0)
            {
                HideLinkVisuals();
                return;
            }
            double ux = dx / dist;
            double uy = dy / dist;
            Point start = new Point(cx + ux * OrbLinkRadius, cy + uy * OrbLinkRadius);
            Point end = new Point(p.X - ux * OrbLinkRadius, p.Y - uy * OrbLinkRadius);

            LinkGlowLine.X1 = LinkCoreLine.X1 = start.X;
            LinkGlowLine.Y1 = LinkCoreLine.Y1 = start.Y;
            LinkGlowLine.X2 = LinkCoreLine.X2 = end.X;
            LinkGlowLine.Y2 = LinkCoreLine.Y2 = end.Y;

            Color selfColor = GetOrbAccentColor(SelfOrb.BorderBrush, Color.FromRgb(0x2F, 0x80, 0xED));
            Color peerColor = GetOrbAccentColor(visual.AccentBrush, Color.FromRgb(0x0F, 0x8A, 0x8A));
            var gradient = new LinearGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute,
                StartPoint = start,
                EndPoint = end
            };
            gradient.GradientStops.Add(new GradientStop(BlendColor(selfColor, Colors.White, 0.25), 0.0));
            gradient.GradientStops.Add(new GradientStop(selfColor, 0.28));
            gradient.GradientStops.Add(new GradientStop(peerColor, 0.72));
            gradient.GradientStops.Add(new GradientStop(BlendColor(peerColor, Colors.White, 0.20), 1.0));
            gradient.Freeze();
            LinkGlowLine.Stroke = gradient;
            LinkCoreLine.Stroke = gradient;
            LinkGlowLine.Visibility = Visibility.Visible;
            LinkCoreLine.Visibility = Visibility.Visible;

            visual.MetaText.Visibility = Visibility.Collapsed;
            string badgeText;
            if (_dragHoverPeer != null)
                badgeText = "松开发送";
            else if (visual.Transferring && !string.IsNullOrEmpty(visual.SpeedText))
                badgeText = visual.Ring.IsIndeterminate ? visual.SpeedText : visual.SpeedText + " · " + Math.Round(visual.Ring.Progress * 100.0) + "%";
            else
                badgeText = visual.Peer.LinkLabel;
            TxtLinkBadge.Text = badgeText;
            TxtLinkGlyph.Foreground = visual.AccentBrush;
            var badgeBorder = new SolidColorBrush(Color.FromArgb(150, peerColor.R, peerColor.G, peerColor.B));
            badgeBorder.Freeze();
            LinkBadge.BorderBrush = badgeBorder;
            LinkBadge.Visibility = Visibility.Visible;
            LinkBadge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double midX = (start.X + end.X) / 2.0;
            double midY = (start.Y + end.Y) / 2.0;
            double bw = LinkBadge.DesiredSize.Width;
            double bh = LinkBadge.DesiredSize.Height;
            if (bw <= 0) bw = 92.0;
            if (bh <= 0) bh = 26.0;
            // Place the link chip beside the beam (perpendicular offset) so the glowing gradient + flowing pulses stay visible.
            double nx = -uy;
            double ny = ux;
            double badgeGap = 14.0;
            double badgeCenterX = midX + nx * (bw / 2.0 + badgeGap);
            double badgeCenterY = midY + ny * (bh / 2.0 + badgeGap);
            if (!LinkBadgeFits(badgeCenterX, badgeCenterY, bw, bh, w, h))
            {
                badgeCenterX = midX - nx * (bw / 2.0 + badgeGap);
                badgeCenterY = midY - ny * (bh / 2.0 + badgeGap);
            }
            if (!LinkBadgeFits(badgeCenterX, badgeCenterY, bw, bh, w, h))
            {
                badgeCenterX = midX;
                badgeCenterY = midY;
            }
            Canvas.SetLeft(LinkBadge, badgeCenterX - bw / 2.0);
            Canvas.SetTop(LinkBadge, badgeCenterY - bh / 2.0);

            Color glowColor = BlendColor(peerColor, Colors.White, 0.25);
            Color pulseFillColor = BlendColor(peerColor, Colors.White, 0.55);
            var pulseFill = new SolidColorBrush(pulseFillColor);
            pulseFill.Freeze();
            foreach (var pulse in _linkPulses)
            {
                pulse.Visibility = Visibility.Visible;
                pulse.Fill = pulseFill;
                var effect = pulse.Effect as DropShadowEffect;
                if (effect != null)
                {
                    effect.Color = peerColor;
                    effect.BlurRadius = 11;
                    effect.Opacity = 0.85;
                }
            }
            if (!ReferenceEquals(_linkVisual, visual)) _linkPhase = 0.0;
            _linkVisual = visual;
            UpdateLinkPulses();
        }

        private void HideLinkVisuals()
        {
            LinkGlowLine.Visibility = Visibility.Collapsed;
            LinkCoreLine.Visibility = Visibility.Collapsed;
            LinkBadge.Visibility = Visibility.Collapsed;
            foreach (var pulse in _linkPulses)
            {
                pulse.Visibility = Visibility.Collapsed;
                pulse.Opacity = 0;
            }
            _linkVisual = null;
        }

        private void UpdateLinkAnimation()
        {
            if (_linkVisual == null || LinkCoreLine.Visibility != Visibility.Visible) return;
            double step = (_linkVisual.Transferring || _dragHoverPeer != null) ? 0.026 : 0.011;
            _linkPhase = (_linkPhase + step) % 1.0;
            LinkGlowLine.Opacity = 0.11 + 0.05 * (0.5 + 0.5 * Math.Sin(_ripplePhase * Math.PI * 2.0));
            UpdateLinkPulses();
        }

        private void UpdateLinkPulses()
        {
            if (_linkVisual == null || LinkCoreLine.Visibility != Visibility.Visible) return;
            double x1 = LinkCoreLine.X1;
            double y1 = LinkCoreLine.Y1;
            double x2 = LinkCoreLine.X2;
            double y2 = LinkCoreLine.Y2;
            int count = _linkPulses.Length;
            for (int i = 0; i < count; i++)
            {
                double t = (_linkPhase + i / (double)count) % 1.0;
                double pos = (i % 2 == 0) ? t : 1.0 - t;
                var pulse = _linkPulses[i];
                double size = (i % 2 == 0) ? 7.5 : 5.5;
                pulse.Width = size;
                pulse.Height = size;
                double x = x1 + (x2 - x1) * pos;
                double y = y1 + (y2 - y1) * pos;
                Canvas.SetLeft(pulse, x - size / 2.0);
                Canvas.SetTop(pulse, y - size / 2.0);
                double fade = Math.Sin(Math.PI * pos);
                pulse.Opacity = 0.15 + 0.85 * Math.Max(0.0, fade);
            }
        }

        private static bool LinkBadgeFits(double cx, double cy, double bw, double bh, double canvasW, double canvasH)
        {
            const double pad = 8.0;
            return cx - bw / 2.0 >= pad && cy - bh / 2.0 >= pad &&
                   cx + bw / 2.0 <= canvasW - pad && cy + bh / 2.0 <= canvasH - pad;
        }

        private static Color GetOrbAccentColor(Brush brush, Color fallback)
        {
            var solid = brush as SolidColorBrush;
            return solid != null ? solid.Color : fallback;
        }

        private static Color BlendColor(Color a, Color b, double amount)
        {
            if (amount < 0) amount = 0;
            if (amount > 1) amount = 1;
            return Color.FromRgb(
                (byte)Math.Round(a.R + (b.R - a.R) * amount),
                (byte)Math.Round(a.G + (b.G - a.G) * amount),
                (byte)Math.Round(a.B + (b.B - a.B) * amount));
        }

        private PeerNode FindTransferringPeer()
        {
            foreach (var v in _orbs.Values)
            {
                if (v.Transferring) return v.Peer;
            }
            return null;
        }

        private void OnDiscoveryPeersChanged()
        {
            if (_disposed != 0) return;
            Dispatcher.BeginInvoke(new Action(RefreshPeers));
        }

        private void RefreshPeers()
        {
            if (_disposed != 0 || _discovery == null) return;
            var peers = _discovery.GetPeers();
            var alive = new HashSet<string>(peers.Select(p => p.InstanceId), StringComparer.OrdinalIgnoreCase);
            foreach (var id in _orbs.Keys.ToList())
            {
                if (alive.Contains(id)) continue;
                var visual = _orbs[id];
                OrbCanvas.Children.Remove(visual.Container);
                _orbs.Remove(id);
                if (_selectedPeer != null && string.Equals(_selectedPeer.InstanceId, id, StringComparison.OrdinalIgnoreCase)) _selectedPeer = null;
                if (_dragHoverPeer != null && string.Equals(_dragHoverPeer.InstanceId, id, StringComparison.OrdinalIgnoreCase)) _dragHoverPeer = null;
            }
            foreach (var peer in peers)
            {
                if (_orbs.TryGetValue(peer.InstanceId, out var visual))
                {
                    visual.Peer = peer;
                    if (_selectedPeer != null && string.Equals(_selectedPeer.InstanceId, peer.InstanceId, StringComparison.OrdinalIgnoreCase))
                        _selectedPeer = peer;
                    if (_dragHoverPeer != null && string.Equals(_dragHoverPeer.InstanceId, peer.InstanceId, StringComparison.OrdinalIgnoreCase))
                        _dragHoverPeer = peer;
                }
                else
                {
                    visual = CreateOrbVisual(peer);
                    _orbs[peer.InstanceId] = visual;
                    OrbCanvas.Children.Add(visual.Container);
                }
                UpdateOrbText(visual);
                ApplySelectionVisual(visual);
            }
            EmptyHint.Visibility = peers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateSelectionText();
            ApplyCanvasLayout();
            UpdatePaneStatus();
        }

        private OrbVisual CreateOrbVisual(PeerNode peer)
        {
            Color color = GetOrbColor(GetPeerColorKey(peer));
            Brush accent = CreateAccentBrush(color);
            var container = new Grid
            {
                Width = OrbBoxWidth,
                Height = OrbBoxHeight,
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand
            };
            var scale = new ScaleTransform(1, 1);
            container.RenderTransformOrigin = new Point(0.5, 0.39);
            container.RenderTransform = scale;

            var circle = new Border
            {
                Width = 96,
                Height = 96,
                CornerRadius = new CornerRadius(48),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 8, 0, 0),
                Background = CreateTintBrush(color),
                BorderBrush = accent,
                BorderThickness = new Thickness(1.8),
                Effect = CreateOrbShadow()
            };

            var inner = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                MaxWidth = 86
            };
            var nameText = new TextBlock
            {
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 86,
                MaxHeight = 34,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            nameText.SetResourceReference(TextBlock.ForegroundProperty, "Soon502.Brush.TextPrimary");
            var ipText = new TextBlock
            {
                FontSize = 11.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                MaxWidth = 86,
                Margin = new Thickness(0, 3, 0, 0)
            };
            ipText.SetResourceReference(TextBlock.ForegroundProperty, "Soon502.Brush.TextSecondary");
            inner.Children.Add(nameText);
            inner.Children.Add(ipText);
            circle.Child = inner;

            var ring = new OrbProgressRing
            {
                Width = 112,
                Height = 112,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                StrokeThickness = 3.0,
                RingBrush = accent
            };
            ring.SetResourceReference(OrbProgressRing.TrackBrushProperty, "Soon502.Brush.Border");

            var statusPanel = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            var metaText = new TextBlock
            {
                FontSize = 11.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                MaxWidth = 132,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            metaText.SetResourceReference(TextBlock.ForegroundProperty, "Soon502.Brush.TextSecondary");
            statusPanel.Children.Add(metaText);

            container.Children.Add(circle);
            container.Children.Add(ring);
            container.Children.Add(statusPanel);

            var visual = new OrbVisual
            {
                Peer = peer,
                Container = container,
                Ring = ring,
                Circle = circle,
                NameText = nameText,
                IpText = ipText,
                MetaText = metaText,
                AccentBrush = accent,
                Scale = scale
            };
            container.MouseLeftButtonDown += (s, e) =>
            {
                SelectPeer(visual.Peer);
                e.Handled = true;
            };
            container.ContextMenu = BuildPeerMenu(visual);
            return visual;
        }

        private static string GetPeerColorKey(PeerNode peer)
        {
            if (peer == null) return null;
            return !string.IsNullOrWhiteSpace(peer.DeviceId) ? peer.DeviceId : peer.InstanceId;
        }

        private static string GetTrustKey(PeerNode peer)
        {
            if (peer == null) return null;
            return !string.IsNullOrWhiteSpace(peer.DeviceId) ? peer.DeviceId : peer.InstanceId;
        }

        private static string GetTrustKey(TransferOffer offer)
        {
            if (offer == null) return null;
            return !string.IsNullOrWhiteSpace(offer.SenderDeviceId) ? offer.SenderDeviceId : offer.SenderInstanceId;
        }

        private void UpdateCancelButtonVisibility()
        {
            bool active = _sending || (_server != null && _server.HasActiveTransfers);
            BtnCancel.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        }

        private ContextMenu BuildPeerMenu(OrbVisual visual)
        {
            var menu = new ContextMenu();
            var miFile = new MenuItem { Header = "发送文件..." };
            miFile.Click += (s, e) => { SelectPeer(visual.Peer); PickFilesForPeer(visual.Peer); };
            var miFolder = new MenuItem { Header = "发送文件夹..." };
            miFolder.Click += (s, e) => { SelectPeer(visual.Peer); PickFolderForPeer(visual.Peer); };
            var miClip = new MenuItem { Header = "发送剪贴板文本" };
            miClip.Click += (s, e) => { SelectPeer(visual.Peer); _ = SendClipboardToPeerAsync(visual.Peer); };
            var miTrust = new MenuItem();
            miTrust.Click += (s, e) => { SelectPeer(visual.Peer); ToggleTrust(visual.Peer); };
            menu.Opened += (s, e) =>
            {
                string key = GetTrustKey(visual.Peer);
                bool trusted = !string.IsNullOrEmpty(key) && _trusted.Contains(key);
                miTrust.Header = trusted ? "取消信任此设备" : "信任此设备（自动允许）";
            };
            menu.Items.Add(miFile);
            menu.Items.Add(miFolder);
            menu.Items.Add(miClip);
            menu.Items.Add(new Separator());
            menu.Items.Add(miTrust);
            return menu;
        }

        private void ToggleTrust(PeerNode peer)
        {
            if (peer == null) return;
            string key = GetTrustKey(peer);
            if (string.IsNullOrEmpty(key)) return;
            if (_trusted.Contains(key))
            {
                _trusted.Remove(key);
                TxtStatus.Text = "已取消信任 " + peer.DeviceName;
            }
            else
            {
                _trusted.Add(key);
                TxtStatus.Text = "已信任 " + peer.DeviceName + "，后续将自动接收";
            }
            SaveTrusted();
        }

        private void SelectPeer(PeerNode peer)
        {
            _selectedPeer = peer;
            foreach (var v in _orbs.Values) ApplySelectionVisual(v);
            UpdateSelectionText();
            UpdateLinkLine();
        }

        private void UpdateSelectionText()
        {
            if (_selectedPeer == null)
                TxtSelection.Text = "未选择设备";
            else
                TxtSelection.Text = "已选择 " + _selectedPeer.DeviceName + " · " + _selectedPeer.BestIp;
        }

        private void ApplySelectionVisual(OrbVisual v)
        {
            bool selected = _selectedPeer != null && string.Equals(_selectedPeer.InstanceId, v.Peer.InstanceId, StringComparison.OrdinalIgnoreCase);
            bool hover = _dragHoverPeer != null && string.Equals(_dragHoverPeer.InstanceId, v.Peer.InstanceId, StringComparison.OrdinalIgnoreCase);
            v.Circle.BorderBrush = v.AccentBrush;
            v.Circle.BorderThickness = new Thickness(hover ? 2.8 : (selected ? 2.4 : 1.8));
            double scale = hover ? 1.08 : (selected ? 1.03 : 1.0);
            v.Scale.ScaleX = scale;
            v.Scale.ScaleY = scale;
        }

        private void UpdateOrbText(OrbVisual visual)
        {
            visual.NameText.Text = visual.Peer.DeviceName;
            visual.IpText.Text = string.IsNullOrEmpty(visual.Peer.BestIp) ? string.Empty : visual.Peer.BestIp;
            if (visual.Transferring && !string.IsNullOrEmpty(visual.SpeedText))
            {
                if (visual.Ring.IsIndeterminate)
                    visual.MetaText.Text = visual.SpeedText;
                else
                    visual.MetaText.Text = visual.SpeedText + " · " + Math.Round(visual.Ring.Progress * 100.0) + "%";
            }
            else
            {
                visual.MetaText.Text = visual.Peer.LinkLabel;
            }
        }

        private void OnOrbCanvasMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource == OrbCanvas)
            {
                SelectPeer(null);
            }
        }

        private PeerNode FindPeerAt(Point point)
        {
            if (_orbs.Count == 0) return null;
            PeerNode best = null;
            double bestDist = 78.0;
            foreach (var v in _orbs.Values)
            {
                Point c = GetOrbCenter(v);
                double dx = point.X - c.X;
                double dy = point.Y - c.Y;
                double dist = Math.Sqrt(dx * dx + dy * dy);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = v.Peer;
                }
            }
            return best;
        }

        private void SetDragHover(PeerNode peer)
        {
            if (_dragHoverPeer == peer) return;
            var old = _dragHoverPeer;
            _dragHoverPeer = peer;
            if (old != null && _orbs.TryGetValue(old.InstanceId, out var oldVisual)) ApplySelectionVisual(oldVisual);
            if (peer != null && _orbs.TryGetValue(peer.InstanceId, out var newVisual)) ApplySelectionVisual(newVisual);
            UpdateLinkLine();
        }

        private void OnOrbDragOver(object sender, DragEventArgs e)
        {
            if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                Point p = e.GetPosition(OrbCanvas);
                SetDragHover(FindPeerAt(p));
            }
            else
            {
                e.Effects = DragDropEffects.None;
                SetDragHover(null);
            }
            e.Handled = true;
        }

        private void OnOrbDragLeave(object sender, DragEventArgs e)
        {
            SetDragHover(null);
        }

        private async void OnOrbDrop(object sender, DragEventArgs e)
        {
            try
            {
                PeerNode target = null;
                string[] files = null;
                if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
                {
                    Point p = e.GetPosition(OrbCanvas);
                    target = FindPeerAt(p);
                    files = e.Data.GetData(DataFormats.FileDrop) as string[];
                }
                SetDragHover(null);
                e.Handled = true;
                if (files == null || files.Length == 0) return;
                if (target == null)
                {
                    TxtStatus.Text = "请将文件拖到圆球上发送";
                    return;
                }
                SelectPeer(target);
                await SendFilesToPeerAsync(target, files).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                if (_disposed == 0) TxtStatus.Text = "发送失败: " + ex.Message;
            }
        }

        private void OnPickFilesClick(object sender, RoutedEventArgs e)
        {
            if (!RequireSelectedPeer()) return;
            PickFilesForPeer(_selectedPeer);
        }

        private void OnPickFolderClick(object sender, RoutedEventArgs e)
        {
            if (!RequireSelectedPeer()) return;
            PickFolderForPeer(_selectedPeer);
        }

        private async void OnSendClipboardClick(object sender, RoutedEventArgs e)
        {
            try
            {
                if (!RequireSelectedPeer()) return;
                await SendClipboardToPeerAsync(_selectedPeer).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                if (_disposed == 0) TxtStatus.Text = "发送失败: " + ex.Message;
            }
        }

        private bool RequireSelectedPeer()
        {
            if (_selectedPeer != null) return true;
            TxtStatus.Text = "请先选择目标设备";
            return false;
        }

        private void PickFilesForPeer(PeerNode peer)
        {
            if (peer == null) return;
            var dlg = new OpenFileDialog
            {
                Title = "选择要发送的文件",
                Multiselect = true,
                CheckFileExists = true
            };
            if (dlg.ShowDialog() == true && dlg.FileNames.Length > 0)
            {
                _ = SendFilesToPeerAsync(peer, dlg.FileNames);
            }
        }

        private void PickFolderForPeer(PeerNode peer)
        {
            if (peer == null) return;
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "选择要发送的文件夹";
                dlg.ShowNewFolderButton = false;
                if (!string.IsNullOrEmpty(_saveDir) && Directory.Exists(_saveDir)) dlg.SelectedPath = _saveDir;
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
                {
                    _ = SendFilesToPeerAsync(peer, new[] { dlg.SelectedPath });
                }
            }
        }

        private async Task SendClipboardToPeerAsync(PeerNode peer)
        {
            if (peer == null) return;
            if (_sending)
            {
                TxtStatus.Text = "当前有发送任务进行中，请稍候";
                return;
            }
            string text = string.Empty;
            try { text = Clipboard.GetText(); } catch { }
            if (string.IsNullOrEmpty(text))
            {
                TxtStatus.Text = "剪贴板中没有可发送的文本";
                return;
            }
            _sending = true;
            UpdateCancelButtonVisibility();
            var cts = new CancellationTokenSource();
            _activeSendCts = cts;
            if (_orbs.TryGetValue(peer.InstanceId, out var visual))
            {
                visual.Transferring = true;
                visual.Ring.IsIndeterminate = true;
                visual.Ring.Progress = 0;
                visual.SpeedText = "等待允许";
                UpdateOrbText(visual);
            }
            TxtStatus.Text = "正在请求 " + peer.DeviceName + " 接收文本...";
            UpdateLinkLine();
            UpdatePaneStatus();
            try
            {
                var result = await _client.SendClipboardTextAsync(peer, text, OnSendProgress, cts.Token).ConfigureAwait(true);
                if (_disposed != 0) return;
                CompleteSend(result, "文本 · " + text.Length + " 字", peer);
            }
            catch (Exception ex)
            {
                if (_disposed != 0) return;
                CompleteSend(new TransferSessionResult
                {
                    Success = false,
                    Error = ex.Message,
                    IsSending = true,
                    IsClipboard = true,
                    PeerName = peer.DeviceName,
                    PeerInstanceId = peer.InstanceId
                }, "文本", peer);
            }
        }

        private async Task SendFilesToPeerAsync(PeerNode peer, IEnumerable<string> paths)
        {
            if (peer == null) return;
            if (_sending)
            {
                TxtStatus.Text = "当前有发送任务进行中，请稍候";
                return;
            }
            var pathList = paths != null ? paths.Where(p => !string.IsNullOrWhiteSpace(p)).ToList() : new List<string>();
            if (pathList.Count == 0) return;
            _sending = true;
            UpdateCancelButtonVisibility();
            var cts = new CancellationTokenSource();
            _activeSendCts = cts;
            if (_orbs.TryGetValue(peer.InstanceId, out var visual))
            {
                visual.Transferring = true;
                visual.Ring.IsIndeterminate = true;
                visual.Ring.Progress = 0;
                visual.SpeedText = "等待允许";
                UpdateOrbText(visual);
            }
            TxtStatus.Text = "正在请求 " + peer.DeviceName + " 接收...";
            UpdateLinkLine();
            UpdatePaneStatus();
            try
            {
                var result = await _client.SendPathsAsync(peer, pathList, _maxStreams, OnSendProgress, cts.Token).ConfigureAwait(true);
                if (_disposed != 0) return;
                string summary = (result.FileCount > 0 ? result.FileCount : pathList.Count) + " 个文件 · " + FormatBytes(result.TotalBytes);
                CompleteSend(result, summary, peer);
            }
            catch (Exception ex)
            {
                if (_disposed != 0) return;
                CompleteSend(new TransferSessionResult
                {
                    Success = false,
                    Error = ex.Message,
                    IsSending = true,
                    PeerName = peer.DeviceName,
                    PeerInstanceId = peer.InstanceId
                }, "发送失败", peer);
            }
        }

        private void OnSendProgress(TransferProgressSnapshot snapshot)
        {
            if (snapshot == null || _disposed != 0) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_disposed == 0) ApplyProgress(snapshot);
            }));
        }

        private void OnServerProgressChanged(TransferProgressSnapshot snapshot)
        {
            if (snapshot == null || _disposed != 0) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_disposed == 0) ApplyProgress(snapshot);
            }));
        }

        private void ApplyProgress(TransferProgressSnapshot snapshot)
        {
            if (snapshot == null) return;
            UpdateCancelButtonVisibility();
            OrbVisual visual = null;
            if (!string.IsNullOrEmpty(snapshot.PeerInstanceId))
                _orbs.TryGetValue(snapshot.PeerInstanceId, out visual);
            bool terminal = snapshot.State == TransferState.Completed || snapshot.State == TransferState.Failed ||
                            snapshot.State == TransferState.Canceled || snapshot.State == TransferState.Rejected;
            if (terminal)
            {
                if (visual != null)
                {
                    visual.Transferring = false;
                    visual.Ring.IsIndeterminate = false;
                    visual.Ring.Progress = snapshot.State == TransferState.Completed ? 1.0 : 0.0;
                    visual.SpeedText = null;
                    UpdateOrbText(visual);
                }
                UpdateLinkLine();
                UpdateCancelButtonVisibility();
                return;
            }
            bool indeterminate = snapshot.State == TransferState.WaitingForAccept || snapshot.State == TransferState.Preparing;
            if (visual != null)
            {
                visual.Transferring = true;
                visual.Ring.IsIndeterminate = indeterminate;
                visual.Ring.Progress = indeterminate ? 0.0 : snapshot.Progress;
                if (indeterminate) visual.SpeedText = "等待允许";
                else visual.SpeedText = snapshot.SpeedBytesPerSec > 0 ? FormatSpeed(snapshot.SpeedBytesPerSec) : "传输中";
                UpdateOrbText(visual);
            }
            UpdateLinkLine();

            string peerName = !string.IsNullOrEmpty(snapshot.PeerName)
                ? snapshot.PeerName
                : (visual != null ? visual.Peer.DeviceName : "未知设备");
            string direction = snapshot.IsSending ? "发送给 " : "接收自 ";
            if (indeterminate)
            {
                TxtStatus.Text = direction + peerName + " · 等待允许...";
            }
            else
            {
                TxtStatus.Text = direction + peerName + " · " + Math.Round(snapshot.Progress * 100.0) + "% · " +
                                 FormatSpeed(snapshot.SpeedBytesPerSec) + " · 剩余 " + FormatEta(snapshot.EtaSeconds) +
                                 " · " + FormatBytes(snapshot.BytesTransferred) + " / " + FormatBytes(snapshot.TotalBytes);
            }
            UpdatePaneStatus();
        }

        private void CompleteSend(TransferSessionResult result, string summary, PeerNode peer)
        {
            _sending = false;
            var cts = _activeSendCts;
            _activeSendCts = null;
            if (cts != null)
            {
                try { cts.Dispose(); } catch { }
            }
            UpdateCancelButtonVisibility();
            if (peer != null && _orbs.TryGetValue(peer.InstanceId, out var visual))
            {
                visual.Transferring = false;
                visual.Ring.IsIndeterminate = false;
                visual.Ring.Progress = result != null && result.Success ? 1.0 : 0.0;
                visual.SpeedText = null;
                UpdateOrbText(visual);
                ApplySelectionVisual(visual);
            }
            UpdateLinkLine();
            string peerName = peer != null ? peer.DeviceName : (result?.PeerName ?? "未知设备");
            bool success = result != null && result.Success;
            string statusText;
            if (success) statusText = result.IsClipboard ? "已发送文本" : "发送完成 · 均速 " + FormatSpeed(result.AverageSpeed);
            else if (result != null && result.Rejected) statusText = "对方拒绝: " + result.Reason;
            else if (result != null && result.Canceled) statusText = "已取消";
            else statusText = "失败: " + (result?.Error ?? "未知错误");
            var entry = new HistoryEntry
            {
                IsSending = true,
                PeerName = peerName,
                Summary = summary,
                StatusText = statusText,
                SpeedText = success && !result.IsClipboard ? FormatSpeed(result.AverageSpeed) : string.Empty,
                TimeText = DateTime.Now.ToString("HH:mm:ss"),
                Success = success,
                IsClipboard = result != null && result.IsClipboard
            };
            AddHistory(entry);
            if (success)
            {
                TxtStatus.Text = result.IsClipboard
                    ? "已向 " + peerName + " 发送文本"
                    : "发送完成 · " + summary + " · 均速 " + FormatSpeed(result.AverageSpeed);
                _workbench?.Notify("隔空快传", "已发送给 " + peerName + " · " + summary, PaneHealthStatus.Connected);
            }
            else if (result != null && result.Rejected)
            {
                TxtStatus.Text = peerName + " 拒绝了接收: " + result.Reason;
            }
            else
            {
                TxtStatus.Text = (result != null && result.Canceled ? "发送已取消" : "发送失败") + (result != null && !string.IsNullOrEmpty(result.Error) ? ": " + result.Error : string.Empty);
            }
            UpdatePaneStatus();
        }

        private void OnServerOfferReceived(IncomingOfferEventArgs args)
        {
            if (args == null) return;
            if (_disposed != 0)
            {
                args.Complete(OfferDecision.Reject("窗口已关闭"));
                return;
            }
            Dispatcher.BeginInvoke(new Action(() => HandleOfferOnUi(args)));
        }

        private void HandleOfferOnUi(IncomingOfferEventArgs args)
        {
            if (_disposed != 0)
            {
                args.Complete(OfferDecision.Reject("窗口已关闭"));
                return;
            }
            var offer = args.Offer;
            string trustKey = GetTrustKey(offer);
            if (!string.IsNullOrEmpty(trustKey) && _trusted.Contains(trustKey))
            {
                EnsureDirectory(_saveDir);
                args.Complete(OfferDecision.Accept(_saveDir));
                string sender = string.IsNullOrWhiteSpace(offer.SenderName) ? "已信任设备" : offer.SenderName;
                TxtStatus.Text = "已自动接收来自 " + sender + " 的" + (offer.IsClipboard ? "文本" : "文件");
                UpdateCancelButtonVisibility();
                UpdatePaneStatus();
                return;
            }
            _incomingQueue.Enqueue(args);
            ShowNextIncoming();
            UpdatePaneStatus();
        }

        private void ShowNextIncoming()
        {
            if (_currentIncoming != null) return;
            while (_incomingQueue.Count > 0)
            {
                var args = _incomingQueue.Dequeue();
                var offer = args.Offer;
                if (offer == null) continue;
                _currentIncoming = args;
                string sender = string.IsNullOrWhiteSpace(offer.SenderName) ? "未知设备" : offer.SenderName;
                Color avatarColor = GetOrbColor(GetTrustKey(offer) ?? args.RemoteIp);
                IncomingAvatar.Background = CreateTintBrush(avatarColor);
                IncomingAvatarText.Foreground = CreateAccentBrush(avatarColor);
                IncomingAvatarText.Text = sender.Substring(0, 1).ToUpperInvariant();
                if (offer.IsClipboard)
                {
                    TxtIncomingTitle.Text = "文本 · " + sender;
                    string preview = offer.ClipboardText ?? string.Empty;
                    if (preview.Length > 140) preview = preview.Substring(0, 140) + "...";
                    TxtIncomingDetail.Text = preview + "\n来自 " + args.RemoteIp + " · " + (offer.ClipboardText ?? string.Empty).Length + " 字";
                    BtnAcceptAs.Visibility = Visibility.Collapsed;
                }
                else
                {
                    var files = offer.Files ?? new List<OfferFileEntry>();
                    TxtIncomingTitle.Text = "文件 · " + sender;
                    string names = string.Join("、", files.Take(2).Select(f => System.IO.Path.GetFileName(f.RelativePath)));
                    long total = files.Sum(f => f.Size);
                    string countText = files.Count > 2 ? " 等 " + files.Count + " 个文件" : " · " + files.Count + " 个文件";
                    TxtIncomingDetail.Text = names + countText + " · " + FormatBytes(total) + "\n来自 " + args.RemoteIp;
                    BtnAcceptAs.Visibility = Visibility.Visible;
                }
                ChkTrust.IsChecked = false;
                IncomingCard.Visibility = Visibility.Visible;
                return;
            }
            IncomingCard.Visibility = Visibility.Collapsed;
        }

        private void FinishIncoming(OfferDecision decision)
        {
            var args = _currentIncoming;
            _currentIncoming = null;
            IncomingCard.Visibility = Visibility.Collapsed;
            if (args != null)
            {
                if (decision != null && decision.Allow && ChkTrust.IsChecked == true)
                {
                    string trustKey = GetTrustKey(args.Offer);
                    if (!string.IsNullOrEmpty(trustKey))
                    {
                        _trusted.Add(trustKey);
                        SaveTrusted();
                    }
                }
                args.Complete(decision ?? OfferDecision.Reject("已拒绝"));
            }
            ShowNextIncoming();
            UpdateCancelButtonVisibility();
            UpdatePaneStatus();
        }

        private void OnAcceptIncomingClick(object sender, RoutedEventArgs e)
        {
            EnsureDirectory(_saveDir);
            FinishIncoming(OfferDecision.Accept(_saveDir));
        }

        private void OnAcceptAsIncomingClick(object sender, RoutedEventArgs e)
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "选择接收文件的保存目录";
                dlg.ShowNewFolderButton = true;
                if (Directory.Exists(_saveDir)) dlg.SelectedPath = _saveDir;
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
                {
                    EnsureDirectory(dlg.SelectedPath);
                    FinishIncoming(OfferDecision.Accept(dlg.SelectedPath));
                }
            }
        }

        private void OnRejectIncomingClick(object sender, RoutedEventArgs e)
        {
            FinishIncoming(OfferDecision.Reject("对方拒绝了接收请求"));
        }

        private void OnServerSessionCompleted(TransferSessionResult result)
        {
            if (result == null || _disposed != 0) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_disposed != 0) return;
                HandleReceiveCompleted(result);
            }));
        }

        private void HandleReceiveCompleted(TransferSessionResult result)
        {
            if (!string.IsNullOrEmpty(result.PeerInstanceId) && _orbs.TryGetValue(result.PeerInstanceId, out var visual))
            {
                visual.Transferring = false;
                visual.Ring.IsIndeterminate = false;
                visual.Ring.Progress = result.Success ? 1.0 : 0.0;
                visual.SpeedText = null;
                UpdateOrbText(visual);
            }
            UpdateLinkLine();
            string peerName = string.IsNullOrWhiteSpace(result.PeerName) ? "未知设备" : result.PeerName;
            string summary;
            if (result.IsClipboard)
            {
                summary = "文本 · " + ((result.ClipboardText ?? string.Empty).Length) + " 字";
                if (result.Success)
                {
                    try { Clipboard.SetText(result.ClipboardText ?? string.Empty); } catch { }
                }
            }
            else
            {
                summary = result.FileCount + " 个文件 · " + FormatBytes(result.TotalBytes);
            }
            string statusText;
            if (result.Success) statusText = result.IsClipboard ? "已接收并复制到剪贴板" : "接收完成 · 均速 " + FormatSpeed(result.AverageSpeed);
            else if (result.Canceled) statusText = "已取消";
            else statusText = "失败: " + (string.IsNullOrEmpty(result.Error) ? "未知错误" : result.Error);
            var entry = new HistoryEntry
            {
                IsSending = false,
                PeerName = peerName,
                Summary = summary,
                StatusText = statusText,
                SpeedText = result.Success && !result.IsClipboard ? FormatSpeed(result.AverageSpeed) : string.Empty,
                TimeText = DateTime.Now.ToString("HH:mm:ss"),
                LocalPath = result.SaveDirectory,
                ClipboardText = result.IsClipboard ? result.ClipboardText : null,
                Success = result.Success,
                IsClipboard = result.IsClipboard
            };
            AddHistory(entry);
            if (result.Success && result.IsClipboard)
            {
                TxtStatus.Text = "已收到 " + peerName + " 的文本并复制到剪贴板";
                _workbench?.Notify("隔空快传", "已收到来自 " + peerName + " 的文本并复制到剪贴板", PaneHealthStatus.Connected);
            }
            else if (result.Success)
            {
                TxtStatus.Text = "接收完成 · " + summary + " · 均速 " + FormatSpeed(result.AverageSpeed);
                _workbench?.Notify("隔空快传", "已接收 " + result.FileCount + " 个文件（" + FormatSpeed(result.AverageSpeed) + "）来自 " + peerName, PaneHealthStatus.Connected);
            }
            else
            {
                TxtStatus.Text = "接收" + (result.Canceled ? "已取消" : "失败") + (string.IsNullOrEmpty(result.Error) ? string.Empty : ": " + result.Error);
            }
            UpdateCancelButtonVisibility();
            UpdatePaneStatus();
        }

        private void AddHistory(HistoryEntry entry)
        {
            _history.Insert(0, entry);
            while (_history.Count > 50) _history.RemoveAt(_history.Count - 1);
            RebuildHistoryList();
        }

        private void RebuildHistoryList()
        {
            HistoryList.Children.Clear();
            if (_history.Count == 0)
            {
                var empty = new TextBlock
                {
                    Text = "暂无传输记录",
                    FontSize = 13,
                    Margin = new Thickness(2, 6, 2, 6)
                };
                empty.SetResourceReference(TextBlock.ForegroundProperty, "Soon502.Brush.TextMuted");
                HistoryList.Children.Add(empty);
                return;
            }
            foreach (var entry in _history)
            {
                var card = new Border
                {
                    Margin = new Thickness(0, 0, 0, 8),
                    Padding = new Thickness(10, 8, 10, 8),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10)
                };
                card.SetResourceReference(Border.BackgroundProperty, "Soon502.Brush.Input");
                card.SetResourceReference(Border.BorderBrushProperty, "Soon502.Brush.Border");
                var sp = new StackPanel();
                var header = new TextBlock
                {
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap
                };
                header.SetResourceReference(TextBlock.ForegroundProperty, "Soon502.Brush.TextPrimary");
                header.Text = (entry.IsSending ? "发送" : "接收") + " · " + entry.PeerName + " · " + entry.TimeText;
                var summary = new TextBlock
                {
                    Text = entry.Summary,
                    FontSize = 12.5,
                    Margin = new Thickness(0, 3, 0, 0),
                    TextWrapping = TextWrapping.Wrap
                };
                summary.SetResourceReference(TextBlock.ForegroundProperty, "Soon502.Brush.TextSecondary");
                var statusLine = new TextBlock
                {
                    FontSize = 12,
                    Margin = new Thickness(0, 3, 0, 0),
                    TextWrapping = TextWrapping.Wrap
                };
                statusLine.SetResourceReference(TextBlock.ForegroundProperty, entry.Success ? "Soon502.Brush.Success" : "Soon502.Brush.TextMuted");
                statusLine.Text = entry.StatusText;
                sp.Children.Add(header);
                sp.Children.Add(summary);
                sp.Children.Add(statusLine);

                bool hasOpenDir = !entry.IsSending && entry.Success && !entry.IsClipboard && !string.IsNullOrEmpty(entry.LocalPath) && Directory.Exists(entry.LocalPath);
                bool hasCopy = entry.IsClipboard && !string.IsNullOrEmpty(entry.ClipboardText);
                if (hasOpenDir || hasCopy)
                {
                    var actions = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Margin = new Thickness(0, 6, 0, 0)
                    };
                    if (hasOpenDir)
                    {
                        var btnOpen = new Button { Content = "打开目录", Margin = new Thickness(0, 0, 6, 0) };
                        btnOpen.SetResourceReference(FrameworkElement.StyleProperty, "Soon502.Style.Button.Pill");
                        string dir = entry.LocalPath;
                        btnOpen.Click += (s, e) => { try { Process.Start("explorer.exe", "\"" + dir + "\""); } catch { } };
                        actions.Children.Add(btnOpen);
                    }
                    if (hasCopy)
                    {
                        var btnCopy = new Button { Content = "复制文本" };
                        btnCopy.SetResourceReference(FrameworkElement.StyleProperty, "Soon502.Style.Button.Pill");
                        string txt = entry.ClipboardText;
                        btnCopy.Click += (s, e) => { try { Clipboard.SetText(txt ?? string.Empty); } catch { } };
                        actions.Children.Add(btnCopy);
                    }
                    sp.Children.Add(actions);
                }
                card.Child = sp;
                HistoryList.Children.Add(card);
            }
        }

        private void OnCancelTransferClick(object sender, RoutedEventArgs e)
        {
            if (_activeSendCts != null)
            {
                try { _activeSendCts.Cancel(); } catch { }
                TxtStatus.Text = "正在取消发送...";
                return;
            }
            if (_server != null && _server.HasActiveTransfers)
            {
                _server.CancelAllActiveSessions();
                TxtStatus.Text = "已取消接收任务";
                return;
            }
            TxtStatus.Text = "当前没有进行中的传输";
        }

        private void OnPickSaveDirClick(object sender, RoutedEventArgs e)
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "选择接收文件的默认保存目录";
                dlg.ShowNewFolderButton = true;
                if (Directory.Exists(_saveDir)) dlg.SelectedPath = _saveDir;
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
                {
                    _saveDir = dlg.SelectedPath;
                    EnsureDirectory(_saveDir);
                    UpdateSaveDirHint();
                    _store?.Save("airdrop-save-dir", _saveDir);
                    TxtStatus.Text = "保存位置已更新";
                }
            }
        }

        private void OnOpenSaveDirClick(object sender, RoutedEventArgs e)
        {
            EnsureDirectory(_saveDir);
            try { Process.Start("explorer.exe", "\"" + _saveDir + "\""); } catch { }
        }

        private void OnToggleHistoryClick(object sender, RoutedEventArgs e)
        {
            HistoryPanel.Visibility = HistoryPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        }

        private void OnCloseHistoryClick(object sender, RoutedEventArgs e)
        {
            HistoryPanel.Visibility = Visibility.Collapsed;
        }

        private void UpdatePaneStatus()
        {
            if (_pane == null) return;
            int online = _discovery != null ? _discovery.GetPeers().Count : 0;
            bool busy = _sending || (_server != null && _server.HasActiveTransfers) || _currentIncoming != null || _incomingQueue.Count > 0;
            _pane.SetStatus(busy ? PaneHealthStatus.Connected : PaneHealthStatus.Idle, TxtStatus.Text);
            _pane.SetSubtitle(online + " 台在线");
        }

        private static void EnsureDirectory(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            try { Directory.CreateDirectory(dir); } catch { }
        }

        private static string FormatSpeed(double bytesPerSec)
        {
            if (bytesPerSec <= 0) return "0 B/s";
            if (bytesPerSec >= 1024.0 * 1024.0 * 1024.0) return (bytesPerSec / (1024.0 * 1024.0 * 1024.0)).ToString("0.00") + " GB/s";
            if (bytesPerSec >= 1024.0 * 1024.0) return (bytesPerSec / (1024.0 * 1024.0)).ToString("0.0") + " MB/s";
            if (bytesPerSec >= 1024.0) return (bytesPerSec / 1024.0).ToString("0.0") + " KB/s";
            return bytesPerSec.ToString("0") + " B/s";
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes < 0) bytes = 0;
            if (bytes >= 1024L * 1024L * 1024L) return (bytes / (1024.0 * 1024.0 * 1024.0)).ToString("0.00") + " GB";
            if (bytes >= 1024L * 1024L) return (bytes / (1024.0 * 1024.0)).ToString("0.0") + " MB";
            if (bytes >= 1024L) return (bytes / 1024.0).ToString("0.0") + " KB";
            return bytes + " B";
        }

        private static string FormatEta(double seconds)
        {
            if (seconds < 0 || double.IsNaN(seconds) || double.IsInfinity(seconds)) return "-";
            int totalSeconds = (int)Math.Round(seconds);
            if (totalSeconds < 60) return totalSeconds + "s";
            int minutes = totalSeconds / 60;
            int secs = totalSeconds % 60;
            if (minutes < 60) return minutes + "m " + secs.ToString("00") + "s";
            int hours = minutes / 60;
            minutes = minutes % 60;
            return hours + "h " + minutes.ToString("00") + "m";
        }

        private void DisposeAll()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            try { if (_activeSendCts != null) _activeSendCts.Cancel(); } catch { }
            try { if (_rippleTimer != null) _rippleTimer.Stop(); } catch { }
            try
            {
                if (_discovery != null)
                {
                    _discovery.PeersChanged -= OnDiscoveryPeersChanged;
                    _discovery.Dispose();
                }
            }
            catch { }
            try
            {
                while (_incomingQueue.Count > 0)
                {
                    var args = _incomingQueue.Dequeue();
                    args.Complete(OfferDecision.Reject("窗口已关闭"));
                }
                if (_currentIncoming != null)
                {
                    _currentIncoming.Complete(OfferDecision.Reject("窗口已关闭"));
                    _currentIncoming = null;
                }
            }
            catch { }
            try
            {
                if (_server != null)
                {
                    _server.OfferReceived -= OnServerOfferReceived;
                    _server.ProgressChanged -= OnServerProgressChanged;
                    _server.SessionCompleted -= OnServerSessionCompleted;
                    _server.Dispose();
                }
            }
            catch { }
        }
    }
}
