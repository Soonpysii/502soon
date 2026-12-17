using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using Soon502.Harness.Abstractions;
using Soon502.Harness.Core.Runtime;
using Soon502.UI.Kit;

namespace Soon502.Host.Workbench
{
    public sealed class WorkspacePaneSession : INotifyPropertyChanged, IPaneController, IDisposable
    {
        private static readonly (string LightBg, string DarkBg, string Accent)[] HeaderPalettes =
        {
            ("#FDF2EA", "#28211B", "#D96B27"),
            ("#ECF8F1", "#1B2821", "#2F9E66"),
            ("#EDF5FD", "#1B232D", "#3B82F6"),
            ("#F4F0FC", "#241E2E", "#8B5CF6"),
            ("#FDF8E8", "#2B2618", "#D97706"),
            ("#FDF0F3", "#2D1D22", "#E11D48"),
            ("#ECF8F8", "#1A2828", "#0D9488"),
            ("#EFF1FD", "#1E2130", "#4F46E5"),
            ("#F2F7EC", "#20281B", "#65A30D")
        };

        private string _title;
        private string _subtitle;
        private PaneHealthStatus _status = PaneHealthStatus.Idle;
        private string _statusTooltip;
        private bool _isMinimized;
        private bool _isMaximized;
        private bool _isActive;
        private Rect _floatingBounds;
        private bool _disposed;

        public string InstanceId { get; }
        public string WindowTypeId { get; }
        public string Category { get; }
        public string IconGlyph { get; }
        public int SequenceNumber { get; }
        public int PaletteIndex { get; }
        public IWindowDescriptor Descriptor { get; }
        public PluginScope WindowScope { get; }
        public PluginFaultBoundary Boundary { get; }

        public string Title
        {
            get => _title;
            set { if (_title != value) { _title = value; OnPropertyChanged(); OnPropertyChanged(nameof(HeaderDisplay)); } }
        }

        public string Subtitle
        {
            get => _subtitle;
            set { if (_subtitle != value) { _subtitle = value; OnPropertyChanged(); OnPropertyChanged(nameof(HeaderDisplay)); } }
        }

        public string HeaderDisplay => string.IsNullOrWhiteSpace(Subtitle) ? Title : $"{Title} · {Subtitle}";

        public PaneHealthStatus Status
        {
            get => _status;
            set
            {
                if (_status != value)
                {
                    _status = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(StatusBrush));
                }
            }
        }

        public string StatusTooltip
        {
            get => _statusTooltip;
            set { if (_statusTooltip != value) { _statusTooltip = value; OnPropertyChanged(); } }
        }

        public Brush TitleBarBackgroundBrush
        {
            get
            {
                var p = HeaderPalettes[Math.Abs(PaletteIndex) % HeaderPalettes.Length];
                bool isDark = IsDarkThemeActive();
                return new SolidColorBrush((Color)ColorConverter.ConvertFromString(isDark ? p.DarkBg : p.LightBg));
            }
        }

        public Brush TitleAccentBrush
        {
            get
            {
                var p = HeaderPalettes[Math.Abs(PaletteIndex) % HeaderPalettes.Length];
                return new SolidColorBrush((Color)ColorConverter.ConvertFromString(p.Accent));
            }
        }

        public Brush StatusBrush
        {
            get
            {
                string key;
                switch (Status)
                {
                    case PaneHealthStatus.Connected: key = "Soon502.Brush.Success"; break;
                    case PaneHealthStatus.Warning:
                    case PaneHealthStatus.Reconnecting: key = "Soon502.Brush.Warning"; break;
                    case PaneHealthStatus.Faulted: key = "Soon502.Brush.Danger"; break;
                    default: key = "Soon502.Brush.TextMuted"; break;
                }
                return Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
            }
        }

        public bool IsMinimized
        {
            get => _isMinimized;
            set { if (_isMinimized != value) { _isMinimized = value; OnPropertyChanged(); } }
        }

        public bool IsMaximized
        {
            get => _isMaximized;
            set { if (_isMaximized != value) { _isMaximized = value; OnPropertyChanged(); } }
        }

        public bool IsActive
        {
            get => _isActive;
            set { if (_isActive != value) { _isActive = value; OnPropertyChanged(); } }
        }

        public Rect FloatingBounds
        {
            get => _floatingBounds;
            set { if (_floatingBounds != value) { _floatingBounds = value; OnPropertyChanged(); } }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        public event Action<WorkspacePaneSession, Exception> FaultReported;

        public WorkspacePaneSession(
            IWindowDescriptor descriptor,
            PluginScope windowScope,
            WindowOpenRequest request,
            Rect initialBounds,
            int sequenceNumber,
            int paletteIndex)
        {
            Descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
            WindowScope = windowScope ?? throw new ArgumentNullException(nameof(windowScope));
            InstanceId = Guid.NewGuid().ToString("N").Substring(0, 10);
            WindowTypeId = descriptor.TypeId;
            Category = descriptor.Category ?? "general";
            IconGlyph = descriptor.IconGlyph ?? "◆";
            SequenceNumber = sequenceNumber;
            PaletteIndex = paletteIndex;

            string baseTitle = string.IsNullOrWhiteSpace(request?.CustomTitle) ? descriptor.Title : request.CustomTitle;
            _title = descriptor.AllowMultipleInstances ? $"{baseTitle} #{sequenceNumber}" : baseTitle;
            _floatingBounds = initialBounds;

            WindowScope.ProvideLocal<IPaneController>(ContextExtensions.PaneControllerKey, this);

            Boundary = new PluginFaultBoundary(
                _title,
                () =>
                {
                    var viewObj = descriptor.CreateView(WindowScope, request ?? new WindowOpenRequest { WindowTypeId = descriptor.TypeId });
                    if (viewObj is UIElement el) return el;
                    throw new InvalidOperationException($"插件 '{descriptor.TypeId}' 返回的视图不是 WPF UIElement。");
                },
                ex =>
                {
                    SetStatus(PaneHealthStatus.Faulted, ex?.Message);
                    FaultReported?.Invoke(this, ex);
                });
        }

        private static bool IsDarkThemeActive()
        {
            if (Application.Current?.TryFindResource("Soon502.Color.Canvas") is Color c)
            {
                return (c.R * 0.299 + c.G * 0.587 + c.B * 0.114) < 128;
            }
            return false;
        }

        public void SetTitle(string title) => RunOnUi(() => Title = title);
        public void SetSubtitle(string subtitle) => RunOnUi(() => Subtitle = subtitle);
        public void SetStatus(PaneHealthStatus status, string tooltip = null) => RunOnUi(() =>
        {
            Status = status;
            if (tooltip != null) StatusTooltip = tooltip;
        });

        public void ReportFault(Exception ex, string contextMessage = null)
        {
            RunOnUi(() =>
            {
                SetStatus(PaneHealthStatus.Faulted, ex?.Message);
                Boundary.TripFault(ex, contextMessage ?? "插件运行时故障已隔离");
                FaultReported?.Invoke(this, ex);
            });
        }

        public void RefreshThemeBrushes()
        {
            OnPropertyChanged(nameof(StatusBrush));
            OnPropertyChanged(nameof(TitleBarBackgroundBrush));
            OnPropertyChanged(nameof(TitleAccentBrush));
        }

        private static void RunOnUi(Action action)
        {
            var disp = Application.Current?.Dispatcher;
            if (disp == null || disp.CheckAccess()) action();
            else disp.BeginInvoke(action);
        }

        private void OnPropertyChanged([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            WindowScope.Dispose();
        }
    }
}
