using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Soon502.Harness.Abstractions
{
    public enum TagQuality
    {
        Good = 0,
        Uncertain = 1,
        Bad = 2,
        Disconnected = 3
    }

    public sealed class TagSnapshot
    {
        public string Channel { get; set; }
        public string TagName { get; set; }
        public object Value { get; set; }
        public TagQuality Quality { get; set; } = TagQuality.Good;
        public string Unit { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.Now;
    }

    public sealed class TagWriteResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }

        public static TagWriteResult Ok(string message = null) => new TagWriteResult { Success = true, Message = message };
        public static TagWriteResult Fail(string message) => new TagWriteResult { Success = false, Message = message };
    }

    public interface ITagBusService
    {
        void PublishTag(string channel, string tagName, object value, TagQuality quality = TagQuality.Good, string unit = null);
        bool TryReadTag(string channel, string tagName, out TagSnapshot snapshot);
        IReadOnlyList<TagSnapshot> GetAllTags(string channelFilter = null);

        IDisposable Subscribe(string channelFilter, Action<TagSnapshot> handler);

        IDisposable RegisterWriteHandler(string channel, Func<string, object, CancellationToken, Task<TagWriteResult>> handler);

        Task<TagWriteResult> WriteTagAsync(string channel, string tagName, object value, CancellationToken ct = default);
    }

    public interface IWindowLifecycleAware
    {
        bool CanClose(out string reason);
        void OnActivated();
        void OnDeactivated();
    }
}
