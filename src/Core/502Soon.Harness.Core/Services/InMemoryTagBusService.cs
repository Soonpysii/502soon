using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Soon502.Harness.Abstractions;
using Soon502.Harness.Core.Runtime;

namespace Soon502.Harness.Core.Services
{
    public sealed class InMemoryTagBusService : ITagBusService
    {
        private sealed class Subscription
        {
            public string ChannelFilter;
            public Action<TagSnapshot> Handler;
        }

        private readonly ILogService _logger;
        private readonly ConcurrentDictionary<string, TagSnapshot> _tags =
            new ConcurrentDictionary<string, TagSnapshot>(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, Func<string, object, CancellationToken, Task<TagWriteResult>>> _writers =
            new ConcurrentDictionary<string, Func<string, object, CancellationToken, Task<TagWriteResult>>>(StringComparer.OrdinalIgnoreCase);

        private readonly object _subLock = new object();
        private volatile Subscription[] _subscribers = Array.Empty<Subscription>();

        public InMemoryTagBusService(ILogService logger = null)
        {
            _logger = logger;
        }

        private static string MakeKey(string channel, string tagName) => $"{channel ?? string.Empty}::{tagName ?? string.Empty}";

        public void PublishTag(string channel, string tagName, object value, TagQuality quality = TagQuality.Good, string unit = null)
        {
            if (string.IsNullOrWhiteSpace(tagName)) return;
            string ch = channel ?? string.Empty;
            var snap = new TagSnapshot
            {
                Channel = ch,
                TagName = tagName,
                Value = value,
                Quality = quality,
                Unit = unit,
                Timestamp = DateTime.Now
            };

            _tags[MakeKey(ch, tagName)] = snap;

            var subs = _subscribers;
            for (int i = 0; i < subs.Length; i++)
            {
                var sub = subs[i];
                if (!Matches(sub.ChannelFilter, ch)) continue;
                try
                {
                    sub.Handler(snap);
                }
                catch (Exception ex)
                {
                    _logger?.Log(LogLevel.Error, "TagBus", $"点位订阅者异常已隔离 ({ch}.{tagName}): {ex.Message}", ex);
                }
            }
        }

        public bool TryReadTag(string channel, string tagName, out TagSnapshot snapshot)
        {
            return _tags.TryGetValue(MakeKey(channel, tagName), out snapshot);
        }

        public IReadOnlyList<TagSnapshot> GetAllTags(string channelFilter = null)
        {
            if (string.IsNullOrWhiteSpace(channelFilter) || channelFilter == "*")
                return _tags.Values.ToList();

            return _tags.Values
                .Where(t => string.Equals(t.Channel, channelFilter, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        public IDisposable Subscribe(string channelFilter, Action<TagSnapshot> handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            var entry = new Subscription
            {
                ChannelFilter = string.IsNullOrWhiteSpace(channelFilter) ? "*" : channelFilter.Trim(),
                Handler = handler
            };

            lock (_subLock)
            {
                var next = new Subscription[_subscribers.Length + 1];
                Array.Copy(_subscribers, next, _subscribers.Length);
                next[_subscribers.Length] = entry;
                _subscribers = next;
            }

            return new ActionDisposable(() =>
            {
                lock (_subLock)
                {
                    var cur = _subscribers;
                    int idx = Array.IndexOf(cur, entry);
                    if (idx < 0) return;
                    var next = new Subscription[cur.Length - 1];
                    if (idx > 0) Array.Copy(cur, 0, next, 0, idx);
                    if (idx < cur.Length - 1) Array.Copy(cur, idx + 1, next, idx, cur.Length - idx - 1);
                    _subscribers = next;
                }
            });
        }

        public IDisposable RegisterWriteHandler(string channel, Func<string, object, CancellationToken, Task<TagWriteResult>> handler)
        {
            if (string.IsNullOrWhiteSpace(channel)) throw new ArgumentNullException(nameof(channel));
            if (handler == null) throw new ArgumentNullException(nameof(handler));

            _writers[channel] = handler;
            return new ActionDisposable(() =>
            {
                if (_writers.TryGetValue(channel, out var current) && ReferenceEquals(current, handler))
                {
                    _writers.TryRemove(channel, out _);
                }
            });
        }

        public async Task<TagWriteResult> WriteTagAsync(string channel, string tagName, object value, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(channel) || string.IsNullOrWhiteSpace(tagName))
                return TagWriteResult.Fail("通道名或点位名不能为空。");

            if (!_writers.TryGetValue(channel, out var writer))
                return TagWriteResult.Fail($"通道 '{channel}' 未注册写入驱动。");

            try
            {
                return await writer(tagName, value, ct).ConfigureAwait(false) ?? TagWriteResult.Ok();
            }
            catch (Exception ex)
            {
                _logger?.Log(LogLevel.Error, "TagBus", $"写入点位异常 ({channel}.{tagName}): {ex.Message}", ex);
                return TagWriteResult.Fail(ex.Message);
            }
        }

        private static bool Matches(string filter, string channel)
        {
            if (string.IsNullOrEmpty(filter) || filter == "*") return true;
            return string.Equals(filter, channel, StringComparison.OrdinalIgnoreCase);
        }
    }
}
