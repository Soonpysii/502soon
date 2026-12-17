using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Soon502.Harness.Abstractions;

namespace Soon502.Harness.Core.Runtime
{
    public sealed class HarnessRuntime : IDisposable
    {
        private sealed class PluginRecord
        {
            public IHarnessPlugin Instance { get; set; }
            public PluginMetadata Metadata { get; set; }
            public IReadOnlyList<string> Inject { get; set; }
            public IReadOnlyList<string> PackageDependencies { get; set; }
            public string InstallPath { get; set; }
            public bool IsEnabled { get; set; } = true;
            public PluginLifecycleState State { get; set; } = PluginLifecycleState.Discovered;
            public PluginScope Scope { get; set; }
            public string LastError { get; set; }
            public HashSet<string> ProvidedServices { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        private sealed class ServiceEntry
        {
            public object Instance { get; set; }
            public string OwnerPluginId { get; set; }
        }

        private readonly object _sync = new object();
        private readonly Dictionary<string, PluginRecord> _plugins = new Dictionary<string, PluginRecord>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _registrationOrder = new List<string>();
        private readonly ConcurrentDictionary<string, ServiceEntry> _services = new ConcurrentDictionary<string, ServiceEntry>(StringComparer.OrdinalIgnoreCase);
        private bool _reconciling;

        public Version HostVersion { get; }
        public Version ContractApiVersion { get; }
        public string CurrentApplyingPluginId { get; private set; }
        public TypedEventBus EventBus { get; }
        public PluginScope RootScope { get; }

        public ILogService Logger => TryGetService<ILogService>(ServiceKeys.Logger, out var log) ? log : null;

        public event Action RuntimeChanged;

        public HarnessRuntime(Version hostVersion = null, Version contractApiVersion = null)
        {
            HostVersion = hostVersion ?? new Version(1, 0, 0);
            ContractApiVersion = contractApiVersion ?? new Version(1, 0);
            EventBus = new TypedEventBus(() => Logger);
            RootScope = new PluginScope(this, "harness.host", "root");
        }

        public bool IsCompatible(string contractApiVersion, string minHostVersion, out string reason)
        {
            reason = null;
            if (!string.IsNullOrWhiteSpace(contractApiVersion) && Version.TryParse(NormalizeVersion(contractApiVersion), out var reqApi))
            {
                if (reqApi.Major != ContractApiVersion.Major)
                {
                    reason = $"插件契约主版本不兼容：要求 ABI v{reqApi.Major}.{reqApi.Minor}，当前框架为 ABI v{ContractApiVersion.Major}.{ContractApiVersion.Minor}";
                    return false;
                }
                if (reqApi.Minor > ContractApiVersion.Minor)
                {
                    reason = $"需要框架 ABI v{reqApi.Major}.{reqApi.Minor}（当前为 ABI v{ContractApiVersion.Major}.{ContractApiVersion.Minor}），请先升级主程序";
                    return false;
                }
            }

            if (!string.IsNullOrWhiteSpace(minHostVersion) && Version.TryParse(NormalizeVersion(minHostVersion), out var minHost))
            {
                if (HostVersion < minHost)
                {
                    reason = $"宿主版本过低：插件最低要求宿主 {minHost}，当前为 {HostVersion}";
                    return false;
                }
            }

            return true;
        }

        public PluginRuntimeInfo RegisterPlugin(
            IHarnessPlugin plugin,
            bool enabled = true,
            string installPath = null,
            IReadOnlyList<string> packageDependencies = null)
        {
            if (plugin == null) throw new ArgumentNullException(nameof(plugin));
            var meta = plugin.Metadata ?? throw new InvalidOperationException($"Plugin '{plugin.GetType().FullName}' returned null Metadata.");
            if (string.IsNullOrWhiteSpace(meta.Id)) throw new InvalidOperationException("Plugin Metadata.Id is required.");

            lock (_sync)
            {
                if (_plugins.TryGetValue(meta.Id, out var existing))
                {
                    DeactivateWithDependentsInternal(existing, PluginLifecycleState.WaitingDependencies, "被新版本替换");
                    _plugins.Remove(meta.Id);
                    _registrationOrder.Remove(meta.Id);
                }

                var rec = new PluginRecord
                {
                    Instance = plugin,
                    Metadata = meta,
                    Inject = plugin.Inject ?? Array.Empty<string>(),
                    PackageDependencies = packageDependencies ?? Array.Empty<string>(),
                    InstallPath = installPath,
                    IsEnabled = enabled,
                    State = enabled ? PluginLifecycleState.Discovered : PluginLifecycleState.Disabled
                };

                if (!IsCompatible(meta.ContractApiVersion, meta.MinHostVersion, out var reason))
                {
                    rec.State = PluginLifecycleState.Incompatible;
                    rec.LastError = reason;
                }

                _plugins[meta.Id] = rec;
                _registrationOrder.Add(meta.Id);
            }

            Reconcile();
            NotifyChanged(meta.Id);
            return GetPluginInfo(meta.Id);
        }

        public void RegisterFaultedStub(PluginMetadata meta, PluginLifecycleState state, string error, string installPath = null)
        {
            if (meta == null || string.IsNullOrWhiteSpace(meta.Id)) return;
            lock (_sync)
            {
                _plugins[meta.Id] = new PluginRecord
                {
                    Metadata = meta,
                    Inject = Array.Empty<string>(),
                    PackageDependencies = Array.Empty<string>(),
                    InstallPath = installPath,
                    IsEnabled = false,
                    State = state,
                    LastError = error
                };
                if (!_registrationOrder.Contains(meta.Id))
                    _registrationOrder.Add(meta.Id);
            }
            NotifyChanged(meta.Id);
        }

        public void SetPluginEnabled(string pluginId, bool enabled)
        {
            PluginRecord rec;
            lock (_sync)
            {
                if (!_plugins.TryGetValue(pluginId, out rec))
                    return;

                if (rec.State == PluginLifecycleState.Incompatible || rec.Instance == null)
                    return;

                rec.IsEnabled = enabled;
                if (!enabled)
                {
                    DeactivateWithDependentsInternal(rec, PluginLifecycleState.Disabled, "用户禁用插件");
                }
                else
                {
                    rec.LastError = null;
                    rec.State = PluginLifecycleState.WaitingDependencies;
                }
            }

            Reconcile();
            NotifyChanged(pluginId);
        }

        public void UnregisterPlugin(string pluginId)
        {
            lock (_sync)
            {
                if (_plugins.TryGetValue(pluginId, out var rec))
                {
                    DeactivateWithDependentsInternal(rec, PluginLifecycleState.Disabled, "卸载插件");
                    _plugins.Remove(pluginId);
                    _registrationOrder.Remove(pluginId);
                }
            }

            Reconcile();
            NotifyChanged(pluginId);
        }

        public void Reconcile()
        {
            lock (_sync)
            {
                if (_reconciling) return;
                _reconciling = true;
            }

            try
            {
                bool progressed;
                int guard = 0;
                do
                {
                    progressed = false;
                    guard++;
                    List<PluginRecord> candidates;
                    lock (_sync)
                    {
                        candidates = _registrationOrder
                            .Select(id => _plugins.TryGetValue(id, out var r) ? r : null)
                            .Where(r => r != null && r.IsEnabled && r.Instance != null &&
                                        (r.State == PluginLifecycleState.Discovered || r.State == PluginLifecycleState.WaitingDependencies))
                            .ToList();
                    }

                    foreach (var rec in candidates)
                    {
                        var missing = GetMissingDependencies(rec);
                        if (missing.Count > 0)
                        {
                            rec.State = PluginLifecycleState.WaitingDependencies;
                            continue;
                        }

                        ActivateInternal(rec);
                        progressed = true;
                    }
                } while (progressed && guard < 64);
            }
            finally
            {
                lock (_sync)
                {
                    _reconciling = false;
                }
            }
        }

        private List<string> GetMissingDependencies(PluginRecord rec)
        {
            var missing = new List<string>();
            if (rec.Inject != null)
            {
                foreach (var svcKey in rec.Inject)
                {
                    if (!string.IsNullOrWhiteSpace(svcKey) && !_services.ContainsKey(svcKey))
                    {
                        missing.Add($"service:{svcKey}");
                    }
                }
            }

            if (rec.PackageDependencies != null)
            {
                lock (_sync)
                {
                    foreach (var depId in rec.PackageDependencies)
                    {
                        if (!string.IsNullOrWhiteSpace(depId) &&
                            (!_plugins.TryGetValue(depId, out var depRec) || depRec.State != PluginLifecycleState.Active))
                        {
                            missing.Add($"plugin:{depId}");
                        }
                    }
                }
            }
            return missing;
        }

        public IReadOnlyList<string> GetAffectedPluginIds(string pluginId)
        {
            if (string.IsNullOrWhiteSpace(pluginId)) return Array.Empty<string>();
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<string>();
            lock (_sync)
            {
                if (!_plugins.TryGetValue(pluginId, out var root))
                {
                    list.Add(pluginId);
                    return list;
                }

                void Visit(PluginRecord current)
                {
                    if (!visited.Add(current.Metadata.Id)) return;
                    list.Add(current.Metadata.Id);
                    foreach (var other in _plugins.Values)
                    {
                        if (other.Metadata.Id.Equals(current.Metadata.Id, StringComparison.OrdinalIgnoreCase)) continue;
                        if (other.State != PluginLifecycleState.Active) continue;
                        bool depSvc = other.Inject != null && other.Inject.Any(k => current.ProvidedServices.Contains(k));
                        bool depPkg = other.PackageDependencies != null &&
                                      other.PackageDependencies.Any(p => p.Equals(current.Metadata.Id, StringComparison.OrdinalIgnoreCase));
                        if (depSvc || depPkg) Visit(other);
                    }
                }
                Visit(root);
            }
            return list;
        }

        public IReadOnlyList<string> GetAllDependentPluginIds(string pluginId)
        {
            if (string.IsNullOrWhiteSpace(pluginId)) return Array.Empty<string>();
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<string>();
            lock (_sync)
            {
                if (!_plugins.TryGetValue(pluginId, out var root))
                    return Array.Empty<string>();

                void Visit(PluginRecord current)
                {
                    if (!visited.Add(current.Metadata.Id)) return;
                    if (!current.Metadata.Id.Equals(pluginId, StringComparison.OrdinalIgnoreCase))
                        list.Add(current.Metadata.Id);

                    foreach (var other in _plugins.Values)
                    {
                        if (other.Metadata.Id.Equals(current.Metadata.Id, StringComparison.OrdinalIgnoreCase)) continue;
                        bool depSvc = other.Inject != null && other.Inject.Any(k => current.ProvidedServices.Contains(k));
                        bool depPkg = other.PackageDependencies != null &&
                                      other.PackageDependencies.Any(p => p.Equals(current.Metadata.Id, StringComparison.OrdinalIgnoreCase));
                        if (depSvc || depPkg) Visit(other);
                    }
                }
                Visit(root);
            }
            return list;
        }

        private void ActivateInternal(PluginRecord rec)
        {
            var scope = new PluginScope(this, rec.Metadata.Id, "plugin");
            rec.Scope = scope;
            rec.LastError = null;

            bool ok = SafeExecutor.Run(() =>
            {
                CurrentApplyingPluginId = rec.Metadata.Id;
                try
                {
                    rec.Instance.Apply(scope);
                }
                finally
                {
                    CurrentApplyingPluginId = null;
                }
            }, $"PluginApply:{rec.Metadata.Id}", Logger, out var ex);
            if (ok)
            {
                rec.State = PluginLifecycleState.Active;
                Logger?.Log(LogLevel.Info, "Harness", $"插件已激活: {rec.Metadata.Name} ({rec.Metadata.Id} v{rec.Metadata.Version})");
                EventBus.Publish(new PluginStateChangedEvent
                {
                    PluginId = rec.Metadata.Id,
                    State = PluginLifecycleState.Active,
                    Message = "插件已激活"
                });
            }
            else
            {
                rec.LastError = ex?.Message ?? "未知异常";
                rec.State = PluginLifecycleState.Faulted;
                scope.Dispose();
                rec.Scope = null;
                EventBus.Publish(new PluginStateChangedEvent
                {
                    PluginId = rec.Metadata.Id,
                    State = PluginLifecycleState.Faulted,
                    Message = rec.LastError
                });
            }
        }

        private void DeactivateWithDependentsInternal(PluginRecord target, PluginLifecycleState newState, string reason)
        {
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var order = new List<PluginRecord>();

            void CollectDependents(PluginRecord current)
            {
                if (!visited.Add(current.Metadata.Id)) return;

                foreach (var other in _plugins.Values)
                {
                    if (other.Metadata.Id.Equals(current.Metadata.Id, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (other.State != PluginLifecycleState.Active)
                        continue;

                    bool dependsOnService = other.Inject != null && other.Inject.Any(k => current.ProvidedServices.Contains(k));
                    bool dependsOnPackage = other.PackageDependencies != null &&
                                            other.PackageDependencies.Any(p => p.Equals(current.Metadata.Id, StringComparison.OrdinalIgnoreCase));

                    if (dependsOnService || dependsOnPackage)
                    {
                        CollectDependents(other);
                    }
                }

                order.Add(current);
            }

            CollectDependents(target);

            foreach (var rec in order)
            {
                var nextState = ReferenceEquals(rec, target) ? newState : PluginLifecycleState.WaitingDependencies;
                DeactivateInternal(rec, nextState, reason);
            }
        }

        private void DeactivateInternal(PluginRecord rec, PluginLifecycleState newState, string reason)
        {
            var scope = rec.Scope;
            rec.Scope = null;
            if (scope != null)
            {
                scope.Dispose();
            }
            rec.ProvidedServices.Clear();
            rec.State = newState;

            Logger?.Log(LogLevel.Info, "Harness", $"插件已停用 [{newState}]: {rec.Metadata.Name} ({rec.Metadata.Id}) - {reason}");
            EventBus.Publish(new PluginStateChangedEvent
            {
                PluginId = rec.Metadata.Id,
                State = newState,
                Message = reason
            });
        }

        internal void RegisterService(string key, object instance, string ownerPluginId)
        {
            _services[key] = new ServiceEntry { Instance = instance, OwnerPluginId = ownerPluginId };
            lock (_sync)
            {
                if (_plugins.TryGetValue(ownerPluginId, out var rec))
                {
                    rec.ProvidedServices.Add(key);
                }
            }
            if (!_reconciling)
            {
                Reconcile();
            }
        }

        internal void UnregisterService(string key, string ownerPluginId)
        {
            if (_services.TryGetValue(key, out var existing) &&
                string.Equals(existing.OwnerPluginId, ownerPluginId, StringComparison.OrdinalIgnoreCase))
            {
                _services.TryRemove(key, out _);
            }
        }

        public bool TryGetService<TService>(string key, out TService service) where TService : class
        {
            if (_services.TryGetValue(key, out var entry) && entry.Instance is TService typed)
            {
                service = typed;
                return true;
            }
            service = null;
            return false;
        }

        public PluginRuntimeInfo GetPluginInfo(string pluginId)
        {
            lock (_sync)
            {
                if (!_plugins.TryGetValue(pluginId, out var rec)) return null;
                return BuildInfo(rec);
            }
        }

        public IReadOnlyList<PluginRuntimeInfo> GetAllPlugins()
        {
            lock (_sync)
            {
                return _registrationOrder
                    .Select(id => _plugins.TryGetValue(id, out var rec) ? BuildInfo(rec) : null)
                    .Where(info => info != null)
                    .ToList();
            }
        }

        private PluginRuntimeInfo BuildInfo(PluginRecord rec)
        {
            return new PluginRuntimeInfo
            {
                Metadata = rec.Metadata,
                State = rec.State,
                MissingDependencies = rec.State == PluginLifecycleState.WaitingDependencies ? GetMissingDependencies(rec) : Array.Empty<string>(),
                DeclaredDependencies = rec.PackageDependencies ?? Array.Empty<string>(),
                ActiveEffectCount = rec.Scope?.ActiveEffectCount ?? 0,
                InstallPath = rec.InstallPath,
                LastError = rec.LastError,
                IsEnabled = rec.IsEnabled,
                IsBuiltin = rec.Metadata.IsBuiltin
            };
        }

        private void NotifyChanged(string pluginId)
        {
            SafeExecutor.Run(() => RuntimeChanged?.Invoke(), $"RuntimeChanged:{pluginId}", Logger, out _);
        }

        private static string NormalizeVersion(string ver)
        {
            if (string.IsNullOrWhiteSpace(ver)) return "1.0.0";
            var clean = ver.Split('-')[0].Trim();
            var parts = clean.Split('.');
            if (parts.Length == 1) return clean + ".0";
            return clean;
        }

        public void Dispose()
        {
            List<PluginRecord> reverseList;
            lock (_sync)
            {
                reverseList = _registrationOrder
                    .AsEnumerable()
                    .Reverse()
                    .Select(id => _plugins.TryGetValue(id, out var r) ? r : null)
                    .Where(r => r != null)
                    .ToList();
                _plugins.Clear();
                _registrationOrder.Clear();
            }

            foreach (var rec in reverseList)
            {
                if (rec.Scope != null)
                {
                    rec.Scope.Dispose();
                    rec.Scope = null;
                }
            }

            RootScope.Dispose();
        }
    }
}
