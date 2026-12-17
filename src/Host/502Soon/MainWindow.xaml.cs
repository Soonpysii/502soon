using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Soon502.Harness.Abstractions;
using Soon502.Harness.Core.Packaging;
using Soon502.Harness.Core.Runtime;
using Soon502.Host.Services;
using Soon502.Host.Views;
using Soon502.Host.Workbench;
using Soon502.UI.Kit;

namespace Soon502.Host
{
    public sealed class DiagnosticRow
    {
        public string TimeText { get; set; }
        public string LevelTag { get; set; }
        public string Source { get; set; }
        public string Message { get; set; }
        public Brush LevelBrush { get; set; }
    }

    public partial class MainWindow : Window, IWorkbenchService
    {
        private readonly HarnessRuntime _runtime;
        private readonly ThemeManager _theme;
        private readonly ILogService _logger;
        private readonly AppSettingsService _settings;
        private readonly List<IWindowDescriptor> _windows = new List<IWindowDescriptor>();
        private readonly Dictionary<string, string> _windowOwnerPlugin = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<ContextActionContribution> _contextActions = new List<ContextActionContribution>();
        private readonly List<(Window HostWin, WorkspacePaneSession Session)> _detachedWindows = new List<(Window, WorkspacePaneSession)>();
        private readonly ObservableCollection<DiagnosticRow> _diagRows = new ObservableCollection<DiagnosticRow>();
        private readonly DispatcherTimer _statusTimer;
        private readonly DispatcherTimer _toastTimer;
        private SettingsView _settingsOverlay;
        private bool _drawerOpen;
        private bool _sidebarVisible = true;
        private bool _bypassClosingConfirm;

        public WorkspaceLayoutMode LayoutMode => Workspace.Mode;
        public event Action<WorkspaceLayoutMode> LayoutModeChanged;

        public MainWindow(HarnessRuntime runtime, ThemeManager theme, ILogService logger, AppSettingsService settings)
        {
            InitializeComponent();
            _runtime = runtime;
            _theme = theme;
            _logger = logger;
            _settings = settings;

            DiagnosticsList.ItemsSource = _diagRows;

            Workspace.QuickOpenRequested += id =>
            {
                if (string.Equals(id, "502soon.window.market", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(id, "502soon.window.settings", StringComparison.OrdinalIgnoreCase))
                {
                    OpenFullOverlay("tools");
                    return;
                }
                OpenWindow(new WindowOpenRequest { WindowTypeId = id, ForceNewInstance = true });
            };
            Workspace.SessionsChanged += () =>
            {
                RebuildSidebar();
                UpdateStatusBar();
            };

            _logger.EntryAdded += entry => Dispatcher.BeginInvoke(new Action(() => AppendDiagnostic(entry)));
            _runtime.RuntimeChanged += () => Dispatcher.BeginInvoke(new Action(() =>
            {
                RebuildSidebar();
                UpdateStatusBar();
            }));

            _settings.SettingsChanged += OnAppSettingsChanged;
            _settings.ToggleDiagnosticsRequested += () => Dispatcher.BeginInvoke(new Action(() => ToggleDiagnosticsDrawer()));

            _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _statusTimer.Tick += (s, e) => UpdateStatusBar();
            _statusTimer.Start();

            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.4) };
            _toastTimer.Tick += (s, e) => HideToast();

            StateChanged += (s, e) => IconWinMax.Icon = WindowState == WindowState.Maximized ? "win-restore" : "win-max";
            SourceInitialized += OnWindowSourceInitialized;
            Closing += OnMainWindowClosing;
            Closed += (s, e) =>
            {
                _statusTimer.Stop();
                _toastTimer.Stop();
                _settings.SettingsChanged -= OnAppSettingsChanged;
            };

            ApplySidebarVisibility(_settings.Current.SidebarVisible, persist: false);
            ApplyLocalizedChrome();
        }

        private void OnWindowSourceInitialized(object sender, EventArgs e)
        {
            var handle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(handle)?.AddHook(WindowProc);
        }

        private static IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_GETMINMAXINFO = 0x0024;
            if (msg == WM_GETMINMAXINFO)
            {
                WmGetMinMaxInfo(hwnd, lParam);
                handled = true;
            }
            return IntPtr.Zero;
        }

        private static void WmGetMinMaxInfo(IntPtr hwnd, IntPtr lParam)
        {
            var mmi = (MINMAXINFO)Marshal.PtrToStructure(lParam, typeof(MINMAXINFO));
            const int MONITOR_DEFAULTTONEAREST = 0x00000002;
            IntPtr monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
            if (monitor != IntPtr.Zero)
            {
                var info = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                if (GetMonitorInfo(monitor, ref info))
                {
                    RECT rcWork = info.rcWork;
                    RECT rcMonitor = info.rcMonitor;
                    mmi.ptMaxPosition.x = Math.Abs(rcWork.left - rcMonitor.left);
                    mmi.ptMaxPosition.y = Math.Abs(rcWork.top - rcMonitor.top);
                    mmi.ptMaxSize.x = Math.Abs(rcWork.right - rcWork.left);
                    mmi.ptMaxSize.y = Math.Abs(rcWork.bottom - rcWork.top);
                }
            }
            Marshal.StructureToPtr(mmi, lParam, true);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int x; public int y; }
        [StructLayout(LayoutKind.Sequential)]
        private struct MINMAXINFO { public POINT ptReserved; public POINT ptMaxSize; public POINT ptMaxPosition; public POINT ptMinTrackSize; public POINT ptMaxTrackSize; }
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int left, top, right, bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public int dwFlags; }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int dwFlags);
        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        public IReadOnlyList<string> GetOpenWindowTitlesForPlugins(IReadOnlyList<string> pluginIds)
        {
            if (pluginIds == null || pluginIds.Count == 0) return Array.Empty<string>();
            var idSet = new HashSet<string>(pluginIds, StringComparer.OrdinalIgnoreCase);
            var result = new List<string>();
            Action collect = () =>
            {
                foreach (var s in Workspace.Sessions)
                {
                    if (_windowOwnerPlugin.TryGetValue(s.WindowTypeId, out var owner) && idSet.Contains(owner))
                        result.Add(s.HeaderDisplay);
                }
                foreach (var d in _detachedWindows)
                {
                    if (_windowOwnerPlugin.TryGetValue(d.Session.WindowTypeId, out var owner) && idSet.Contains(owner))
                        result.Add(d.Session.HeaderDisplay);
                }
            };
            if (Dispatcher.CheckAccess()) collect();
            else Dispatcher.Invoke(collect);
            return result;
        }

        public IDisposable RegisterWindow(IWindowDescriptor descriptor)
        {
            if (descriptor == null) throw new ArgumentNullException(nameof(descriptor));
            string ownerPluginId = _runtime.CurrentApplyingPluginId;
            Dispatcher.Invoke(() =>
            {
                _windows.RemoveAll(w => string.Equals(w.TypeId, descriptor.TypeId, StringComparison.OrdinalIgnoreCase));
                _windows.Add(descriptor);
                if (!string.IsNullOrWhiteSpace(ownerPluginId))
                    _windowOwnerPlugin[descriptor.TypeId] = ownerPluginId;
                RebuildSidebar();
            });

            return new ActionDisposable(() =>
            {
                Action unregister = () =>
                {
                    bool removed = _windows.Remove(descriptor);
                    bool hasReplacement = _windows.Any(w => string.Equals(w.TypeId, descriptor.TypeId, StringComparison.OrdinalIgnoreCase));
                    if (!hasReplacement)
                    {
                        Workspace.CloseSessionsByWindowType(descriptor.TypeId);
                    }
                    if (removed)
                    {
                        RebuildSidebar();
                    }
                };

                if (Dispatcher.CheckAccess())
                    unregister();
                else if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished)
                    Dispatcher.Invoke(unregister);
            });
        }

        public IDisposable RegisterContextAction(ContextActionContribution action)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            lock (_contextActions)
            {
                _contextActions.RemoveAll(a => string.Equals(a.ActionId, action.ActionId, StringComparison.OrdinalIgnoreCase));
                _contextActions.Add(action);
            }

            return new ActionDisposable(() =>
            {
                lock (_contextActions)
                {
                    _contextActions.Remove(action);
                }
            });
        }

        public IReadOnlyList<IWindowDescriptor> GetWindows() => _windows.OrderBy(w => w.Order).ThenBy(w => w.Title).ToList();

        public IReadOnlyList<ContextActionContribution> GetContextActions(string targetGroup)
        {
            lock (_contextActions)
            {
                return _contextActions
                    .Where(a => string.Equals(a.TargetGroup, targetGroup, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(a => a.Order)
                    .ToList();
            }
        }

        public string OpenWindow(WindowOpenRequest request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.WindowTypeId)) return null;

            if (string.Equals(request.WindowTypeId, "502soon.window.settings", StringComparison.OrdinalIgnoreCase))
            {
                string tab = "general";
                if (request.Parameters != null && request.Parameters.TryGetValue("tab", out var t) && t != null)
                    tab = t.ToString();
                Dispatcher.Invoke(() => OpenFullOverlay(tab));
                return "overlay:settings";
            }
            if (string.Equals(request.WindowTypeId, "502soon.window.market", StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.Invoke(() => OpenFullOverlay("tools"));
                return "overlay:tools";
            }

            string resultId = null;

            Dispatcher.Invoke(() =>
            {
                var desc = _windows.FirstOrDefault(w => string.Equals(w.TypeId, request.WindowTypeId, StringComparison.OrdinalIgnoreCase));
                if (desc == null)
                {
                    Notify("工具未安装", $"未找到 {request.WindowTypeId}，请在「设置 → 工具管理」中下载或从文件夹加载。", PaneHealthStatus.Warning);
                    return;
                }

                if (!desc.AllowMultipleInstances || !request.ForceNewInstance)
                {
                    var existing = Workspace.Sessions.FirstOrDefault(s => string.Equals(s.WindowTypeId, desc.TypeId, StringComparison.OrdinalIgnoreCase));
                    if (existing != null && (!desc.AllowMultipleInstances || (!request.ForceNewInstance && request.Parameters.Count == 0)))
                    {
                        Workspace.ActivateSession(existing);
                        resultId = existing.InstanceId;
                        return;
                    }
                }

                string modeParam = request.GetParam<string>("mode", string.Empty)?.Trim().ToLowerInvariant();
                if (modeParam == "detached" || modeParam == "fullscreen")
                {
                    var detScope = (PluginScope)_runtime.RootScope.Fork($"det:{desc.TypeId}");
                    int detSeq = Workspace.AllocateNextSequenceNumber(desc.TypeId);
                    int detPal = Workspace.AllocateNextPaletteIndex();
                    var detSession = new WorkspacePaneSession(desc, detScope, request, new Rect(0, 0, desc.DefaultSize.Width, desc.DefaultSize.Height), detSeq, detPal);
                    detSession.FaultReported += (s, ex) => _logger.Log(LogLevel.Error, $"DetachedPane:{s.Title}", ex?.Message ?? "独立窗口异常已隔离", ex);

                    var detWin = new Window
                    {
                        Title = detSession.Title,
                        Width = desc.DefaultSize.Width,
                        Height = desc.DefaultSize.Height,
                        MinWidth = desc.DefaultSize.MinWidth,
                        MinHeight = desc.DefaultSize.MinHeight,
                        WindowStartupLocation = WindowStartupLocation.CenterScreen,
                        Content = detSession.Boundary,
                        Icon = Icon
                    };
                    detWin.SetResourceReference(BackgroundProperty, "Soon502.Brush.Canvas");
                    detWin.SetResourceReference(ForegroundProperty, "Soon502.Brush.TextPrimary");
                    detWin.SetResourceReference(FontFamilyProperty, "Soon502.Font.UI");

                    if (modeParam == "fullscreen")
                    {
                        detWin.WindowStyle = WindowStyle.None;
                        detWin.WindowState = WindowState.Maximized;
                        detWin.PreviewKeyDown += (ks, ke) =>
                        {
                            if (ke.Key == Key.Escape)
                            {
                                detWin.WindowStyle = WindowStyle.SingleBorderWindow;
                                detWin.WindowState = WindowState.Normal;
                            }
                        };
                    }

                    var pair = (detWin, detSession);
                    _detachedWindows.Add(pair);
                    detWin.Closing += (cs, ce) =>
                    {
                        if (detSession.Boundary?.Content is IWindowLifecycleAware la && !la.CanClose(out var reason))
                        {
                            if (MessageBox.Show(detWin, string.IsNullOrWhiteSpace(reason) ? $"确认关闭「{detSession.Title}」？" : reason,
                                "关闭确认", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                            {
                                ce.Cancel = true;
                                return;
                            }
                        }
                        else if (detSession.Status == PaneHealthStatus.Connected ||
                                 detSession.Status == PaneHealthStatus.Reconnecting ||
                                 detSession.Status == PaneHealthStatus.Warning)
                        {
                            if (MessageBox.Show(detWin, $"「{detSession.HeaderDisplay}」正在连接中，关闭将断开连接并释放端口，是否确认？",
                                "断开连接确认", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                            {
                                ce.Cancel = true;
                                return;
                            }
                        }
                    };
                    detWin.Closed += (cs, ce) =>
                    {
                        _detachedWindows.Remove(pair);
                        try { detSession.Dispose(); } catch { }
                    };

                    detWin.Show();
                    resultId = detSession.InstanceId;
                    return;
                }

                if (Workspace.IsAtWindowLimit)
                {
                    Notify(
                        _settings.IsEnglish ? "Window limit reached" : "已达窗口数量上限",
                        _settings.IsEnglish
                            ? $"Up to {DualModeWorkspaceControl.MaxOpenWindows} windows can be opened simultaneously. Please close an unused window first."
                            : $"当前最多同时显示 {DualModeWorkspaceControl.MaxOpenWindows} 个窗口，不可以再添加了，请先关闭不用的窗口。",
                        PaneHealthStatus.Warning);
                    return;
                }

                var windowScope = (PluginScope)_runtime.RootScope.Fork($"win:{desc.TypeId}");
                var bounds = Workspace.ComputeInitialFloatingBounds(desc.DefaultSize);
                int seq = Workspace.AllocateNextSequenceNumber(desc.TypeId);
                int paletteIdx = Workspace.AllocateNextPaletteIndex();

                var session = new WorkspacePaneSession(desc, windowScope, request, bounds, seq, paletteIdx);
                session.FaultReported += (s, ex) =>
                {
                    _logger.Log(LogLevel.Error, $"Pane:{s.Title}", ex?.Message ?? "窗口异常已隔离", ex);
                };

                Workspace.AddSession(session);
                resultId = session.InstanceId;
            });

            return resultId;
        }

        public void CloseWindow(string instanceId) => Dispatcher.BeginInvoke(new Action(() => Workspace.CloseSession(instanceId)));

        public void SetLayoutMode(WorkspaceLayoutMode mode)
        {
            Dispatcher.Invoke(() =>
            {
                Workspace.SetMode(mode);
                bool isMdi = mode == WorkspaceLayoutMode.Mdi;

                var slideAnim = new DoubleAnimation(isMdi ? 88 : 0, TimeSpan.FromMilliseconds(220))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                ModeSliderShift.BeginAnimation(TranslateTransform.XProperty, slideAnim);

                var primaryBrush = TryFindResource("Soon502.Brush.TextPrimary") as Brush ?? Brushes.Black;
                var mutedBrush = TryFindResource("Soon502.Brush.TextSecondary") as Brush ?? Brushes.Gray;
                BtnModeTabs.Foreground = isMdi ? mutedBrush : primaryBrush;
                BtnModeMdi.Foreground = isMdi ? primaryBrush : mutedBrush;
                BtnModeTabs.FontWeight = FontWeights.Normal;
                BtnModeMdi.FontWeight = FontWeights.Normal;

                if (isMdi)
                {
                    MdiArrangeToolbar.Visibility = Visibility.Visible;
                    MdiArrangeToolbar.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
                }
                else
                {
                    MdiArrangeToolbar.Visibility = Visibility.Collapsed;
                    MdiArrangeToolbar.Opacity = 0;
                }

                LayoutModeChanged?.Invoke(mode);
                UpdateStatusBar();
            });
        }

        public void ArrangeMdi(MdiArrangeMode mode)
        {
            Dispatcher.Invoke(() =>
            {
                if (Workspace.Mode != WorkspaceLayoutMode.Mdi) SetLayoutMode(WorkspaceLayoutMode.Mdi);
                Workspace.ArrangeMdi(mode);
            });
        }

        public void Notify(string title, string message, PaneHealthStatus level = PaneHealthStatus.Idle)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                TxtToastTitle.Text = title;
                TxtToastBody.Text = message;
                ToastDot.Status = level == PaneHealthStatus.Idle ? PaneHealthStatus.Connected : level;

                FloatingToast.Visibility = Visibility.Visible;
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                FloatingToast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
                ToastShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(22, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });

                _toastTimer.Stop();
                _toastTimer.Start();
            }));
        }

        private void HideToast()
        {
            _toastTimer.Stop();
            var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease };
            fade.Completed += (s, e) => FloatingToast.Visibility = Visibility.Collapsed;
            FloatingToast.BeginAnimation(OpacityProperty, fade);
            ToastShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, 20, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
        }

        private void RebuildSidebar()
        {
            SidebarPluginsPanel.Children.Clear();
            var grouped = _windows
                .Where(w => !string.Equals(w.Category, "system", StringComparison.OrdinalIgnoreCase))
                .OrderBy(w => CategoryWeight(w.Category))
                .ThenBy(w => w.Order)
                .ThenBy(w => w.Title)
                .GroupBy(w => w.Category ?? "general");

            bool firstGroup = true;
            foreach (var group in grouped)
            {
                var header = new TextBlock
                {
                    Text = CategoryLabel(group.Key),
                    FontWeight = FontWeights.Normal,
                    Margin = new Thickness(10, firstGroup ? 6 : 16, 0, 5)
                };
                firstGroup = false;
                header.SetResourceReference(TextBlock.FontSizeProperty, "Soon502.FontSize.Xs");
                header.SetResourceReference(TextBlock.ForegroundProperty, "Soon502.Brush.TextMuted");
                SidebarPluginsPanel.Children.Add(header);

                foreach (var desc in group)
                {
                    int openCount = Workspace.Sessions.Count(s => string.Equals(s.WindowTypeId, desc.TypeId, StringComparison.OrdinalIgnoreCase));

                    var row = new Grid { Margin = new Thickness(0, 1, 0, 1) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var mainBtn = new Button
                    {
                        HorizontalContentAlignment = HorizontalAlignment.Stretch,
                        VerticalContentAlignment = VerticalAlignment.Center,
                        Padding = new Thickness(10, 7, 4, 7),
                        ToolTip = openCount > 0 ? $"聚焦已打开的「{desc.Title}」窗口" : "点击右侧 + 按钮新建窗口"
                    };
                    mainBtn.SetResourceReference(StyleProperty, "Soon502.Style.Button.Ghost");

                    var inner = new DockPanel { LastChildFill = true };
                    if (openCount > 0)
                    {
                        var badge = new Border
                        {
                            CornerRadius = new CornerRadius(5),
                            Padding = new Thickness(5, 1, 5, 1),
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        badge.SetResourceReference(Border.BackgroundProperty, "Soon502.Brush.BrandOrangeTint");
                        var badgeTxt = new TextBlock { Text = openCount.ToString(), FontSize = 11.5, FontWeight = FontWeights.Normal };
                        badgeTxt.SetResourceReference(TextBlock.ForegroundProperty, "Soon502.Brush.BrandOrange");
                        badge.Child = badgeTxt;
                        DockPanel.SetDock(badge, Dock.Right);
                        inner.Children.Add(badge);
                    }

                    var iconHost = new Grid
                    {
                        Width = 20,
                        Height = 20,
                        Margin = new Thickness(0, 0, 10, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    iconHost.Children.Add(PluginIconResolver.CreateInstalledIcon(
                        _runtime.GetAllPlugins(), desc.TypeId, desc.IconGlyph, _theme.IsDark, 19));
                    DockPanel.SetDock(iconHost, Dock.Left);
                    inner.Children.Add(iconHost);

                    var label = new TextBlock
                    {
                        Text = desc.Title,
                        FontWeight = FontWeights.Normal,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    label.SetResourceReference(TextBlock.FontSizeProperty, "Soon502.FontSize.Base");
                    label.SetResourceReference(TextBlock.ForegroundProperty, "Soon502.Brush.TextPrimary");
                    inner.Children.Add(label);

                    mainBtn.Content = inner;
                    mainBtn.Click += (s, e) =>
                    {
                        if (!Workspace.FocusExistingByWindowType(desc.TypeId))
                        {
                            Notify("添加窗口提示", $"请点击「{desc.Title}」右侧的 + 按钮来添加新窗口。", PaneHealthStatus.Idle);
                        }
                    };

                    Grid.SetColumn(mainBtn, 0);
                    row.Children.Add(mainBtn);

                    var circleAddBtn = new Button
                    {
                        Margin = new Thickness(4, 0, 4, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        ToolTip = $"新建一个「{desc.Title}」窗口（最多 9 个）"
                    };
                    circleAddBtn.SetResourceReference(StyleProperty, "Soon502.Style.Button.CircleAdd");
                    circleAddBtn.Click += (s, e) => OpenWindow(new WindowOpenRequest { WindowTypeId = desc.TypeId, ForceNewInstance = true });
                    Grid.SetColumn(circleAddBtn, 1);
                    row.Children.Add(circleAddBtn);

                    SidebarPluginsPanel.Children.Add(row);
                }
            }
        }

        private void AppendDiagnostic(LogEntry entry)
        {
            string brushKey = entry.Level == LogLevel.Error ? "Soon502.Brush.Danger"
                : (entry.Level == LogLevel.Warn ? "Soon502.Brush.Warning" : "Soon502.Brush.TextSecondary");

            _diagRows.Add(new DiagnosticRow
            {
                TimeText = entry.Timestamp.ToString("HH:mm:ss.fff"),
                LevelTag = $"[{entry.Level.ToString().ToUpperInvariant()}]",
                Source = entry.Source,
                Message = entry.Message,
                LevelBrush = TryFindResource(brushKey) as Brush ?? Brushes.Gray
            });

            while (_diagRows.Count > 300) _diagRows.RemoveAt(0);
            if (_diagRows.Count > 0) DiagnosticsList.ScrollIntoView(_diagRows[_diagRows.Count - 1]);
        }

        private void OnAppSettingsChanged(AppGeneralSettings s)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                Workspace.RefreshTheme();
                ApplyLocalizedChrome();
                SetLayoutMode(LayoutMode);
                RebuildSidebar();
                UpdateStatusBar();
            }));
        }

        private void ApplyLocalizedChrome()
        {
            bool en = _settings.IsEnglish;
            BtnModeTabs.Content = en ? "Tabs" : "分页";
            BtnModeMdi.Content = en ? "Multi" : "多窗口";
            TxtAutoArrange.Text = en ? "Auto Arrange" : "自动排列";
            BtnAutoArrange.ToolTip = en
                ? "Auto stepped grid: 1 optimal -> 4-grid -> 6-grid -> up to 9-grid"
                : "自动阶梯宫格：1窗最优 → 4宫格 → 6宫格 → 最多9宫格";
            BtnSidebarNetCenter.ToolTip = en ? "Network & Sharing Center" : "网络和共享中心";
            BtnSidebarHelp.ToolTip = en ? "Help & Support" : "帮助与支持";
            BtnSidebarSettings.ToolTip = en ? "Settings" : "设置";
            BtnHideSidebar.ToolTip = en ? "Hide sidebar" : "隐藏侧边栏";
            BtnShowSidebar.ToolTip = en ? "Show sidebar" : "展开侧边栏";
            TxtDiagTitle.Text = en ? "System Diagnostics & Hardware Events" : "系统诊断与硬件事件流";
            BtnDiagCollapse.Content = en ? "Collapse" : "收起";
            Workspace.SetLanguage(en);
        }

        private void ApplySidebarVisibility(bool visible, bool persist)
        {
            _sidebarVisible = visible;
            SidebarColumn.Width = visible ? new GridLength(256) : new GridLength(0);
            SidebarPane.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            CollapsedBrandBar.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
            if (persist) _settings.Update(s => s.SidebarVisible = visible);
        }

        private void OpenFullOverlay(string section)
        {
            if (_settingsOverlay == null)
            {
                _settingsOverlay = new SettingsView(_runtime.RootScope, _settings, section);
                _settingsOverlay.BackRequested += CloseFullOverlay;
                FullScreenOverlayContent.Content = _settingsOverlay;
            }
            else
            {
                _settingsOverlay.SelectSection(section);
            }

            FullScreenOverlayLayer.Visibility = Visibility.Visible;
            AuraMotion.AnimateEntrance(FullScreenOverlayLayer, slideY: 6, durationMs: 160);
        }

        private void CloseFullOverlay()
        {
            if (FullScreenOverlayLayer.Visibility != Visibility.Visible) return;
            FullScreenOverlayLayer.Visibility = Visibility.Collapsed;
        }

        private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && FullScreenOverlayLayer.Visibility == Visibility.Visible)
            {
                CloseFullOverlay();
                e.Handled = true;
            }
        }

        private void UpdateStatusBar()
        {
            var plugins = _runtime.GetAllPlugins()
                .Where(p => p.Metadata == null || !PluginManagerService.IsHiddenRuntimeDependency(p.Metadata.Id, p.Metadata.Category))
                .ToList();
            int activePlugins = plugins.Count(p => p.State == PluginLifecycleState.Active);
            int openPanes = Workspace.Sessions.Count;
            int connectedPanes = Workspace.Sessions.Count(s => s.Status == PaneHealthStatus.Connected);
            double memMb = Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024.0);

            if (_settings.IsEnglish)
            {
                string gridTag = openPanes <= 4 ? "4-Grid" : (openPanes <= 6 ? "6-Grid" : "9-Grid");
                TxtStatusSummary.Text = $"Tools {activePlugins}/{plugins.Count}  ·  Windows {openPanes}/{DualModeWorkspaceControl.MaxOpenWindows}  ·  Connected {connectedPanes}  ·  {(LayoutMode == WorkspaceLayoutMode.Mdi ? $"Multi ({gridTag})" : "Tabs")}";
            }
            else
            {
                string gridTag = openPanes <= 4 ? "4宫格" : (openPanes <= 6 ? "6宫格" : "9宫格");
                TxtStatusSummary.Text = $"工具 {activePlugins}/{plugins.Count}  ·  窗口 {openPanes}/{DualModeWorkspaceControl.MaxOpenWindows}  ·  连接 {connectedPanes}  ·  {(LayoutMode == WorkspaceLayoutMode.Mdi ? $"多窗口 ({gridTag})" : "分页")}";
            }
            StatusFooterDot.Status = connectedPanes > 0 ? PaneHealthStatus.Connected : PaneHealthStatus.Idle;
            TxtMemStatus.Text = $"{memMb:F1} MB  ·  ABI v{_runtime.ContractApiVersion}";
        }

        private static int CategoryWeight(string cat)
        {
            switch ((cat ?? string.Empty).ToLowerInvariant())
            {
                case "comm": return 1;
                case "network": return 2;
                case "modbus": return 3;
                case "plc": return 4;
                default: return 9;
            }
        }

        private string CategoryLabel(string cat)
        {
            if (string.IsNullOrWhiteSpace(cat)) return _settings.IsEnglish ? "Tools" : "工具";
            bool en = _settings.IsEnglish;
            switch (cat.Trim().ToLowerInvariant())
            {
                case "comm": return en ? "Communication" : "通讯";
                case "network": return en ? "Discovery" : "检索";
                case "modbus": return "Modbus";
                case "plc": return "PLC";
                default: return cat.Trim();
            }
        }

        private void OnSwitchToTabs(object sender, RoutedEventArgs e) => SetLayoutMode(WorkspaceLayoutMode.Tabs);
        private void OnSwitchToMdi(object sender, RoutedEventArgs e) => SetLayoutMode(WorkspaceLayoutMode.Mdi);
        private void OnTileGrid(object sender, RoutedEventArgs e) => ArrangeMdi(MdiArrangeMode.TileGrid);
        private void OnToggleSidebarClick(object sender, RoutedEventArgs e) => ApplySidebarVisibility(!_sidebarVisible, persist: true);
        private void OnOpenNetworkCenterClick(object sender, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "control.exe",
                    Arguments = "/name Microsoft.NetworkAndSharingCenter",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                Notify("打开失败", ex.Message, PaneHealthStatus.Faulted);
            }
        }

        private void OnOpenNetworkAdaptersClick(object sender, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "ncpa.cpl",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                Notify("打开失败", ex.Message, PaneHealthStatus.Faulted);
            }
        }

        private void OnOpenSettingsClick(object sender, RoutedEventArgs e) => OpenFullOverlay("general");
        private void OnOpenHelpClick(object sender, RoutedEventArgs e) => OpenFullOverlay("help");

        private void OnToggleDiagnosticsClick(object sender, RoutedEventArgs e) => ToggleDiagnosticsDrawer();

        private void ToggleDiagnosticsDrawer()
        {
            _drawerOpen = !_drawerOpen;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            DiagnosticsDrawer.BeginAnimation(HeightProperty,
                new DoubleAnimation(_drawerOpen ? 185 : 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        }

        public bool RequestSafeRestart(string stagedHostUpdateDir = null)
        {
            var active = Workspace.GetActiveConnectedSessions().ToList();
            foreach (var d in _detachedWindows)
            {
                if (DualModeWorkspaceControl.IsSessionActive(d.Session))
                    active.Add(d.Session);
            }

            if (active.Count > 0)
            {
                var names = string.Join("、", active.Take(4).Select(s => s.HeaderDisplay));
                string title = stagedHostUpdateDir != null ? "框架升级确认" : "重启生效确认";
                string msg = stagedHostUpdateDir != null
                    ? $"当前有 {active.Count} 个窗口正在连接（{names}）。\n\n升级框架将安全断开所有连接、更新核心程序并自动重启（已安装工具与配置不变），是否继续？"
                    : $"当前有 {active.Count} 个窗口正在连接（{names}）。\n\n重启主程序以应用工具更新前将安全断开所有连接，是否继续？";
                if (MessageBox.Show(this, msg, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                    return false;
            }

            _bypassClosingConfirm = true;
            foreach (var d in _detachedWindows.ToList())
            {
                try { d.Session.Dispose(); } catch { }
                try { d.HostWin.Close(); } catch { }
            }
            _detachedWindows.Clear();
            Workspace.CloseAllSessionsImmediate();

            try
            {
                if (!string.IsNullOrWhiteSpace(stagedHostUpdateDir))
                {
                    if (_runtime.RootScope.TryGet<IPluginManagerService>(ServiceKeys.PluginManager, out var pm) && pm is PluginManagerService concrete)
                    {
                        concrete.LaunchHostUpdaterScript(stagedHostUpdateDir, Process.GetCurrentProcess().Id);
                    }
                }
                else
                {
                    string exePath = Process.GetCurrentProcess().MainModule?.FileName;
                    if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = exePath,
                            WorkingDirectory = Path.GetDirectoryName(exePath)
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                _bypassClosingConfirm = false;
                MessageBox.Show(this, $"重启失败：{ex.Message}", "502速连", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }

            Application.Current.Shutdown();
            return true;
        }

        private void OnMainWindowClosing(object sender, CancelEventArgs e)
        {
            if (_bypassClosingConfirm)
            {
                Workspace.CloseAllSessionsImmediate();
                return;
            }
            var active = Workspace.GetActiveConnectedSessions().ToList();
            foreach (var d in _detachedWindows)
            {
                if (DualModeWorkspaceControl.IsSessionActive(d.Session))
                    active.Add(d.Session);
            }
            if (active.Count > 0)
            {
                var names = string.Join("、", active.Take(4).Select(s => s.HeaderDisplay));
                if (active.Count > 4)
                    names += _settings.IsEnglish ? $" and {active.Count - 4} more" : $" 等 {active.Count} 个窗口";

                string title = _settings.IsEnglish ? "Confirm Exit" : "退出确认";
                string msg = _settings.IsEnglish
                    ? $"{active.Count} window(s) are currently connected or listening ({names}).\n\nExiting will immediately disconnect all links and release COM/network ports. Continue?"
                    : $"当前仍有 {active.Count} 个窗口处于连接或监听状态（{names}）。\n\n退出软件前将自动断开所有连接并释放占用的串口与网络端口，是否确认退出？";

                var res = MessageBox.Show(this, msg, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (res != MessageBoxResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
            }

            _logger.Log(LogLevel.Info, "Host", "正在断开全部活动连接并释放占用端口...");
            foreach (var d in _detachedWindows.ToList())
            {
                try { d.Session.Dispose(); } catch { }
                try { d.HostWin.Close(); } catch { }
            }
            _detachedWindows.Clear();
            Workspace.CloseAllSessionsImmediate();
        }

        private void OnWinMinClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        private void OnWinMaxClick(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        private void OnWinCloseClick(object sender, RoutedEventArgs e) => Close();
    }
}
