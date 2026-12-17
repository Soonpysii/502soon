using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Soon502.Harness.Abstractions;
using Soon502.Harness.Core.Runtime;

namespace Soon502.Harness.Core.Packaging
{
    public sealed class PluginStoreConfig
    {
        public const string DefaultPlaceholderUrl = "https://soonpysii.com/registry.json";
        public string RegistryUrl { get; set; } = string.Empty;
        public Dictionary<string, bool> EnabledStates { get; set; } = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> ActiveVersions { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class HostUpdateInfo
    {
        public string CurrentVersion { get; set; }
        public string LatestVersion { get; set; }
        public string ContractApiVersion { get; set; }
        public string DownloadUrl { get; set; }
        public string Sha256 { get; set; }
        public long SizeBytes { get; set; }
        public string ReleaseNotes { get; set; }
        public bool HasUpdate { get; set; }
    }

    public sealed class PluginManagerService : IPluginManagerService, IDisposable
    {
        private const string StoreConfigKey = "plugins";
        private const string PendingCleanupKey = "pending-cleanup";

        private readonly HarnessRuntime _runtime;
        private readonly IJsonSerializer _json;
        private readonly IProfileStoreService _store;
        private readonly ILogService _logger;
        private readonly string _builtinPluginsDir;
        private readonly string _installedPluginsDir;
        private readonly HttpClient _http;

        private readonly ConcurrentBag<string> _probeDirectories = new ConcurrentBag<string>();
        private readonly ConcurrentDictionary<string, Assembly> _loadedAssemblies = new ConcurrentDictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, Assembly> _activeAssembliesByName = new ConcurrentDictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
        private readonly string _appBaseDir;
        private readonly object _sync = new object();
        private PluginStoreConfig _config;
        private bool _disposed;

        private static readonly HashSet<string> CoreDefaultToolIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "502soon.plugin.serial",
            "502soon.plugin.network"
        };

        private static readonly HashSet<string> HiddenRuntimeDependencyIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "502soon.core.host",
            "502soon.plugin.plc-core"
        };

        public static bool IsCoreDefaultTool(string pluginId) =>
            !string.IsNullOrWhiteSpace(pluginId) && CoreDefaultToolIds.Contains(pluginId);

        public static bool IsHiddenRuntimeDependency(string pluginId, string category = null) =>
            (!string.IsNullOrWhiteSpace(pluginId) && HiddenRuntimeDependencyIds.Contains(pluginId)) ||
            string.Equals(category, "runtime", StringComparison.OrdinalIgnoreCase);

        public Version HostVersion => _runtime.HostVersion;
        public Version ContractApiVersion => _runtime.ContractApiVersion;
        public Func<IReadOnlyList<string>, IReadOnlyList<string>> GetOpenWindowsForPlugins { get; set; }

        public IReadOnlyList<string> GetActiveWindowsBlockingPlugin(string pluginId)
        {
            if (string.IsNullOrWhiteSpace(pluginId) || GetOpenWindowsForPlugins == null)
                return Array.Empty<string>();
            var affected = _runtime.GetAffectedPluginIds(pluginId);
            return GetOpenWindowsForPlugins(affected) ?? Array.Empty<string>();
        }

        public void EnsurePluginNotInUse(string pluginId, string actionLabel)
        {
            var open = GetActiveWindowsBlockingPlugin(pluginId);
            if (open != null && open.Count > 0)
            {
                string list = string.Join("、", open.Take(4));
                if (open.Count > 4) list += $" 等 {open.Count} 个窗口";
                throw new InvalidOperationException($"该工具正在使用中（已打开窗口：{list}），请先关闭相关窗口后再{actionLabel}。");
            }
        }

        public bool IsPluginCompatible(string contractApiVersion, string minHostVersion, out string reason) =>
            _runtime.IsCompatible(contractApiVersion, minHostVersion, out reason);

        public event Action PluginsChanged;

        public string RegistryUrl
        {
            get => _config.RegistryUrl;
            set
            {
                _config.RegistryUrl = value ?? string.Empty;
                _store.Save(StoreConfigKey, _config);
            }
        }

        public PluginManagerService(
            HarnessRuntime runtime,
            IJsonSerializer json,
            IProfileStoreService store,
            ILogService logger,
            string appBaseDir)
        {
            _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
            _json = json ?? throw new ArgumentNullException(nameof(json));
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _logger = logger;

            _builtinPluginsDir = Path.Combine(appBaseDir, "builtin-plugins");
            _installedPluginsDir = Path.Combine(appBaseDir, "plugins");
            _appBaseDir = appBaseDir;
            Directory.CreateDirectory(_builtinPluginsDir);
            Directory.CreateDirectory(_installedPluginsDir);

            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }

            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("502Soon/1.0 (.NET4.8)");

            _config = _store.Load(StoreConfigKey, new PluginStoreConfig()) ?? new PluginStoreConfig();
            var devLocalRegistry = FindDevLocalRegistry(appBaseDir);
            if (string.IsNullOrWhiteSpace(_config.RegistryUrl) ||
                (devLocalRegistry != null && string.Equals(_config.RegistryUrl.Trim(), PluginStoreConfig.DefaultPlaceholderUrl, StringComparison.OrdinalIgnoreCase)))
            {
                _config.RegistryUrl = devLocalRegistry ?? PluginStoreConfig.DefaultPlaceholderUrl;
            }

            AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
            _runtime.RuntimeChanged += () => SafeRaisePluginsChanged();

            RunPendingCleanups();
        }

        private static string FindDevLocalRegistry(string appBaseDir)
        {
            try
            {
                var dir = new DirectoryInfo(appBaseDir);
                for (int i = 0; i < 6 && dir != null; i++)
                {
                    var candidate = Path.Combine(dir.FullName, "website", "registry.json");
                    if (File.Exists(candidate))
                        return new Uri(candidate).AbsoluteUri;
                    dir = dir.Parent;
                }
            }
            catch { }
            return null;
        }

        private void RunPendingCleanups()
        {
            var pending = _store.Load<List<string>>(PendingCleanupKey, new List<string>());
            if (pending == null || pending.Count == 0) return;

            var remaining = new List<string>();
            foreach (var dir in pending.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    if (Directory.Exists(dir))
                    {
                        Directory.Delete(dir, true);
                        _logger?.Log(LogLevel.Info, "PluginManager", $"已清理旧版本插件目录: {dir}");
                    }
                }
                catch
                {
                    remaining.Add(dir);
                }
            }
            _store.Save(PendingCleanupKey, remaining);
        }

        private void EnqueuePendingCleanup(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory)) return;
            var pending = _store.Load<List<string>>(PendingCleanupKey, new List<string>()) ?? new List<string>();
            if (!pending.Contains(directory, StringComparer.OrdinalIgnoreCase))
            {
                pending.Add(directory);
                _store.Save(PendingCleanupKey, pending);
            }
        }

        public void LoadAllFromDisk()
        {
            var builtins = new List<(string Dir, bool IsBuiltin, PluginManifest Manifest)>();
            var installed = new List<(string Dir, bool IsBuiltin, PluginManifest Manifest)>();
            CollectDirectorySet(_builtinPluginsDir, isBuiltin: true, builtins);
            CollectVersionedPlugins(_installedPluginsDir, installed);

            var merged = new Dictionary<string, (string Dir, bool IsBuiltin, PluginManifest Manifest)>(StringComparer.OrdinalIgnoreCase);
            foreach (var b in builtins)
            {
                merged[b.Manifest.Id] = b;
            }
            foreach (var inst in installed)
            {
                if (!merged.TryGetValue(inst.Manifest.Id, out var existing) ||
                    ParseSafeVersion(inst.Manifest.Version) >= ParseSafeVersion(existing.Manifest.Version))
                {
                    merged[inst.Manifest.Id] = inst;
                }
            }

            var discovered = merged.Values.ToList();

            foreach (var item in discovered)
            {
                AddProbeDir(item.Dir);
                var depsDir = Path.Combine(item.Dir, "deps");
                if (Directory.Exists(depsDir)) AddProbeDir(depsDir);
            }

            var ordered = SortDiscoveredByDependencies(discovered);
            foreach (var item in ordered)
            {
                LoadSinglePluginDirectory(item.Dir, item.IsBuiltin);
            }

            _runtime.Reconcile();
            SafeRaisePluginsChanged();
        }

        private void CollectDirectorySet(string rootDir, bool isBuiltin, List<(string Dir, bool IsBuiltin, PluginManifest Manifest)> output)
        {
            if (!Directory.Exists(rootDir)) return;
            foreach (var sub in Directory.GetDirectories(rootDir))
            {
                var manifest = TryReadManifest(sub);
                if (manifest != null) output.Add((sub, isBuiltin, manifest));
            }
        }

        private void CollectVersionedPlugins(string rootDir, List<(string Dir, bool IsBuiltin, PluginManifest Manifest)> output)
        {
            if (!Directory.Exists(rootDir)) return;
            foreach (var pluginIdDir in Directory.GetDirectories(rootDir))
            {
                var pluginId = Path.GetFileName(pluginIdDir);
                if (File.Exists(Path.Combine(pluginIdDir, "manifest.json")))
                {
                    var direct = TryReadManifest(pluginIdDir);
                    if (direct != null) output.Add((pluginIdDir, false, direct));
                    continue;
                }

                string chosenDir = null;
                if (_config.ActiveVersions.TryGetValue(pluginId, out var activeVer))
                {
                    var candidate = Path.Combine(pluginIdDir, activeVer);
                    if (File.Exists(Path.Combine(candidate, "manifest.json")))
                        chosenDir = candidate;
                }

                if (chosenDir == null)
                {
                    chosenDir = Directory.GetDirectories(pluginIdDir)
                        .Where(d => File.Exists(Path.Combine(d, "manifest.json")))
                        .OrderByDescending(d => ParseSafeVersion(Path.GetFileName(d)))
                        .FirstOrDefault();
                }

                if (chosenDir != null)
                {
                    var m = TryReadManifest(chosenDir);
                    if (m != null) output.Add((chosenDir, false, m));
                }
            }
        }

        private PluginManifest TryReadManifest(string dir)
        {
            var manifestPath = Path.Combine(dir, "manifest.json");
            if (!File.Exists(manifestPath)) return null;
            try
            {
                var m = _json.Deserialize<PluginManifest>(File.ReadAllText(manifestPath, Encoding.UTF8));
                return (m != null && !string.IsNullOrWhiteSpace(m.Id)) ? m : null;
            }
            catch (Exception ex)
            {
                _logger?.Log(LogLevel.Error, "PluginManager", $"解析插件清单失败: {manifestPath}", ex);
                return null;
            }
        }

        private static List<(string Dir, bool IsBuiltin, PluginManifest Manifest)> SortDiscoveredByDependencies(
            List<(string Dir, bool IsBuiltin, PluginManifest Manifest)> items)
        {
            var map = new Dictionary<string, (string Dir, bool IsBuiltin, PluginManifest Manifest)>(StringComparer.OrdinalIgnoreCase);
            foreach (var it in items)
            {
                if (!map.ContainsKey(it.Manifest.Id)) map[it.Manifest.Id] = it;
            }

            var result = new List<(string Dir, bool IsBuiltin, PluginManifest Manifest)>(items.Count);
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void Visit(string id)
            {
                if (visited.Contains(id) || visiting.Contains(id)) return;
                if (!map.TryGetValue(id, out var entry)) return;
                visiting.Add(id);
                if (entry.Manifest.Dependencies != null)
                {
                    foreach (var dep in entry.Manifest.Dependencies)
                    {
                        if (!string.IsNullOrWhiteSpace(dep)) Visit(dep);
                    }
                }
                visiting.Remove(id);
                visited.Add(id);
                result.Add(entry);
            }

            foreach (var it in items) Visit(it.Manifest.Id);
            return result;
        }

        public PluginRuntimeInfo LoadSinglePluginDirectory(string pluginDir, bool isBuiltin, bool forceReloadAssembly = false)
        {
            var manifestPath = Path.Combine(pluginDir, "manifest.json");
            if (!File.Exists(manifestPath))
                throw new FileNotFoundException($"插件目录缺少 manifest.json: {pluginDir}");

            PluginManifest manifest;
            try
            {
                manifest = _json.Deserialize<PluginManifest>(File.ReadAllText(manifestPath, Encoding.UTF8));
            }
            catch (Exception ex)
            {
                _logger?.Log(LogLevel.Error, "PluginManager", $"解析插件清单失败: {manifestPath}", ex);
                return null;
            }

            if (manifest == null || string.IsNullOrWhiteSpace(manifest.Id))
                return null;

            var meta = new PluginMetadata
            {
                Id = manifest.Id,
                Name = string.IsNullOrWhiteSpace(manifest.Name) ? manifest.Id : manifest.Name,
                Version = manifest.Version ?? "1.0.0",
                ContractApiVersion = manifest.ContractApiVersion ?? "1.0",
                MinHostVersion = manifest.MinHostVersion ?? "1.0.0",
                Category = manifest.Category ?? "general",
                Author = manifest.Author ?? "502Soon",
                Description = manifest.Description ?? string.Empty,
                IconGlyph = manifest.IconGlyph ?? "PUZZLE",
                IsBuiltin = isBuiltin
            };

            if (!_runtime.IsCompatible(meta.ContractApiVersion, meta.MinHostVersion, out var reason))
            {
                _runtime.RegisterFaultedStub(meta, PluginLifecycleState.Incompatible, reason, pluginDir);
                _logger?.Log(LogLevel.Warn, "PluginManager", $"跳过不兼容插件 {meta.Id}: {reason}");
                return _runtime.GetPluginInfo(meta.Id);
            }

            AddProbeDir(pluginDir);
            var depsDir = Path.Combine(pluginDir, "deps");
            if (Directory.Exists(depsDir)) AddProbeDir(depsDir);

            try
            {
                var assemblyPath = Path.Combine(pluginDir, manifest.EntryAssembly);
                if (!File.Exists(assemblyPath))
                    throw new FileNotFoundException($"找不到插件入口程序集: {manifest.EntryAssembly}", assemblyPath);

                if (forceReloadAssembly)
                {
                    _loadedAssemblies.TryRemove(Path.GetFullPath(assemblyPath), out _);
                }

                var asm = LoadPluginAssembly(assemblyPath);
                _activeAssembliesByName[asm.GetName().Name] = asm;
                Type entryType = null;
                if (!string.IsNullOrWhiteSpace(manifest.EntryType))
                {
                    entryType = asm.GetType(manifest.EntryType, throwOnError: false);
                }
                if (entryType == null)
                {
                    entryType = asm.GetTypes().FirstOrDefault(t => !t.IsAbstract && typeof(IHarnessPlugin).IsAssignableFrom(t));
                }
                if (entryType == null)
                    throw new InvalidOperationException($"程序集 {manifest.EntryAssembly} 中未找到实现 IHarnessPlugin 的入口类。");

                var pluginInstance = (IHarnessPlugin)Activator.CreateInstance(entryType);
                if (pluginInstance.Metadata != null)
                {
                    pluginInstance.Metadata.IsBuiltin = isBuiltin;
                    pluginInstance.Metadata.Version = meta.Version;
                    pluginInstance.Metadata.ContractApiVersion = meta.ContractApiVersion;
                    pluginInstance.Metadata.MinHostVersion = meta.MinHostVersion;
                }

                bool enabled = true;
                if (_config.EnabledStates.TryGetValue(manifest.Id, out var savedEnabled))
                {
                    enabled = savedEnabled;
                }

                return _runtime.RegisterPlugin(pluginInstance, enabled, pluginDir, manifest.Dependencies);
            }
            catch (Exception ex)
            {
                _logger?.Log(LogLevel.Error, "PluginManager", $"加载插件失败 {meta.Id}: {ex.Message}", ex);
                _runtime.RegisterFaultedStub(meta, PluginLifecycleState.Faulted, ex.Message, pluginDir);
                return _runtime.GetPluginInfo(meta.Id);
            }
        }

        private Assembly LoadPluginAssembly(string assemblyPath)
        {
            var full = Path.GetFullPath(assemblyPath);
            return _loadedAssemblies.GetOrAdd(full, p =>
            {
                var bytes = File.ReadAllBytes(p);
                return Assembly.Load(bytes);
            });
        }

        private void AddProbeDir(string dir)
        {
            var full = Path.GetFullPath(dir);
            if (!_probeDirectories.Contains(full, StringComparer.OrdinalIgnoreCase))
            {
                _probeDirectories.Add(full);
            }
        }

        private Assembly OnAssemblyResolve(object sender, ResolveEventArgs args)
        {
            try
            {
                var requested = new AssemblyName(args.Name);
                if (string.Equals(requested.Name, "502Soon.Harness.Abstractions", StringComparison.OrdinalIgnoreCase))
                {
                    return typeof(IHarnessPlugin).Assembly;
                }
                if (string.Equals(requested.Name, "502Soon.Harness.Core", StringComparison.OrdinalIgnoreCase))
                {
                    return typeof(HarnessRuntime).Assembly;
                }
                if (string.Equals(requested.Name, "502Soon.UI.Kit", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(requested.Name, "Newtonsoft.Json", StringComparison.OrdinalIgnoreCase))
                {
                    var hostAsm = AppDomain.CurrentDomain.GetAssemblies()
                        .FirstOrDefault(a => string.Equals(a.GetName().Name, requested.Name, StringComparison.OrdinalIgnoreCase));
                    if (hostAsm != null) return hostAsm;
                }

                if (_activeAssembliesByName.TryGetValue(requested.Name, out var activeAsm))
                {
                    return activeAsm;
                }

                foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (string.Equals(loaded.GetName().Name, requested.Name, StringComparison.OrdinalIgnoreCase))
                        return loaded;
                }

                string dllName = requested.Name + ".dll";
                foreach (var dir in _probeDirectories)
                {
                    var candidate = Path.Combine(dir, dllName);
                    if (File.Exists(candidate))
                    {
                        return LoadPluginAssembly(candidate);
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        public IReadOnlyList<PluginRuntimeInfo> GetInstalledPlugins() => _runtime.GetAllPlugins();

        public async Task<RegistryIndex> FetchRegistryAsync(CancellationToken ct = default)
        {
            var url = RegistryUrl;
            if (string.IsNullOrWhiteSpace(url))
                throw new InvalidOperationException("请先配置官网插件源地址 (registry.json)。");

            string jsonText;
            if (IsLocalPathOrFileUri(url, out var localPath))
            {
                if (!File.Exists(localPath))
                    throw new FileNotFoundException($"找不到本地插件索引文件: {localPath}");
                jsonText = File.ReadAllText(localPath, Encoding.UTF8);
            }
            else
            {
                using (var resp = await _http.GetAsync(url, ct).ConfigureAwait(false))
                {
                    resp.EnsureSuccessStatusCode();
                    jsonText = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                }
            }

            var index = _json.Deserialize<RegistryIndex>(jsonText);
            if (index == null) throw new InvalidDataException("无法解析 registry.json 内容。");
            index.Plugins = index.Plugins ?? new List<RegistryPluginEntry>();
            return index;
        }

        public async Task<PluginRuntimeInfo> InstallFromRegistryAsync(
            string pluginId,
            IProgress<PluginInstallProgress> progress = null,
            CancellationToken ct = default)
        {
            var index = await FetchRegistryAsync(ct).ConfigureAwait(false);
            var installOrder = ResolveDependencyOrder(index, pluginId);

            PluginRuntimeInfo finalInfo = null;
            int step = 0;
            foreach (var entry in installOrder)
            {
                step++;
                var existing = _runtime.GetPluginInfo(entry.Id);
                if (existing != null &&
                    !string.Equals(entry.Id, pluginId, StringComparison.OrdinalIgnoreCase) &&
                    existing.State == PluginLifecycleState.Active &&
                    ParseSafeVersion(existing.Metadata?.Version) >= ParseSafeVersion(entry.Version))
                {
                    continue;
                }

                if (!_runtime.IsCompatible(entry.ContractApiVersion, entry.MinHostVersion, out var reason))
                    throw new InvalidOperationException($"插件 {entry.Name} 不兼容: {reason}");

                EnsurePluginNotInUse(entry.Id, "升级");

                progress?.Report(new PluginInstallProgress
                {
                    PluginId = entry.Id,
                    Stage = $"正在下载 ({step}/{installOrder.Count}) {entry.Name} v{entry.Version}...",
                    Percent = 15
                });

                string tempSpkg = Path.Combine(Path.GetTempPath(), $"502soon-{Guid.NewGuid():N}.spkg");
                try
                {
                    await DownloadPackageAsync(entry.DownloadUrl, tempSpkg, ct).ConfigureAwait(false);

                    progress?.Report(new PluginInstallProgress
                    {
                        PluginId = entry.Id,
                        Stage = $"正在校验 SHA-256 ({entry.Name})...",
                        Percent = 65
                    });

                    if (!string.IsNullOrWhiteSpace(entry.Sha256))
                    {
                        var actualHash = ComputeSha256(tempSpkg);
                        if (!string.Equals(actualHash, entry.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            throw new InvalidDataException($"插件 {entry.Id} SHA-256 校验失败！预期 {entry.Sha256}，实际 {actualHash}。");
                        }
                    }

                    progress?.Report(new PluginInstallProgress
                    {
                        PluginId = entry.Id,
                        Stage = $"正在安装并热激活 {entry.Name}...",
                        Percent = 85
                    });

                    finalInfo = await InstallFromPackageFileAsync(tempSpkg, ct).ConfigureAwait(false);
                }
                finally
                {
                    try { if (File.Exists(tempSpkg)) File.Delete(tempSpkg); } catch { }
                }
            }

            progress?.Report(new PluginInstallProgress
            {
                PluginId = pluginId,
                Stage = "安装完成并已热激活",
                Percent = 100
            });

            return finalInfo ?? _runtime.GetPluginInfo(pluginId);
        }

        public static List<RegistryPluginEntry> ResolveDependencyOrder(RegistryIndex index, string targetPluginId)
        {
            var map = index.Plugins.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
            if (!map.TryGetValue(targetPluginId, out var root))
                throw new KeyNotFoundException($"商店索引中未找到插件: {targetPluginId}");

            var result = new List<RegistryPluginEntry>();
            var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void Visit(RegistryPluginEntry item)
            {
                if (visited.Contains(item.Id)) return;
                if (!visiting.Add(item.Id))
                    throw new InvalidOperationException($"检测到插件循环依赖: {item.Id}");

                if (item.Dependencies != null)
                {
                    foreach (var depId in item.Dependencies)
                    {
                        if (map.TryGetValue(depId, out var dep))
                        {
                            Visit(dep);
                        }
                    }
                }

                visiting.Remove(item.Id);
                visited.Add(item.Id);
                result.Add(item);
            }

            Visit(root);
            return result;
        }

        public Task<PluginRuntimeInfo> InstallFromPackageFileAsync(string spkgPath, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(spkgPath) || !File.Exists(spkgPath))
                throw new FileNotFoundException("工具包 (.spkg) 不存在。", spkgPath);

            PluginManifest manifest;
            using (var archive = ZipFile.OpenRead(spkgPath))
            {
                var entry = archive.GetEntry("manifest.json");
                if (entry == null)
                    throw new InvalidDataException("无效的 .spkg 工具包：缺少 manifest.json。");

                using (var reader = new StreamReader(entry.Open(), Encoding.UTF8))
                {
                    manifest = _json.Deserialize<PluginManifest>(reader.ReadToEnd());
                }
            }

            if (manifest == null || string.IsNullOrWhiteSpace(manifest.Id))
                throw new InvalidDataException("manifest.json 缺少有效的工具 Id。");

            if (!_runtime.IsCompatible(manifest.ContractApiVersion, manifest.MinHostVersion, out var reason))
                throw new InvalidOperationException(reason);

            EnsurePluginNotInUse(manifest.Id, "升级");

            string version = string.IsNullOrWhiteSpace(manifest.Version) ? "1.0.0" : manifest.Version.Trim();
            string pluginRoot = Path.Combine(_installedPluginsDir, manifest.Id);
            string targetDir = PrepareVersionTargetDirectory(pluginRoot, version);

            Directory.CreateDirectory(targetDir);
            ExtractZipSafely(spkgPath, targetDir);

            return Task.FromResult(ActivateInstalledVersion(manifest.Id, targetDir));
        }

        public async Task<IReadOnlyList<PluginRuntimeInfo>> InstallFromFolderAsync(string folderPath, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
                throw new DirectoryNotFoundException($"找不到指定文件夹: {folderPath}");

            var results = new List<PluginRuntimeInfo>();

            var directManifest = Path.Combine(folderPath, "manifest.json");
            if (File.Exists(directManifest))
            {
                results.Add(InstallSingleUnpackedDirectory(folderPath));
                return results;
            }

            foreach (var spkg in Directory.GetFiles(folderPath, "*.spkg", SearchOption.TopDirectoryOnly))
            {
                ct.ThrowIfCancellationRequested();
                var info = await InstallFromPackageFileAsync(spkg, ct).ConfigureAwait(false);
                if (info != null) results.Add(info);
            }

            foreach (var sub in Directory.GetDirectories(folderPath))
            {
                ct.ThrowIfCancellationRequested();
                if (File.Exists(Path.Combine(sub, "manifest.json")))
                {
                    var info = InstallSingleUnpackedDirectory(sub);
                    if (info != null) results.Add(info);
                }
            }

            if (results.Count == 0)
                throw new InvalidDataException("所选文件夹中未找到有效的工具（需包含 manifest.json 或 .spkg 文件）。");

            return results;
        }

        private PluginRuntimeInfo InstallSingleUnpackedDirectory(string sourceDir)
        {
            var manifestPath = Path.Combine(sourceDir, "manifest.json");
            var manifest = _json.Deserialize<PluginManifest>(File.ReadAllText(manifestPath, Encoding.UTF8));
            if (manifest == null || string.IsNullOrWhiteSpace(manifest.Id))
                throw new InvalidDataException($"无效的 manifest.json: {manifestPath}");

            if (!_runtime.IsCompatible(manifest.ContractApiVersion, manifest.MinHostVersion, out var reason))
                throw new InvalidOperationException(reason);

            EnsurePluginNotInUse(manifest.Id, "升级");

            string version = string.IsNullOrWhiteSpace(manifest.Version) ? "1.0.0" : manifest.Version.Trim();
            string pluginRoot = Path.Combine(_installedPluginsDir, manifest.Id);
            string targetDir = PrepareVersionTargetDirectory(pluginRoot, version);

            CopyDirectoryRecursively(sourceDir, targetDir);
            return ActivateInstalledVersion(manifest.Id, targetDir);
        }

        private string PrepareVersionTargetDirectory(string pluginRoot, string version)
        {
            string targetDir = Path.Combine(pluginRoot, version);
            if (Directory.Exists(targetDir))
            {
                try
                {
                    Directory.Delete(targetDir, true);
                }
                catch
                {
                    EnqueuePendingCleanup(targetDir);
                    targetDir = Path.Combine(pluginRoot, $"{version}-{DateTime.Now:yyyyMMddHHmmss}");
                }
            }
            return targetDir;
        }

        private PluginRuntimeInfo ActivateInstalledVersion(string pluginId, string targetDir)
        {
            EnsurePluginNotInUse(pluginId, "升级");

            string versionFolder = Path.GetFileName(targetDir);
            string prevActive = null;
            bool hadPrevActive = false;

            var existingInfo = _runtime.GetPluginInfo(pluginId);
            string prevInstallDir = existingInfo?.InstallPath;
            bool prevWasBuiltin = existingInfo?.IsBuiltin ?? false;

            var dependentSnapshots = _runtime.GetAllDependentPluginIds(pluginId)
                .Select(id => _runtime.GetPluginInfo(id))
                .Where(inf => inf != null && !string.IsNullOrWhiteSpace(inf.InstallPath) && Directory.Exists(inf.InstallPath))
                .Select(inf => (Id: inf.Metadata.Id, Dir: inf.InstallPath, IsBuiltin: inf.IsBuiltin))
                .ToList();

            var manifest = TryReadManifest(targetDir);
            if (manifest == null)
                throw new InvalidDataException($"目标版本目录缺少有效 manifest.json: {targetDir}");

            string newEntryPath = Path.GetFullPath(Path.Combine(targetDir, manifest.EntryAssembly));
            if (!File.Exists(newEntryPath))
                throw new FileNotFoundException($"找不到插件入口程序集: {manifest.EntryAssembly}", newEntryPath);

            lock (_sync)
            {
                hadPrevActive = _config.ActiveVersions.TryGetValue(pluginId, out prevActive);
                _config.ActiveVersions[pluginId] = versionFolder;
                _config.EnabledStates[pluginId] = true;
                _store.Save(StoreConfigKey, _config);
            }

            foreach (var dep in dependentSnapshots)
            {
                _runtime.UnregisterPlugin(dep.Id);
            }

            var info = LoadSinglePluginDirectory(targetDir, isBuiltin: false, forceReloadAssembly: true);
            _runtime.Reconcile();

            if (info == null || info.State == PluginLifecycleState.Faulted || info.State == PluginLifecycleState.Incompatible)
            {
                string failReason = info?.LastError ?? "插件加载或初始化失败";
                lock (_sync)
                {
                    if (hadPrevActive && !string.IsNullOrWhiteSpace(prevActive))
                        _config.ActiveVersions[pluginId] = prevActive;
                    else
                        _config.ActiveVersions.Remove(pluginId);
                    _store.Save(StoreConfigKey, _config);
                }

                try { if (Directory.Exists(targetDir)) Directory.Delete(targetDir, true); } catch { }

                if (!string.IsNullOrWhiteSpace(prevInstallDir) && Directory.Exists(prevInstallDir))
                {
                    LoadSinglePluginDirectory(prevInstallDir, isBuiltin: prevWasBuiltin, forceReloadAssembly: true);
                    foreach (var dep in dependentSnapshots)
                    {
                        LoadSinglePluginDirectory(dep.Dir, isBuiltin: dep.IsBuiltin, forceReloadAssembly: true);
                    }
                    _runtime.Reconcile();
                }

                SafeRaisePluginsChanged();
                throw new InvalidOperationException($"工具激活校验失败，已自动回滚：{failReason}");
            }

            foreach (var dep in dependentSnapshots)
            {
                LoadSinglePluginDirectory(dep.Dir, isBuiltin: dep.IsBuiltin, forceReloadAssembly: true);
            }
            _runtime.Reconcile();

            CleanupSupersededVersions(pluginId, targetDir);
            SafeRaisePluginsChanged();
            return info;
        }

        private void CleanupSupersededVersions(string pluginId, string keepDir)
        {
            try
            {
                string pluginRoot = Path.Combine(_installedPluginsDir, pluginId);
                if (!Directory.Exists(pluginRoot)) return;
                string keepFull = Path.GetFullPath(keepDir).TrimEnd(Path.DirectorySeparatorChar);
                foreach (var sub in Directory.GetDirectories(pluginRoot))
                {
                    string subFull = Path.GetFullPath(sub).TrimEnd(Path.DirectorySeparatorChar);
                    if (string.Equals(subFull, keepFull, StringComparison.OrdinalIgnoreCase)) continue;
                    try { Directory.Delete(subFull, true); }
                    catch { EnqueuePendingCleanup(subFull); }
                }
            }
            catch { }
        }

        public HostUpdateInfo EvaluateHostUpdate(RegistryIndex index)
        {
            var cur = _runtime.HostVersion;
            var latest = ParseSafeVersion(index?.HostLatestVersion);
            bool hasUpdate = index != null &&
                             !string.IsNullOrWhiteSpace(index.HostLatestVersion) &&
                             !string.IsNullOrWhiteSpace(index.HostDownloadUrl) &&
                             latest > cur;
            return new HostUpdateInfo
            {
                CurrentVersion = cur.ToString(3),
                LatestVersion = index?.HostLatestVersion ?? cur.ToString(3),
                ContractApiVersion = string.IsNullOrWhiteSpace(index?.HostContractApiVersion) ? (index?.ContractApiVersion ?? _runtime.ContractApiVersion.ToString(2)) : index.HostContractApiVersion,
                DownloadUrl = index?.HostDownloadUrl,
                Sha256 = index?.HostSha256,
                SizeBytes = index?.HostSizeBytes ?? 0,
                ReleaseNotes = index?.HostReleaseNotes,
                HasUpdate = hasUpdate
            };
        }

        public async Task<string> DownloadAndStageHostUpdateAsync(
            HostUpdateInfo update,
            IProgress<PluginInstallProgress> progress = null,
            CancellationToken ct = default)
        {
            if (update == null || string.IsNullOrWhiteSpace(update.DownloadUrl))
                throw new InvalidOperationException("未找到可用的框架更新下载地址。");

            string tempZip = Path.Combine(Path.GetTempPath(), $"502soon-host-{Guid.NewGuid():N}.zip");
            string stageDir = Path.Combine(Path.GetTempPath(), $"502soon-host-stage-{Guid.NewGuid():N}");

            try
            {
                progress?.Report(new PluginInstallProgress { PluginId = "502soon.core.host", Stage = $"正在下载框架 v{update.LatestVersion}...", Percent = 20 });
                await DownloadPackageAsync(update.DownloadUrl, tempZip, ct).ConfigureAwait(false);

                progress?.Report(new PluginInstallProgress { PluginId = "502soon.core.host", Stage = "正在校验框架安装包完整性 (SHA-256)...", Percent = 65 });
                if (!string.IsNullOrWhiteSpace(update.Sha256))
                {
                    var actual = ComputeSha256(tempZip);
                    if (!string.Equals(actual, update.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"框架安装包 SHA-256 校验失败！预期 {update.Sha256}，实际 {actual}。");
                }

                progress?.Report(new PluginInstallProgress { PluginId = "502soon.core.host", Stage = "正在解压并校验框架核心文件...", Percent = 85 });
                Directory.CreateDirectory(stageDir);
                ExtractZipSafely(tempZip, stageDir);

                string contentRoot = stageDir;
                if (!File.Exists(Path.Combine(contentRoot, "502Soon.Host.exe")))
                {
                    var nested = Directory.GetDirectories(stageDir).FirstOrDefault(d => File.Exists(Path.Combine(d, "502Soon.Host.exe")));
                    if (nested != null) contentRoot = nested;
                }

                if (!File.Exists(Path.Combine(contentRoot, "502Soon.Host.exe")) ||
                    !File.Exists(Path.Combine(contentRoot, "502Soon.UI.Kit.dll")) ||
                    !File.Exists(Path.Combine(contentRoot, "502Soon.Harness.Core.dll")))
                {
                    throw new InvalidDataException("框架更新包结构不完整（缺少核心程序集）。");
                }

                progress?.Report(new PluginInstallProgress { PluginId = "502soon.core.host", Stage = "框架更新已就绪，准备重启生效...", Percent = 100 });
                return contentRoot;
            }
            catch
            {
                try { if (Directory.Exists(stageDir)) Directory.Delete(stageDir, true); } catch { }
                throw;
            }
            finally
            {
                try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
            }
        }

        public void LaunchHostUpdaterScript(string stagedContentDir, int currentProcessId)
        {
            if (string.IsNullOrWhiteSpace(stagedContentDir) || !Directory.Exists(stagedContentDir))
                throw new DirectoryNotFoundException("找不到已解压的框架更新目录。");

            string targetRoot = Path.GetFullPath(_appBaseDir).TrimEnd(Path.DirectorySeparatorChar);
            string exePath = Path.Combine(targetRoot, "502Soon.Host.exe");
            string scriptPath = Path.Combine(Path.GetTempPath(), $"502soon-apply-update-{Guid.NewGuid():N}.ps1");

            string stageB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(stagedContentDir));
            string destB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(targetRoot));
            string exeB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(exePath));

            string script = $@"
$ErrorActionPreference = 'Stop'
$targetPid = {currentProcessId}
$stage = [System.Text.Encoding]::UTF8.GetString([System.Convert]::FromBase64String('{stageB64}'))
$dest  = [System.Text.Encoding]::UTF8.GetString([System.Convert]::FromBase64String('{destB64}'))
$exe   = [System.Text.Encoding]::UTF8.GetString([System.Convert]::FromBase64String('{exeB64}'))
$backup = Join-Path $dest '.host-rollback'

if (-not (Test-Path -LiteralPath $dest)) {{ exit 1 }}

for ($i = 0; $i -lt 120; $i++) {{
    if (-not (Get-Process -Id $targetPid -ErrorAction SilentlyContinue)) {{ break }}
    Start-Sleep -Milliseconds 250
}}
Start-Sleep -Milliseconds 400

try {{
    if (Test-Path -LiteralPath $backup) {{ Remove-Item -LiteralPath $backup -Recurse -Force -ErrorAction SilentlyContinue }}
    New-Item -ItemType Directory -Path $backup -Force | Out-Null

    Get-ChildItem -LiteralPath $dest -File | ForEach-Object {{ Copy-Item -LiteralPath $_.FullName -Destination $backup -Force }}
    $curBuiltin = Join-Path $dest 'builtin-plugins'
    if (Test-Path -LiteralPath $curBuiltin) {{ Copy-Item -LiteralPath $curBuiltin -Destination (Join-Path $backup 'builtin-plugins') -Recurse -Force }}

    Get-ChildItem -LiteralPath $stage -File | ForEach-Object {{ Copy-Item -LiteralPath $_.FullName -Destination $dest -Force }}
    $newBuiltin = Join-Path $stage 'builtin-plugins'
    if (Test-Path -LiteralPath $newBuiltin) {{
        if (Test-Path -LiteralPath $curBuiltin) {{ Remove-Item -LiteralPath $curBuiltin -Recurse -Force }}
        Copy-Item -LiteralPath $newBuiltin -Destination $curBuiltin -Recurse -Force
    }}
    $stagePlugins = Join-Path $stage 'plugins'
    $destPlugins = Join-Path $dest 'plugins'
    if (Test-Path -LiteralPath $stagePlugins) {{
        New-Item -ItemType Directory -Path $destPlugins -Force | Out-Null
        Get-ChildItem -LiteralPath $stagePlugins -Directory | ForEach-Object {{
            $targetPluginDir = Join-Path $destPlugins $_.Name
            if (-not (Test-Path -LiteralPath $targetPluginDir)) {{
                Copy-Item -LiteralPath $_.FullName -Destination $targetPluginDir -Recurse -Force
            }}
        }}
    }}
}} catch {{
    if (Test-Path -LiteralPath $backup) {{
        Get-ChildItem -LiteralPath $backup -File | ForEach-Object {{ Copy-Item -LiteralPath $_.FullName -Destination $dest -Force -ErrorAction SilentlyContinue }}
        $bkBuiltin = Join-Path $backup 'builtin-plugins'
        if (Test-Path -LiteralPath $bkBuiltin) {{ Copy-Item -LiteralPath $bkBuiltin -Destination (Join-Path $dest 'builtin-plugins') -Recurse -Force -ErrorAction SilentlyContinue }}
    }}
}}

try {{ Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue }} catch {{}}
if (Test-Path -LiteralPath $exe) {{ Start-Process -FilePath $exe -WorkingDirectory $dest }}
try {{ Remove-Item -LiteralPath $MyInvocation.MyCommand.Path -Force -ErrorAction SilentlyContinue }} catch {{}}
";
            File.WriteAllText(scriptPath, script, new UTF8Encoding(true));

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            };
            Process.Start(psi);
        }

        public IReadOnlyList<string> GetInstalledVersions(string pluginId)
        {
            if (string.IsNullOrWhiteSpace(pluginId)) return Array.Empty<string>();
            var pluginRoot = Path.Combine(_installedPluginsDir, pluginId);
            if (!Directory.Exists(pluginRoot)) return Array.Empty<string>();

            return Directory.GetDirectories(pluginRoot)
                .Where(d => File.Exists(Path.Combine(d, "manifest.json")))
                .Select(Path.GetFileName)
                .OrderByDescending(ParseSafeVersion)
                .ThenByDescending(v => v, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public string GetActiveVersionFolder(string pluginId)
        {
            if (string.IsNullOrWhiteSpace(pluginId)) return null;
            lock (_sync)
            {
                if (_config.ActiveVersions.TryGetValue(pluginId, out var active))
                    return active;
            }
            var info = _runtime.GetPluginInfo(pluginId);
            return !string.IsNullOrWhiteSpace(info?.InstallPath) ? Path.GetFileName(info.InstallPath) : info?.Metadata?.Version;
        }

        public PluginRuntimeInfo SwitchVersion(string pluginId, string versionFolder)
        {
            if (string.IsNullOrWhiteSpace(pluginId) || string.IsNullOrWhiteSpace(versionFolder))
                return null;
            var targetDir = Path.Combine(_installedPluginsDir, pluginId, versionFolder);
            if (!File.Exists(Path.Combine(targetDir, "manifest.json")))
                throw new DirectoryNotFoundException($"找不到工具版本目录: {versionFolder}");

            return ActivateInstalledVersion(pluginId, targetDir);
        }

        public bool DeleteVersionFolder(string pluginId, string versionFolder)
        {
            if (string.IsNullOrWhiteSpace(pluginId) || string.IsNullOrWhiteSpace(versionFolder))
                return false;
            var active = GetActiveVersionFolder(pluginId);
            if (string.Equals(active, versionFolder, StringComparison.OrdinalIgnoreCase))
                return false;

            var targetDir = Path.Combine(_installedPluginsDir, pluginId, versionFolder);
            if (!Directory.Exists(targetDir)) return false;

            try
            {
                Directory.Delete(targetDir, true);
            }
            catch
            {
                EnqueuePendingCleanup(targetDir);
            }
            SafeRaisePluginsChanged();
            return true;
        }

        private static void CopyDirectoryRecursively(string sourceDir, string destDir)
        {
            var srcFull = Path.GetFullPath(sourceDir).TrimEnd(Path.DirectorySeparatorChar);
            var dstFull = Path.GetFullPath(destDir).TrimEnd(Path.DirectorySeparatorChar);
            if (string.Equals(srcFull, dstFull, StringComparison.OrdinalIgnoreCase)) return;

            Directory.CreateDirectory(dstFull);
            foreach (var file in Directory.GetFiles(srcFull))
            {
                var target = Path.Combine(dstFull, Path.GetFileName(file));
                File.Copy(file, target, overwrite: true);
            }
            foreach (var dir in Directory.GetDirectories(srcFull))
            {
                var name = Path.GetFileName(dir);
                CopyDirectoryRecursively(dir, Path.Combine(dstFull, name));
            }
        }

        public void SetPluginEnabled(string pluginId, bool enabled)
        {
            if (!enabled)
            {
                if (IsCoreDefaultTool(pluginId))
                    throw new InvalidOperationException("该工具为默认必备工具，不可关闭。");
                EnsurePluginNotInUse(pluginId, "停用");
            }

            lock (_sync)
            {
                _config.EnabledStates[pluginId] = enabled;
                _store.Save(StoreConfigKey, _config);
            }
            _runtime.SetPluginEnabled(pluginId, enabled);
            SafeRaisePluginsChanged();
        }

        public void UninstallPlugin(string pluginId)
        {
            var info = _runtime.GetPluginInfo(pluginId);
            if (info == null || info.IsBuiltin || IsCoreDefaultTool(pluginId)) return;

            EnsurePluginNotInUse(pluginId, "卸载");

            var declaredDeps = info.DeclaredDependencies?.ToList() ?? new List<string>();

            _runtime.UnregisterPlugin(pluginId);

            lock (_sync)
            {
                _config.EnabledStates.Remove(pluginId);
                _config.ActiveVersions.Remove(pluginId);
                _store.Save(StoreConfigKey, _config);
            }

            DeletePluginInstallFolder(pluginId);

            foreach (var depId in declaredDeps)
            {
                if (!IsHiddenRuntimeDependency(depId)) continue;
                var remainingDependents = _runtime.GetAllDependentPluginIds(depId);
                if (remainingDependents == null || remainingDependents.Count == 0)
                {
                    var depOpen = GetActiveWindowsBlockingPlugin(depId);
                    if (depOpen == null || depOpen.Count == 0)
                    {
                        _runtime.UnregisterPlugin(depId);
                        lock (_sync)
                        {
                            _config.EnabledStates.Remove(depId);
                            _config.ActiveVersions.Remove(depId);
                            _store.Save(StoreConfigKey, _config);
                        }
                        DeletePluginInstallFolder(depId);
                    }
                }
            }

            SafeRaisePluginsChanged();
        }

        private void DeletePluginInstallFolder(string pluginId)
        {
            var pluginRoot = Path.Combine(_installedPluginsDir, pluginId);
            if (!Directory.Exists(pluginRoot)) return;
            try
            {
                Directory.Delete(pluginRoot, true);
            }
            catch
            {
                EnqueuePendingCleanup(pluginRoot);
            }
        }

        private async Task DownloadPackageAsync(string downloadUrl, string destinationPath, CancellationToken ct)
        {
            var resolved = ResolveDownloadLocation(RegistryUrl, downloadUrl);
            if (IsLocalPathOrFileUri(resolved, out var localFile))
            {
                if (!File.Exists(localFile))
                    throw new FileNotFoundException($"找不到本地插件包: {localFile}");
                File.Copy(localFile, destinationPath, overwrite: true);
                return;
            }

            using (var resp = await _http.GetAsync(resolved, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                using (var input = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var output = File.Create(destinationPath))
                {
                    await input.CopyToAsync(output, 81920, ct).ConfigureAwait(false);
                }
            }
        }

        private static string ResolveDownloadLocation(string registryUrl, string downloadUrl)
        {
            if (Uri.TryCreate(downloadUrl, UriKind.Absolute, out var abs))
                return abs.AbsoluteUri;

            if (IsLocalPathOrFileUri(registryUrl, out var localReg))
            {
                var baseDir = Path.GetDirectoryName(localReg);
                return Path.GetFullPath(Path.Combine(baseDir ?? string.Empty, downloadUrl.Replace('/', Path.DirectorySeparatorChar)));
            }

            var baseUri = new Uri(registryUrl);
            return new Uri(baseUri, downloadUrl).AbsoluteUri;
        }

        private static bool IsLocalPathOrFileUri(string input, out string localPath)
        {
            localPath = null;
            if (string.IsNullOrWhiteSpace(input)) return false;
            if (Uri.TryCreate(input, UriKind.Absolute, out var uri) && uri.IsFile)
            {
                localPath = uri.LocalPath;
                return true;
            }
            if (!input.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !input.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                localPath = Path.GetFullPath(input);
                return true;
            }
            return false;
        }

        public static string ComputeSha256(string filePath)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(filePath))
            {
                var hash = sha.ComputeHash(stream);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        private static void ExtractZipSafely(string zipPath, string destinationDir)
        {
            var destFull = Path.GetFullPath(destinationDir);
            if (!destFull.EndsWith(Path.DirectorySeparatorChar.ToString()))
                destFull += Path.DirectorySeparatorChar;

            using (var archive = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    var outPath = Path.GetFullPath(Path.Combine(destFull, entry.FullName));
                    if (!outPath.StartsWith(destFull, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"检测到非法路径穿越条目: {entry.FullName}");

                    Directory.CreateDirectory(Path.GetDirectoryName(outPath));
                    entry.ExtractToFile(outPath, overwrite: true);
                }
            }
        }

        private static Version ParseSafeVersion(string ver)
        {
            if (string.IsNullOrWhiteSpace(ver)) return new Version(0, 0, 0);
            var clean = ver.Split('-')[0];
            return Version.TryParse(clean, out var v) ? v : new Version(0, 0, 0);
        }

        private void SafeRaisePluginsChanged()
        {
            SafeExecutor.Run(() => PluginsChanged?.Invoke(), "PluginManager:PluginsChanged", _logger, out _);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            AppDomain.CurrentDomain.AssemblyResolve -= OnAssemblyResolve;
            _http?.Dispose();
        }
    }
}
