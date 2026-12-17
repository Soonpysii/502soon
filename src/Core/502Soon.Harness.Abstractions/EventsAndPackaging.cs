using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Soon502.Harness.Abstractions
{
    public enum HardwareChangeKind
    {
        SerialPortArrived = 0,
        SerialPortRemoved = 1,
        NetworkChanged = 2
    }

    public sealed class HardwareChangedEvent
    {
        public HardwareChangeKind Kind { get; set; }
        public string DeviceName { get; set; }
        public string Detail { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.Now;
    }

    public sealed class BridgeFrameEvent
    {
        public string ChannelId { get; set; }
        public string SourceKind { get; set; }
        public string SourceInstanceId { get; set; }
        public byte[] Payload { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.Now;
    }

    public sealed class PluginStateChangedEvent
    {
        public string PluginId { get; set; }
        public PluginLifecycleState State { get; set; }
        public string Message { get; set; }
    }

    public sealed class PluginRuntimeInfo
    {
        public PluginMetadata Metadata { get; set; }
        public PluginLifecycleState State { get; set; }
        public IReadOnlyList<string> MissingDependencies { get; set; } = Array.Empty<string>();
        public IReadOnlyList<string> DeclaredDependencies { get; set; } = Array.Empty<string>();
        public int ActiveEffectCount { get; set; }
        public string InstallPath { get; set; }
        public string LastError { get; set; }
        public bool IsEnabled { get; set; }
        public bool IsBuiltin { get; set; }
    }

    public sealed class RegistryPluginEntry
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Version { get; set; }
        public string ContractApiVersion { get; set; } = "1.0";
        public string MinHostVersion { get; set; } = "1.0.0";
        public string Category { get; set; } = "general";
        public string Summary { get; set; }
        public string Author { get; set; } = "502Soon";
        public string IconGlyph { get; set; } = "PUZZLE";
        public List<string> Dependencies { get; set; } = new List<string>();
        public string DownloadUrl { get; set; }
        public string Sha256 { get; set; }
        public long SizeBytes { get; set; }
    }

    public sealed class RegistryIndex
    {
        public int SchemaVersion { get; set; } = 1;
        public string ContractApiVersion { get; set; } = "1.0";
        public string UpdatedAt { get; set; }
        public string HostLatestVersion { get; set; }
        public string HostContractApiVersion { get; set; }
        public string HostDownloadUrl { get; set; }
        public string HostSha256 { get; set; }
        public long HostSizeBytes { get; set; }
        public string HostReleaseNotes { get; set; }
        public List<RegistryPluginEntry> Plugins { get; set; } = new List<RegistryPluginEntry>();
    }

    public sealed class PluginInstallProgress
    {
        public string PluginId { get; set; }
        public string Stage { get; set; }
        public double Percent { get; set; }
    }

    public interface IPluginManagerService
    {
        string RegistryUrl { get; set; }
        IReadOnlyList<PluginRuntimeInfo> GetInstalledPlugins();
        Task<RegistryIndex> FetchRegistryAsync(CancellationToken ct = default);
        Task<PluginRuntimeInfo> InstallFromRegistryAsync(string pluginId, IProgress<PluginInstallProgress> progress = null, CancellationToken ct = default);
        Task<PluginRuntimeInfo> InstallFromPackageFileAsync(string spkgPath, CancellationToken ct = default);
        void SetPluginEnabled(string pluginId, bool enabled);
        void UninstallPlugin(string pluginId);
        event Action PluginsChanged;
    }

    public static class ContextExtensions
    {
        public const string PaneControllerKey = "__pane-controller";

        public static IPaneController GetPaneController(this IHarnessContext scope)
        {
            if (scope != null && scope.TryGet<IPaneController>(PaneControllerKey, out var ctrl))
                return ctrl;
            return null;
        }
    }
}
