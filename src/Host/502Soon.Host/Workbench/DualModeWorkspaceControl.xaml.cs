using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Soon502.Harness.Abstractions;
using Soon502.UI.Kit;

namespace Soon502.Host.Workbench
{
    public partial class DualModeWorkspaceControl : UserControl
    {
        public const int MaxOpenWindows = 9;

        private readonly ObservableCollection<WorkspacePaneSession> _sessions = new ObservableCollection<WorkspacePaneSession>();
        private readonly Dictionary<string, MdiChildFrame> _mdiFrames = new Dictionary<string, MdiChildFrame>(StringComparer.OrdinalIgnoreCase);
        private WorkspacePaneSession _activeSession;
        private int _zCounter = 10;
        private bool _autoGridActive = true;

        private bool _isEnglish;

        public WorkspaceLayoutMode Mode { get; private set; } = WorkspaceLayoutMode.Tabs;
        public IReadOnlyList<WorkspacePaneSession> Sessions => _sessions;
        public bool IsAtWindowLimit => _sessions.Count >= MaxOpenWindows;

        public event Action<string> QuickOpenRequested;
        public event Action SessionsChanged;

        public static bool IsSessionActive(WorkspacePaneSession session)
        {
            if (session == null) return false;
            if (session.Boundary?.Content is IWindowLifecycleAware lifecycle && !lifecycle.CanClose(out _))
                return true;
            return session.Status == PaneHealthStatus.Connected ||
                   session.Status == PaneHealthStatus.Reconnecting ||
                   session.Status == PaneHealthStatus.Warning;
        }

        public IReadOnlyList<WorkspacePaneSession> GetActiveConnectedSessions()
        {
            return _sessions
                .Where(IsSessionActive)
                .ToList();
        }

        public bool RequestCloseSession(string instanceId, bool requireConfirm = true)
        {
            var session = _sessions.FirstOrDefault(s => s.InstanceId == instanceId);
            if (session == null) return false;

            if (requireConfirm)
            {
                if (session.Boundary?.Content is IWindowLifecycleAware lifecycle && !lifecycle.CanClose(out var customReason))
                {
                    string cTitle = _isEnglish ? "Close Confirmation" : "关闭确认";
                    string cMsg = string.IsNullOrWhiteSpace(customReason)
                        ? (_isEnglish ? $"Close \"{session.HeaderDisplay}\"?" : $"确认关闭「{session.HeaderDisplay}」？")
                        : customReason;
                    var cOwner = Window.GetWindow(this);
                    var cRes = cOwner != null
                        ? MessageBox.Show(cOwner, cMsg, cTitle, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
                        : MessageBox.Show(cMsg, cTitle, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                    if (cRes != MessageBoxResult.Yes) return false;
                }
                else if (session.Status == PaneHealthStatus.Connected ||
                         session.Status == PaneHealthStatus.Reconnecting ||
                         session.Status == PaneHealthStatus.Warning)
                {
                    string title = _isEnglish ? "Confirm Disconnect" : "断开连接确认";
                    string msg = _isEnglish
                        ? $"\"{session.HeaderDisplay}\" is currently connected or listening.\n\nClosing it will immediately disconnect and release its COM/network port. Continue?"
                        : $"「{session.HeaderDisplay}」当前正在连接或监听中。\n\n关闭窗口将立即断开连接并释放占用的串口/网络端口，是否确认关闭？";

                    var owner = Window.GetWindow(this);
                    var result = owner != null
                        ? MessageBox.Show(owner, msg, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
                        : MessageBox.Show(msg, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);

                    if (result != MessageBoxResult.Yes)
                        return false;
                }
            }

            CloseSession(instanceId);
            return true;
        }

        public void CloseAllSessionsImmediate()
        {
            ActiveTabPresenter.Content = null;

            foreach (var frame in _mdiFrames.Values.ToList())
            {
                try { frame.DetachContent(); } catch { }
                try { MdiCanvas.Children.Remove(frame); } catch { }
            }
            _mdiFrames.Clear();

            var snapshot = _sessions.ToList();
            _sessions.Clear();
            _activeSession = null;

            foreach (var session in snapshot)
            {
                try { session.Dispose(); } catch { }
            }

            RefreshMinimizedBar();
            UpdateVisibility();
        }

        public DualModeWorkspaceControl()
        {
            InitializeComponent();
            TabHeaderList.ItemsSource = _sessions;
        }

        public int AllocateNextSequenceNumber(string windowTypeId)
        {
            var used = new HashSet<int>(_sessions
                .Where(s => string.Equals(s.WindowTypeId, windowTypeId, StringComparison.OrdinalIgnoreCase))
                .Select(s => s.SequenceNumber));
            int n = 1;
            while (used.Contains(n)) n++;
            return n;
        }

        public int AllocateNextPaletteIndex()
        {
            var used = new HashSet<int>(_sessions.Select(s => s.PaletteIndex));
            for (int i = 0; i < 9; i++)
            {
                if (!used.Contains(i)) return i;
            }
            return _sessions.Count % 9;
        }

        public Rect ComputeInitialFloatingBounds(WindowSizeHint hint)
        {
            double cw = MdiCanvas.ActualWidth > 200 ? MdiCanvas.ActualWidth : 1120;
            double ch = MdiCanvas.ActualHeight > 200 ? MdiCanvas.ActualHeight : 720;
            const double pad = 16;

            double prefW = hint?.Width ?? 860;
            double prefH = hint?.Height ?? 580;

            double w = Math.Min(prefW, Math.Max(260, cw - pad * 2));
            double h = Math.Min(prefH, Math.Max(180, ch - pad * 2));
            double x = Math.Max(pad, (cw - w) / 2.0);
            double y = Math.Max(pad, (ch - h) / 2.0);
            return new Rect(x, y, w, h);
        }

        public void AddSession(WorkspacePaneSession session)
        {
            _sessions.Add(session);

            if (Mode == WorkspaceLayoutMode.Mdi)
            {
                var frame = MountMdiFrame(session);
                ArrangeAutoSteppedGrid(animate: false);
                AuraMotion.AnimateEntrance(frame, slideY: 10, durationMs: 200);
            }

            ActivateSession(session);
            UpdateVisibility();
            SessionsChanged?.Invoke();
        }

        public void CloseSession(string instanceId)
        {
            var session = _sessions.FirstOrDefault(s => s.InstanceId == instanceId);
            if (session == null) return;

            if (Mode == WorkspaceLayoutMode.Mdi && _mdiFrames.TryGetValue(instanceId, out var animFrame))
            {
                _mdiFrames.Remove(instanceId);
                AuraMotion.AnimateExit(animFrame, () =>
                {
                    animFrame.DetachContent();
                    MdiCanvas.Children.Remove(animFrame);
                }, 130);
            }
            else if (_mdiFrames.TryGetValue(instanceId, out var hiddenFrame))
            {
                hiddenFrame.DetachContent();
                MdiCanvas.Children.Remove(hiddenFrame);
                _mdiFrames.Remove(instanceId);
            }

            if (ReferenceEquals(ActiveTabPresenter.Content, session.Boundary))
                ActiveTabPresenter.Content = null;

            _sessions.Remove(session);
            session.Dispose();

            if (Mode == WorkspaceLayoutMode.Mdi && _autoGridActive)
                ArrangeAutoSteppedGrid(animate: true);

            if (_activeSession == session)
            {
                _activeSession = _sessions.LastOrDefault(s => !s.IsMinimized) ?? _sessions.LastOrDefault();
                if (_activeSession != null) ActivateSession(_activeSession);
            }

            RefreshMinimizedBar();
            UpdateVisibility();
            SessionsChanged?.Invoke();
        }

        public void CloseSessionsByWindowType(string windowTypeId)
        {
            var targets = _sessions.Where(s => string.Equals(s.WindowTypeId, windowTypeId, StringComparison.OrdinalIgnoreCase))
                .Select(s => s.InstanceId)
                .ToList();
            foreach (var id in targets) CloseSession(id);
        }

        public bool FocusExistingByWindowType(string windowTypeId)
        {
            var matches = _sessions.Where(s => string.Equals(s.WindowTypeId, windowTypeId, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 0) return false;

            int idx = matches.IndexOf(_activeSession);
            var next = matches[(idx + 1) % matches.Count];
            ActivateSession(next);
            return true;
        }

        public void ActivateSession(WorkspacePaneSession session)
        {
            if (session == null) return;
            var prev = _activeSession;
            foreach (var s in _sessions) s.IsActive = ReferenceEquals(s, session);
            _activeSession = session;

            if (prev != null && !ReferenceEquals(prev, session) && prev.Boundary?.Content is IWindowLifecycleAware prevAware)
            {
                try { prevAware.OnDeactivated(); } catch { }
            }
            if (session.Boundary?.Content is IWindowLifecycleAware nextAware)
            {
                try { nextAware.OnActivated(); } catch { }
            }

            if (Mode == WorkspaceLayoutMode.Tabs)
            {
                if (_mdiFrames.TryGetValue(session.InstanceId, out var frame))
                    frame.DetachContent();

                if (!ReferenceEquals(ActiveTabPresenter.Content, session.Boundary))
                {
                    ActiveTabPresenter.Content = session.Boundary;
                    AuraMotion.AnimateEntrance(ActiveTabPresenter, slideY: 6, durationMs: 170);
                }
            }
            else
            {
                ActiveTabPresenter.Content = null;
                if (!_mdiFrames.TryGetValue(session.InstanceId, out var frame))
                    frame = MountMdiFrame(session);

                if (session.IsMinimized)
                {
                    session.IsMinimized = false;
                    frame.Visibility = Visibility.Visible;
                    if (_autoGridActive) ArrangeAutoSteppedGrid(animate: true);
                    RefreshMinimizedBar();
                }

                BringToFront(frame);
            }
        }

        public void SetMode(WorkspaceLayoutMode newMode)
        {
            if (Mode == newMode) return;
            Mode = newMode;

            if (Mode == WorkspaceLayoutMode.Mdi)
            {
                ActiveTabPresenter.Content = null;
                foreach (var session in _sessions)
                {
                    if (!_mdiFrames.TryGetValue(session.InstanceId, out var frame))
                        frame = MountMdiFrame(session);
                    else
                        frame.AttachContent(session.Boundary);
                    frame.Visibility = session.IsMinimized ? Visibility.Collapsed : Visibility.Visible;
                }

                _autoGridActive = true;
                UpdateVisibility();

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    ArrangeAutoSteppedGrid(animate: false);
                    foreach (var s in _sessions.Where(x => !x.IsMinimized))
                    {
                        if (_mdiFrames.TryGetValue(s.InstanceId, out var f))
                            AuraMotion.AnimateEntrance(f, slideY: 8, durationMs: 190);
                    }
                    if (_activeSession != null && _mdiFrames.TryGetValue(_activeSession.InstanceId, out var activeFrame))
                        BringToFront(activeFrame);
                }), System.Windows.Threading.DispatcherPriority.Loaded);
            }
            else
            {
                foreach (var frame in _mdiFrames.Values) frame.DetachContent();
                var target = _activeSession ?? _sessions.FirstOrDefault();
                if (target != null) ActivateSession(target);
                UpdateVisibility();
            }

            RefreshMinimizedBar();
        }

        public void ArrangeAutoSteppedGrid(bool animate = true)
        {
            if (Mode != WorkspaceLayoutMode.Mdi) return;
            _autoGridActive = true;

            var visibleFrames = _sessions
                .Where(s => !s.IsMinimized && _mdiFrames.ContainsKey(s.InstanceId))
                .Take(MaxOpenWindows)
                .Select(s =>
                {
                    s.IsMaximized = false;
                    var f = _mdiFrames[s.InstanceId];
                    f.Visibility = Visibility.Visible;
                    return f;
                })
                .ToList();

            if (visibleFrames.Count == 0) return;

            double cw = MdiCanvas.ActualWidth > 200 ? MdiCanvas.ActualWidth : 1120;
            double ch = MdiCanvas.ActualHeight > 200 ? MdiCanvas.ActualHeight : 720;
            const double gap = 8;

            void Place(MdiChildFrame frame, Rect rect)
            {
                if (animate) frame.AnimateBoundsTo(rect, 220);
                else frame.ApplyBounds(rect);
            }

            int n = visibleFrames.Count;
            if (n == 1)
            {
                var opt = ComputeInitialFloatingBounds(visibleFrames[0].Session.Descriptor.DefaultSize);
                Place(visibleFrames[0], opt);
                return;
            }
            if (n == 2)
            {
                double w = (cw - gap * 3) / 2.0;
                double h = ch - gap * 2;
                Place(visibleFrames[0], new Rect(gap, gap, w, h));
                Place(visibleFrames[1], new Rect(gap * 2 + w, gap, w, h));
                return;
            }
            if (n == 3)
            {
                double w = (cw - gap * 3) / 2.0;
                double fullH = ch - gap * 2;
                double halfH = (ch - gap * 3) / 2.0;
                Place(visibleFrames[0], new Rect(gap, gap, w, fullH));
                Place(visibleFrames[1], new Rect(gap * 2 + w, gap, w, halfH));
                Place(visibleFrames[2], new Rect(gap * 2 + w, gap * 2 + halfH, w, halfH));
                return;
            }

            int cols, rows;
            if (n <= 4) { cols = 2; rows = 2; }
            else if (n <= 6) { cols = 3; rows = 2; }
            else { cols = 3; rows = 3; }

            double cellW = (cw - gap * (cols + 1)) / cols;
            double cellH = (ch - gap * (rows + 1)) / rows;

            for (int i = 0; i < n; i++)
            {
                int r = i / cols;
                int c = i % cols;
                Place(visibleFrames[i], new Rect(gap + c * (cellW + gap), gap + r * (cellH + gap), cellW, cellH));
            }
        }

        public void ArrangeMdi(MdiArrangeMode mode)
        {
            if (Mode != WorkspaceLayoutMode.Mdi) SetMode(WorkspaceLayoutMode.Mdi);

            foreach (var s in _sessions) s.IsMinimized = false;

            if (mode == MdiArrangeMode.TileGrid)
            {
                ArrangeAutoSteppedGrid(animate: true);
                RefreshMinimizedBar();
                return;
            }

            _autoGridActive = false;
            var visibleFrames = _sessions
                .Where(s => _mdiFrames.ContainsKey(s.InstanceId))
                .Select(s =>
                {
                    s.IsMaximized = false;
                    var f = _mdiFrames[s.InstanceId];
                    f.Visibility = Visibility.Visible;
                    return f;
                })
                .ToList();

            RefreshMinimizedBar();
            if (visibleFrames.Count == 0) return;

            double cw = Math.Max(640, MdiCanvas.ActualWidth);
            double ch = Math.Max(420, MdiCanvas.ActualHeight);
            const double gap = 8;
            int n = visibleFrames.Count;

            switch (mode)
            {
                case MdiArrangeMode.TileVertical:
                {
                    double w = (cw - gap * (n + 1)) / n;
                    double h = ch - gap * 2;
                    for (int i = 0; i < n; i++)
                        visibleFrames[i].AnimateBoundsTo(new Rect(gap + i * (w + gap), gap, w, h));
                    break;
                }
                case MdiArrangeMode.TileHorizontal:
                {
                    double w = cw - gap * 2;
                    double h = (ch - gap * (n + 1)) / n;
                    for (int i = 0; i < n; i++)
                        visibleFrames[i].AnimateBoundsTo(new Rect(gap, gap + i * (h + gap), w, h));
                    break;
                }
                case MdiArrangeMode.Cascade:
                {
                    for (int i = 0; i < n; i++)
                    {
                        var opt = ComputeInitialFloatingBounds(visibleFrames[i].Session.Descriptor.DefaultSize);
                        double step = 28 * i;
                        double w = Math.Min(opt.Width, cw - 36 - step);
                        double h = Math.Min(opt.Height, ch - 36 - step);
                        visibleFrames[i].AnimateBoundsTo(new Rect(16 + step, 16 + step, Math.Max(260, w), Math.Max(180, h)));
                        BringToFront(visibleFrames[i]);
                    }
                    break;
                }
            }
        }

        public void RefreshTheme()
        {
            foreach (var s in _sessions) s.RefreshThemeBrushes();
        }

        public void SetLanguage(bool isEnglish)
        {
            _isEnglish = isEnglish;
            TxtCardSerialTitle.Text = isEnglish ? "Serial" : "串口调试";
            TxtCardSerialDesc.Text = "RS-232 / RS-485";
            TxtCardNetTitle.Text = isEnglish ? "Network" : "网口调试";
            TxtCardNetDesc.Text = "TCP / UDP";
        }

        private MdiChildFrame MountMdiFrame(WorkspacePaneSession session)
        {
            var frame = new MdiChildFrame(session, MdiCanvas);
            frame.AttachContent(session.Boundary);
            frame.Activated += f => { _activeSession = f.Session; BringToFront(f); };
            frame.CloseRequested += f => RequestCloseSession(f.Session.InstanceId, requireConfirm: true);
            frame.MinimizeRequested += f =>
            {
                AuraMotion.AnimateExit(f, () =>
                {
                    f.Session.IsMinimized = true;
                    f.Visibility = Visibility.Collapsed;
                    f.Opacity = 1;
                    f.RenderTransform = null;
                    RefreshMinimizedBar();
                    if (_autoGridActive) ArrangeAutoSteppedGrid(animate: true);
                }, 130);
            };
            frame.SnapPreviewChanged += OnSnapPreviewChanged;
            frame.SnapCommitted += OnSnapCommitted;

            _mdiFrames[session.InstanceId] = frame;
            MdiCanvas.Children.Add(frame);
            BringToFront(frame);
            return frame;
        }

        private void BringToFront(MdiChildFrame activeFrame)
        {
            Panel.SetZIndex(activeFrame, ++_zCounter);
            foreach (var kv in _mdiFrames)
                kv.Value.SetFocusVisual(ReferenceEquals(kv.Value, activeFrame));
        }

        private Rect ComputeSnapRect(MdiSnapZone zone)
        {
            double cw = Math.Max(400, MdiCanvas.ActualWidth);
            double ch = Math.Max(300, MdiCanvas.ActualHeight);
            const double g = 8;

            switch (zone)
            {
                case MdiSnapZone.LeftHalf: return new Rect(g, g, cw / 2 - g * 1.5, ch - g * 2);
                case MdiSnapZone.RightHalf: return new Rect(cw / 2 + g * 0.5, g, cw / 2 - g * 1.5, ch - g * 2);
                case MdiSnapZone.TopLeft: return new Rect(g, g, cw / 2 - g * 1.5, ch / 2 - g * 1.5);
                case MdiSnapZone.TopRight: return new Rect(cw / 2 + g * 0.5, g, cw / 2 - g * 1.5, ch / 2 - g * 1.5);
                case MdiSnapZone.BottomLeft: return new Rect(g, ch / 2 + g * 0.5, cw / 2 - g * 1.5, ch / 2 - g * 1.5);
                case MdiSnapZone.BottomRight: return new Rect(cw / 2 + g * 0.5, ch / 2 + g * 0.5, cw / 2 - g * 1.5, ch / 2 - g * 1.5);
                case MdiSnapZone.Maximize: return new Rect(0, 0, cw, ch);
                default: return Rect.Empty;
            }
        }

        private void OnSnapPreviewChanged(MdiChildFrame frame, MdiSnapZone zone)
        {
            if (zone == MdiSnapZone.None) { SnapPreviewBox.Visibility = Visibility.Collapsed; return; }
            var rect = ComputeSnapRect(zone);
            Canvas.SetLeft(SnapPreviewBox, rect.X);
            Canvas.SetTop(SnapPreviewBox, rect.Y);
            SnapPreviewBox.Width = Math.Max(10, rect.Width);
            SnapPreviewBox.Height = Math.Max(10, rect.Height);
            SnapPreviewBox.Visibility = Visibility.Visible;
        }

        private void OnSnapCommitted(MdiChildFrame frame, MdiSnapZone zone)
        {
            SnapPreviewBox.Visibility = Visibility.Collapsed;
            _autoGridActive = false;
            if (zone == MdiSnapZone.Maximize)
            {
                if (!frame.Session.IsMaximized) frame.ToggleMaximize();
                return;
            }

            var rect = ComputeSnapRect(zone);
            if (!rect.IsEmpty)
            {
                frame.Session.IsMaximized = false;
                frame.AnimateBoundsTo(rect, 200);
            }
        }

        private void RefreshMinimizedBar()
        {
            MdiMinimizedItems.Children.Clear();
            var minimized = _sessions.Where(s => s.IsMinimized).ToList();
            if (Mode != WorkspaceLayoutMode.Mdi || minimized.Count == 0)
            {
                MdiMinimizedBar.Visibility = Visibility.Collapsed;
                return;
            }

            MdiMinimizedBar.Visibility = Visibility.Visible;
            foreach (var session in minimized)
            {
                var btn = new Button
                {
                    Content = $"●  {session.HeaderDisplay}",
                    Margin = new Thickness(0, 0, 6, 0),
                    Padding = new Thickness(10, 4, 10, 4)
                };
                btn.SetResourceReference(StyleProperty, "Soon502.Style.Button.Secondary");
                btn.Click += (s, e) => ActivateSession(session);
                MdiMinimizedItems.Children.Add(btn);
            }
        }

        private void UpdateVisibility()
        {
            bool empty = _sessions.Count == 0;
            EmptyStatePanel.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            TabModeContainer.Visibility = !empty && Mode == WorkspaceLayoutMode.Tabs ? Visibility.Visible : Visibility.Collapsed;
            MdiModeContainer.Visibility = !empty && Mode == WorkspaceLayoutMode.Mdi ? Visibility.Visible : Visibility.Collapsed;
            if (empty) AuraMotion.AnimateEntrance(EmptyStatePanel, slideY: 8, durationMs: 220);
        }

        private void OnMdiCanvasSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (Mode != WorkspaceLayoutMode.Mdi) return;
            foreach (var frame in _mdiFrames.Values) frame.SyncMaximizedToCanvas();
            if (_autoGridActive && _sessions.Any(s => !s.IsMinimized && !s.IsMaximized))
                ArrangeAutoSteppedGrid(animate: false);
        }

        private void OnTabHeaderClick(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.DataContext is WorkspacePaneSession session)
                ActivateSession(session);
        }

        private void OnCloseTabClick(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string id)
            {
                e.Handled = true;
                RequestCloseSession(id, requireConfirm: true);
            }
        }

        private void OnQuickOpenSerial(object sender, MouseButtonEventArgs e) => QuickOpenRequested?.Invoke("502soon.window.serial");
        private void OnQuickOpenNetwork(object sender, MouseButtonEventArgs e) => QuickOpenRequested?.Invoke("502soon.window.network");
    }
}
