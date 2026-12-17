using System;
using System.Collections.Generic;
using Soon502.Harness.Abstractions;

namespace Soon502.Harness.Core.Runtime
{
    internal sealed class EffectEntry
    {
        public string Description { get; set; }
        public Action Disposer { get; set; }
        public bool Executed { get; set; }
    }

    public sealed class PluginScope : IHarnessContext, IDisposable
    {
        private readonly HarnessRuntime _runtime;
        private readonly PluginScope _parent;
        private readonly object _sync = new object();
        private readonly List<EffectEntry> _effects = new List<EffectEntry>();
        private readonly List<PluginScope> _children = new List<PluginScope>();
        private readonly Dictionary<string, object> _localServices = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _providedGlobalKeys = new List<string>();
        private bool _disposed;

        public string ScopeId { get; }
        public string OwnerPluginId { get; }
        public Version HostVersion => _runtime.HostVersion;
        public Version ContractApiVersion => _runtime.ContractApiVersion;

        public int ActiveEffectCount
        {
            get
            {
                lock (_sync)
                {
                    int count = 0;
                    foreach (var e in _effects)
                    {
                        if (!e.Executed) count++;
                    }
                    foreach (var child in _children)
                    {
                        count += child.ActiveEffectCount;
                    }
                    return count;
                }
            }
        }

        internal PluginScope(HarnessRuntime runtime, string ownerPluginId, string scopeName, PluginScope parent = null)
        {
            _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
            OwnerPluginId = ownerPluginId ?? "host";
            _parent = parent;
            ScopeId = $"{OwnerPluginId}:{scopeName}:{Guid.NewGuid().ToString("N").Substring(0, 6)}";
        }

        public void ProvideLocal<TService>(string key, TService instance) where TService : class
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentNullException(nameof(key));
            lock (_sync)
            {
                _localServices[key] = instance;
            }
        }

        public void Provide<TService>(string key, TService instance) where TService : class
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentNullException(nameof(key));
            if (instance == null) throw new ArgumentNullException(nameof(instance));

            EnsureNotDisposed();
            _runtime.RegisterService(key, instance, OwnerPluginId);
            lock (_sync)
            {
                _providedGlobalKeys.Add(key);
            }

            Effect(() => _runtime.UnregisterService(key, OwnerPluginId), $"UnregisterService:{key}");
        }

        public TService Get<TService>(string key) where TService : class
        {
            if (TryGet<TService>(key, out var svc))
                return svc;

            throw new InvalidOperationException($"Service '{key}' ({typeof(TService).Name}) is not available in scope '{ScopeId}'.");
        }

        public bool TryGet<TService>(string key, out TService instance) where TService : class
        {
            instance = null;
            if (string.IsNullOrWhiteSpace(key)) return false;

            var current = this;
            while (current != null)
            {
                lock (current._sync)
                {
                    if (current._localServices.TryGetValue(key, out var localObj) && localObj is TService typedLocal)
                    {
                        instance = typedLocal;
                        return true;
                    }
                }
                current = current._parent;
            }

            return _runtime.TryGetService(key, out instance);
        }

        public IDisposable Effect(Action disposer, string description = null)
        {
            if (disposer == null) throw new ArgumentNullException(nameof(disposer));

            var entry = new EffectEntry
            {
                Description = description ?? "anonymous-effect",
                Disposer = disposer
            };

            lock (_sync)
            {
                if (_disposed)
                {
                    SafeExecutor.Run(disposer, $"LateEffect:{ScopeId}:{entry.Description}", _runtime.Logger, out _);
                    entry.Executed = true;
                    return new ActionDisposable(() => { });
                }

                _effects.Add(entry);
            }

            return new ActionDisposable(() => ExecuteSingleEffect(entry));
        }

        public IDisposable On<TEvent>(Action<TEvent> handler)
        {
            EnsureNotDisposed();
            var sub = _runtime.EventBus.Subscribe(ScopeId, handler);
            return Effect(() => sub.Dispose(), $"Unsubscribe:{typeof(TEvent).Name}");
        }

        public void Emit<TEvent>(TEvent evt)
        {
            _runtime.EventBus.Publish(evt);
        }

        public IHarnessContext Fork(string scopeName)
        {
            EnsureNotDisposed();
            var child = new PluginScope(_runtime, OwnerPluginId, scopeName ?? "child", this);
            lock (_sync)
            {
                _children.Add(child);
            }
            return child;
        }

        public void DisposeScope() => Dispose();

        public void Dispose()
        {
            List<PluginScope> childrenSnapshot;
            List<EffectEntry> effectsSnapshot;

            lock (_sync)
            {
                if (_disposed) return;
                _disposed = true;
                childrenSnapshot = new List<PluginScope>(_children);
                _children.Clear();
                effectsSnapshot = new List<EffectEntry>(_effects);
                _effects.Clear();
                _localServices.Clear();
            }

            if (_parent != null)
            {
                lock (_parent._sync)
                {
                    _parent._children.Remove(this);
                }
            }

            for (int i = childrenSnapshot.Count - 1; i >= 0; i--)
            {
                SafeExecutor.Run(() => childrenSnapshot[i].Dispose(), $"DisposeChild:{ScopeId}", _runtime.Logger, out _);
            }

            for (int i = effectsSnapshot.Count - 1; i >= 0; i--)
            {
                ExecuteSingleEffect(effectsSnapshot[i]);
            }
        }

        private void ExecuteSingleEffect(EffectEntry entry)
        {
            lock (_sync)
            {
                if (entry.Executed) return;
                entry.Executed = true;
            }

            SafeExecutor.Run(entry.Disposer, $"Effect:{ScopeId}:{entry.Description}", _runtime.Logger, out _);
        }

        private void EnsureNotDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(ScopeId, $"PluginScope '{ScopeId}' has already been disposed.");
        }
    }
}
