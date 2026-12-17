using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Soon502.Harness.Abstractions;

namespace Soon502.Harness.Core.Runtime
{
    public sealed class ActionDisposable : IDisposable
    {
        private Action _dispose;
        private int _disposed;

        public ActionDisposable(Action dispose)
        {
            _dispose = dispose;
        }

        public void Dispose()
        {
            if (System.Threading.Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                var action = _dispose;
                _dispose = null;
                action?.Invoke();
            }
        }
    }

    public static class SafeExecutor
    {
        public static bool Run(Action action, string source, ILogService logger, out Exception captured)
        {
            captured = null;
            try
            {
                action?.Invoke();
                return true;
            }
            catch (Exception ex)
            {
                captured = ex;
                try
                {
                    logger?.Log(LogLevel.Error, source ?? "SafeExecutor", ex.Message, ex);
                }
                catch
                {
                }
                return false;
            }
        }

        public static T Run<T>(Func<T> func, string source, ILogService logger, T fallback, out Exception captured)
        {
            captured = null;
            try
            {
                return func != null ? func() : fallback;
            }
            catch (Exception ex)
            {
                captured = ex;
                try
                {
                    logger?.Log(LogLevel.Error, source ?? "SafeExecutor", ex.Message, ex);
                }
                catch
                {
                }
                return fallback;
            }
        }
    }

    public sealed class TypedEventBus
    {
        private readonly ConcurrentDictionary<Type, List<Subscription>> _subscriptions = new ConcurrentDictionary<Type, List<Subscription>>();
        private readonly object _sync = new object();
        private readonly Func<ILogService> _loggerAccessor;

        private sealed class Subscription
        {
            public string Owner { get; set; }
            public Delegate Handler { get; set; }
        }

        public TypedEventBus(Func<ILogService> loggerAccessor)
        {
            _loggerAccessor = loggerAccessor;
        }

        public IDisposable Subscribe<TEvent>(string owner, Action<TEvent> handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            var sub = new Subscription { Owner = owner ?? "anonymous", Handler = handler };
            lock (_sync)
            {
                var list = _subscriptions.GetOrAdd(typeof(TEvent), _ => new List<Subscription>());
                list.Add(sub);
            }

            return new ActionDisposable(() =>
            {
                lock (_sync)
                {
                    if (_subscriptions.TryGetValue(typeof(TEvent), out var list))
                    {
                        list.Remove(sub);
                    }
                }
            });
        }

        public void Publish<TEvent>(TEvent evt)
        {
            List<Subscription> snapshot;
            lock (_sync)
            {
                if (!_subscriptions.TryGetValue(typeof(TEvent), out var list) || list.Count == 0)
                    return;
                snapshot = list.ToList();
            }

            var logger = _loggerAccessor?.Invoke();
            foreach (var sub in snapshot)
            {
                if (sub.Handler is Action<TEvent> typed)
                {
                    SafeExecutor.Run(() => typed(evt), $"EventBus:{sub.Owner}->{typeof(TEvent).Name}", logger, out _);
                }
            }
        }
    }
}
