using System;
using System.Collections.Generic;

namespace Soon502.Harness.Abstractions
{
    public sealed class PluginMetadata
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Version { get; set; } = "1.0.0";
        public string ContractApiVersion { get; set; } = "1.0";
        public string MinHostVersion { get; set; } = "1.0.0";
        public string Category { get; set; } = "general";
        public string Author { get; set; } = "502Soon";
        public string Description { get; set; } = string.Empty;
        public string IconGlyph { get; set; } = "PUZZLE";
        public bool IsBuiltin { get; set; }
        public IDictionary<string, object> Properties { get; } = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class PluginManifest
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Version { get; set; } = "1.0.0";
        public string ContractApiVersion { get; set; } = "1.0";
        public string MinHostVersion { get; set; } = "1.0.0";
        public string Category { get; set; } = "general";
        public string Author { get; set; } = "502Soon";
        public string Description { get; set; } = string.Empty;
        public string IconGlyph { get; set; } = "PUZZLE";
        public string EntryAssembly { get; set; }
        public string EntryType { get; set; }
        public List<string> Dependencies { get; set; } = new List<string>();
        public Dictionary<string, object> Properties { get; set; } = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
    }

    public enum PluginLifecycleState
    {
        Discovered = 0,
        WaitingDependencies = 1,
        Active = 2,
        Disabled = 3,
        Incompatible = 4,
        Faulted = 5
    }

    public interface IHarnessPlugin
    {
        PluginMetadata Metadata { get; }

        IReadOnlyList<string> Inject { get; }

        void Apply(IHarnessContext ctx);
    }

    public interface IHarnessContext
    {
        string ScopeId { get; }
        string OwnerPluginId { get; }
        Version HostVersion { get; }
        Version ContractApiVersion { get; }

        void Provide<TService>(string key, TService instance) where TService : class;

        TService Get<TService>(string key) where TService : class;

        bool TryGet<TService>(string key, out TService instance) where TService : class;

        IDisposable Effect(Action disposer, string description = null);

        IDisposable On<TEvent>(Action<TEvent> handler);

        void Emit<TEvent>(TEvent evt);

        IHarnessContext Fork(string scopeName);

        void DisposeScope();
    }

    public static class ServiceKeys
    {
        public const string Workbench = "workbench";
        public const string NetworkInterfaces = "nic";
        public const string HardwareWatchdog = "hardware-watchdog";
        public const string Logger = "logger";
        public const string ProfileStore = "profile-store";
        public const string Json = "json";
        public const string PluginManager = "plugin-manager";
        public const string ToolRegistry = "tool-registry";
        public const string Theme = "theme";
        public const string PlcWorkbench = "plc-workbench";
        public const string TagBus = "tag-bus";
    }
}
