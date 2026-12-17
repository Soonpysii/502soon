using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Soon502.Harness.Abstractions
{
    public enum WorkspaceLayoutMode
    {
        Tabs = 0,
        Mdi = 1
    }

    public enum MdiArrangeMode
    {
        TileHorizontal = 0,
        TileVertical = 1,
        TileGrid = 2,
        Cascade = 3
    }

    public enum PaneHealthStatus
    {
        Idle = 0,
        Connected = 1,
        Warning = 2,
        Reconnecting = 3,
        Faulted = 4
    }

    public sealed class WindowSizeHint
    {
        public double Width { get; set; } = 820;
        public double Height { get; set; } = 560;
        public double MinWidth { get; set; } = 420;
        public double MinHeight { get; set; } = 300;
    }

    public sealed class WindowOpenRequest
    {
        public string WindowTypeId { get; set; }
        public string CustomTitle { get; set; }
        public bool ForceNewInstance { get; set; }
        public IDictionary<string, object> Parameters { get; } = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        public T GetParam<T>(string key, T fallback = default)
        {
            if (Parameters.TryGetValue(key, out var val) && val is T typed)
                return typed;
            return fallback;
        }
    }

    public interface IWindowDescriptor
    {
        string TypeId { get; }
        string Title { get; }
        string Category { get; }
        string IconGlyph { get; }
        int Order { get; }
        bool AllowMultipleInstances { get; }
        WindowSizeHint DefaultSize { get; }

        object CreateView(IHarnessContext windowScope, WindowOpenRequest request);
    }

    public interface IPaneController
    {
        string InstanceId { get; }
        void SetTitle(string title);
        void SetSubtitle(string subtitle);
        void SetStatus(PaneHealthStatus status, string tooltip = null);
        void ReportFault(Exception ex, string contextMessage = null);
    }

    public sealed class ContextActionContribution
    {
        public string ActionId { get; set; }
        public string TargetGroup { get; set; } = "device.endpoint";
        public string Title { get; set; }
        public string IconGlyph { get; set; }
        public int Order { get; set; } = 100;
        public Action<IDictionary<string, object>> Execute { get; set; }
    }

    public interface IWorkbenchService
    {
        WorkspaceLayoutMode LayoutMode { get; }
        event Action<WorkspaceLayoutMode> LayoutModeChanged;

        IDisposable RegisterWindow(IWindowDescriptor descriptor);
        IDisposable RegisterContextAction(ContextActionContribution action);

        IReadOnlyList<IWindowDescriptor> GetWindows();
        IReadOnlyList<ContextActionContribution> GetContextActions(string targetGroup);

        string OpenWindow(WindowOpenRequest request);
        void CloseWindow(string instanceId);
        void SetLayoutMode(WorkspaceLayoutMode mode);
        void ArrangeMdi(MdiArrangeMode mode);
        void Notify(string title, string message, PaneHealthStatus level = PaneHealthStatus.Idle);
    }

    public sealed class NicInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string IpAddress { get; set; }
        public string SubnetMask { get; set; }
        public string Gateway { get; set; }
        public string MacAddress { get; set; }
        public string InterfaceType { get; set; }
        public bool IsUp { get; set; }
        public bool IsLoopback { get; set; }

        public string DisplayText => string.IsNullOrEmpty(IpAddress)
            ? $"{Name} ({Description})"
            : $"{IpAddress}  ·  {Name}";

        public override string ToString() => DisplayText;
    }

    public interface INetworkInterfaceService
    {
        IReadOnlyList<NicInfo> GetActiveIpv4Interfaces(bool includeLoopback = true);
        string SuggestScanRange(NicInfo nic);
        event Action InterfacesChanged;
    }

    public sealed class SerialPortDescriptor
    {
        public string PortName { get; set; }
        public string FriendlyName { get; set; }
        public string DisplayText => string.IsNullOrEmpty(FriendlyName) ? PortName : $"{PortName} - {FriendlyName}";
        public override string ToString() => DisplayText;
    }

    public interface IHardwareWatchdogService
    {
        IReadOnlyList<SerialPortDescriptor> GetSerialPorts();
        event Action<HardwareChangedEvent> HardwareChanged;
    }

    public enum LogLevel
    {
        Debug = 0,
        Info = 1,
        Warn = 2,
        Error = 3
    }

    public sealed class LogEntry
    {
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public LogLevel Level { get; set; }
        public string Source { get; set; }
        public string Message { get; set; }
        public string Detail { get; set; }
    }

    public interface ILogService
    {
        void Log(LogLevel level, string source, string message, Exception ex = null);
        IReadOnlyList<LogEntry> GetRecentEntries(int maxCount = 300);
        event Action<LogEntry> EntryAdded;
    }

    public interface IJsonSerializer
    {
        string Serialize(object value, bool indented = true);
        T Deserialize<T>(string json);
    }

    public interface IProfileStoreService
    {
        T Load<T>(string profileKey, T defaultValue = default);
        void Save<T>(string profileKey, T value);
        string GetPluginDataDirectory(string pluginId);
    }

    public interface IThemeService
    {
        bool IsDark { get; }
        void SetTheme(bool dark);
        event Action<bool> ThemeChanged;
    }

    public sealed class ToolDefinition
    {
        public string Name { get; set; }
        public string PluginId { get; set; }
        public string Description { get; set; }
        public Func<IDictionary<string, object>, CancellationToken, Task<object>> Handler { get; set; }
    }

    public interface IToolRegistry
    {
        IDisposable RegisterTool(ToolDefinition tool);
        IReadOnlyList<ToolDefinition> GetTools();
        Task<object> InvokeAsync(string toolName, IDictionary<string, object> args = null, CancellationToken ct = default);
    }
}
