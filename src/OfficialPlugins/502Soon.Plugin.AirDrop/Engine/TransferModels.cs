using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Soon502.Plugin.AirDrop.Protocol;

namespace Soon502.Plugin.AirDrop.Engine
{
    public sealed class OfferDecision
    {
        public bool Allow { get; set; }
        public string SaveDirectory { get; set; }
        public string Reason { get; set; }

        public static OfferDecision Accept(string saveDirectory)
        {
            return new OfferDecision { Allow = true, SaveDirectory = saveDirectory };
        }

        public static OfferDecision Reject(string reason)
        {
            return new OfferDecision { Allow = false, Reason = string.IsNullOrWhiteSpace(reason) ? "对方已拒绝" : reason };
        }
    }

    public sealed class IncomingOfferEventArgs
    {
        private readonly TaskCompletionSource<OfferDecision> _tcs =
            new TaskCompletionSource<OfferDecision>(TaskCreationOptions.RunContinuationsAsynchronously);

        public IncomingOfferEventArgs(TransferOffer offer, string remoteIp)
        {
            Offer = offer;
            RemoteIp = remoteIp;
        }

        public TransferOffer Offer { get; }
        public string RemoteIp { get; }
        public Task<OfferDecision> Decision => _tcs.Task;

        public void Complete(OfferDecision decision)
        {
            _tcs.TrySetResult(decision ?? OfferDecision.Reject("已拒绝"));
        }
    }

    public sealed class TransferSessionResult
    {
        public string SessionId { get; set; }
        public string PeerInstanceId { get; set; }
        public string PeerName { get; set; }
        public bool IsSending { get; set; }
        public bool Success { get; set; }
        public bool Canceled { get; set; }
        public bool Rejected { get; set; }
        public string Error { get; set; }
        public string Reason { get; set; }
        public string SaveDirectory { get; set; }
        public int FileCount { get; set; }
        public long TotalBytes { get; set; }
        public long ElapsedMs { get; set; }
        public double AverageSpeed { get; set; }
        public double PeakSpeed { get; set; }
        public bool IsClipboard { get; set; }
        public string ClipboardText { get; set; }
        public List<string> FilePaths { get; set; } = new List<string>();
    }
}
