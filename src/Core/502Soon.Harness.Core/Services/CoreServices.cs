using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Soon502.Harness.Abstractions;
using Soon502.Harness.Core.Resilience;
using Soon502.Harness.Core.Runtime;

namespace Soon502.Harness.Core.Services
{
    public sealed class NewtonsoftJsonSerializer : IJsonSerializer
    {
        private static readonly JsonSerializerSettings IndentedSettings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Ignore
        };

        private static readonly JsonSerializerSettings CompactSettings = new JsonSerializerSettings
        {
            Formatting = Formatting.None,
            NullValueHandling = NullValueHandling.Ignore
        };

        public string Serialize(object value, bool indented = true)
        {
            return JsonConvert.SerializeObject(value, indented ? IndentedSettings : CompactSettings);
        }

        public T Deserialize<T>(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return default;
            return JsonConvert.DeserializeObject<T>(json);
        }
    }

    public sealed class InMemoryLogService : ILogService
    {
        private readonly BoundedRingBuffer<LogEntry> _entries = new BoundedRingBuffer<LogEntry>(2000);
        public event Action<LogEntry> EntryAdded;

        public void Log(LogLevel level, string source, string message, Exception ex = null)
        {
            var entry = new LogEntry
            {
                Timestamp = DateTime.Now,
                Level = level,
                Source = source ?? "System",
                Message = message ?? ex?.Message ?? string.Empty,
                Detail = ex?.ToString()
            };
            _entries.Add(entry);
            try
            {
                EntryAdded?.Invoke(entry);
            }
            catch
            {
            }
        }

        public IReadOnlyList<LogEntry> GetRecentEntries(int maxCount = 300)
        {
            var all = _entries.Snapshot();
            if (all.Count <= maxCount) return all;
            return all.Skip(all.Count - maxCount).ToList();
        }
    }

    public sealed class FileProfileStoreService : IProfileStoreService
    {
        private readonly string _configRoot;
        private readonly IJsonSerializer _json;
        private readonly object _sync = new object();

        public FileProfileStoreService(string configRoot, IJsonSerializer json)
        {
            _configRoot = configRoot;
            _json = json;
            Directory.CreateDirectory(_configRoot);
        }

        public T Load<T>(string profileKey, T defaultValue = default)
        {
            var path = GetPath(profileKey);
            lock (_sync)
            {
                try
                {
                    if (!File.Exists(path)) return defaultValue;
                    var text = File.ReadAllText(path, Encoding.UTF8);
                    var value = _json.Deserialize<T>(text);
                    return value != null ? value : defaultValue;
                }
                catch
                {
                    return defaultValue;
                }
            }
        }

        public void Save<T>(string profileKey, T value)
        {
            var path = GetPath(profileKey);
            lock (_sync)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    var tmp = path + ".tmp";
                    File.WriteAllText(tmp, _json.Serialize(value, true), Encoding.UTF8);
                    if (File.Exists(path)) File.Delete(path);
                    File.Move(tmp, path);
                }
                catch
                {
                }
            }
        }

        public string GetPluginDataDirectory(string pluginId)
        {
            var safe = Sanitize(pluginId ?? "default");
            var dir = Path.Combine(_configRoot, "plugin-data", safe);
            Directory.CreateDirectory(dir);
            return dir;
        }

        private string GetPath(string key) => Path.Combine(_configRoot, Sanitize(key) + ".json");

        private static string Sanitize(string input)
        {
            var sb = new StringBuilder(input.Length);
            foreach (char c in input)
            {
                sb.Append(char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_' ? c : '_');
            }
            return sb.ToString();
        }
    }

    public sealed class WindowsNetworkInterfaceService : INetworkInterfaceService, IDisposable
    {
        private bool _disposed;
        public event Action InterfacesChanged;

        public WindowsNetworkInterfaceService()
        {
            NetworkChange.NetworkAddressChanged += OnNetworkChanged;
            NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
        }

        private void OnNetworkChanged(object sender, EventArgs e) => SafeRaise();
        private void OnNetworkAvailabilityChanged(object sender, NetworkAvailabilityEventArgs e) => SafeRaise();

        private void SafeRaise()
        {
            try { InterfacesChanged?.Invoke(); } catch { }
        }

        public IReadOnlyList<NicInfo> GetActiveIpv4Interfaces(bool includeLoopback = true)
        {
            var list = new List<NicInfo>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    bool isLoopback = ni.NetworkInterfaceType == NetworkInterfaceType.Loopback;
                    if (isLoopback && !includeLoopback) continue;
                    if (ni.OperationalStatus != OperationalStatus.Up && !isLoopback) continue;

                    var props = ni.GetIPProperties();
                    var gateway = props.GatewayAddresses
                        .FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork)?.Address?.ToString() ?? string.Empty;

                    string mac = string.Empty;
                    try
                    {
                        var bytes = ni.GetPhysicalAddress()?.GetAddressBytes();
                        if (bytes != null && bytes.Length == 6)
                            mac = string.Join(":", bytes.Select(b => b.ToString("X2")));
                    }
                    catch { }

                    foreach (var ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;

                        list.Add(new NicInfo
                        {
                            Id = ni.Id,
                            Name = ni.Name,
                            Description = ni.Description,
                            IpAddress = ua.Address.ToString(),
                            SubnetMask = ua.IPv4Mask?.ToString() ?? "255.255.255.0",
                            Gateway = gateway,
                            MacAddress = mac,
                            InterfaceType = ni.NetworkInterfaceType.ToString(),
                            IsUp = ni.OperationalStatus == OperationalStatus.Up,
                            IsLoopback = isLoopback
                        });
                    }
                }
            }
            catch
            {
            }

            return list.OrderBy(n => n.IsLoopback ? 1 : 0).ThenBy(n => n.Name).ToList();
        }

        public string SuggestScanRange(NicInfo nic)
        {
            if (nic == null || string.IsNullOrWhiteSpace(nic.IpAddress) || !IPAddress.TryParse(nic.IpAddress, out var ip))
                return "192.168.1.1-254";

            var bytes = ip.GetAddressBytes();
            if (bytes.Length != 4) return "192.168.1.1-254";
            return $"{bytes[0]}.{bytes[1]}.{bytes[2]}.1-254";
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
            NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
        }
    }

    public sealed class DefaultToolRegistry : IToolRegistry
    {
        private readonly ConcurrentDictionary<string, ToolDefinition> _tools = new ConcurrentDictionary<string, ToolDefinition>(StringComparer.OrdinalIgnoreCase);

        public IDisposable RegisterTool(ToolDefinition tool)
        {
            if (tool == null || string.IsNullOrWhiteSpace(tool.Name))
                throw new ArgumentException("Tool name is required.");

            _tools[tool.Name] = tool;
            return new ActionDisposable(() => _tools.TryRemove(tool.Name, out _));
        }

        public IReadOnlyList<ToolDefinition> GetTools() => _tools.Values.OrderBy(t => t.Name).ToList();

        public Task<object> InvokeAsync(string toolName, IDictionary<string, object> args = null, CancellationToken ct = default)
        {
            if (!_tools.TryGetValue(toolName, out var def) || def.Handler == null)
                throw new KeyNotFoundException($"Tool '{toolName}' is not registered.");
            return def.Handler(args ?? new Dictionary<string, object>(), ct);
        }
    }
}
