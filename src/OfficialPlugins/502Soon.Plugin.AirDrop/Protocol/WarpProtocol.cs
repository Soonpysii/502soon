using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace Soon502.Plugin.AirDrop.Protocol
{
    public enum WarpCommand : byte
    {
        Offer = 0x01,
        Accept = 0x02,
        Reject = 0x03,
        StripeOpen = 0x04,
        StripeChunk = 0x05,
        SmallStreamOpen = 0x06,
        SmallFileFrame = 0x07,
        FileVerify = 0x08,
        Done = 0x09,
        Cancel = 0x0A,
        PingProbe = 0x0B,
        PongProbe = 0x0C
    }

    public static class WarpConstants
    {
        public const int DiscoveryPort = 45888;
        public const int DefaultTransferPort = 45889;
        public const int MaxTransferPort = 45920;
        public const string MulticastGroup = "239.255.45.88";
        public const int HeaderSize = 9;
        public const int StripeHeaderSize = 28;
        public const int SmallHeaderSize = 24;
        public const int ChunkSize = 4 * 1024 * 1024;
        public const long StripeThreshold = 4L * 1024 * 1024;
        public const int MaxFramePayload = 16 * 1024 * 1024;
        public const int MaxDatagramSize = 1024;
        public static readonly byte[] FrameMagic = { 0x57, 0x52, 0x50, 0x31 };
        public static readonly byte[] DiscoveryMagic = { 0x57, 0x44, 0x50, 0x31 };
        public static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
    }

    public sealed class PeerEndpointInfo
    {
        public string Ip { get; set; }
        public string Mask { get; set; }
        public int SpeedMbps { get; set; }
        public bool IsWifi { get; set; }
    }

    public sealed class PeerBeacon
    {
        public string InstanceId { get; set; }
        public string DeviceId { get; set; }
        public string DeviceName { get; set; }
        public string OsLabel { get; set; }
        public int TcpPort { get; set; }
        public bool IsLeave { get; set; }
        public List<PeerEndpointInfo> Endpoints { get; set; } = new List<PeerEndpointInfo>();
    }

    public sealed class OfferFileEntry
    {
        public int FileId { get; set; }
        public string RelativePath { get; set; }
        public long Size { get; set; }
        public long LastWriteUtcTicks { get; set; }

        [JsonIgnore]
        public string SourcePath { get; set; }
    }

    public sealed class TransferOffer
    {
        public string SessionId { get; set; }
        public string SenderInstanceId { get; set; }
        public string SenderDeviceId { get; set; }
        public string SenderName { get; set; }
        public long TotalBytes { get; set; }
        public int FileCount { get; set; }
        public int RecommendedStreams { get; set; }
        public bool IsClipboard { get; set; }
        public string ClipboardText { get; set; }
        public List<OfferFileEntry> Files { get; set; } = new List<OfferFileEntry>();
    }

    public sealed class TransferAccept
    {
        public string SessionId { get; set; }
        public string Token { get; set; }
        public int AgreedStreams { get; set; }
        public int ChunkSize { get; set; } = WarpConstants.ChunkSize;
    }

    public sealed class TransferReject
    {
        public string SessionId { get; set; }
        public string Reason { get; set; }
    }

    public sealed class StripeOpenAuth
    {
        public string SessionId { get; set; }
        public string Token { get; set; }
        public int WorkerIndex { get; set; }
    }

    public sealed class SmallStreamOpenAuth
    {
        public string SessionId { get; set; }
        public string Token { get; set; }
    }

    public sealed class TransferDone
    {
        public string SessionId { get; set; }
        public bool Success { get; set; }
        public int VerifiedFiles { get; set; }
        public long ElapsedMs { get; set; }
        public string Error { get; set; }
    }

    public sealed class CancelPayload
    {
        public string SessionId { get; set; }
        public string Reason { get; set; }
    }

    public enum TransferState
    {
        Preparing = 0,
        WaitingForAccept = 1,
        Transferring = 2,
        Completed = 3,
        Failed = 4,
        Canceled = 5,
        Rejected = 6
    }

    public sealed class TransferProgressSnapshot
    {
        public string SessionId { get; set; }
        public string PeerInstanceId { get; set; }
        public string PeerName { get; set; }
        public bool IsSending { get; set; }
        public long BytesTransferred { get; set; }
        public long TotalBytes { get; set; }
        public double SpeedBytesPerSec { get; set; }
        public double PeakBytesPerSec { get; set; }
        public long ElapsedMs { get; set; }
        public double EtaSeconds { get; set; }
        public int FilesTotal { get; set; }
        public TransferState State { get; set; }
        public string Message { get; set; }

        public double Progress => TotalBytes <= 0 ? (State == TransferState.Completed ? 1.0 : 0.0) : Math.Min(1.0, (double)BytesTransferred / TotalBytes);
    }

    public sealed class XxHash64State
    {
        private const ulong P1 = 11400714785074694791UL;
        private const ulong P2 = 14029467366897019727UL;
        private const ulong P3 = 1609587929392839161UL;
        private const ulong P4 = 9650029242287828579UL;
        private const ulong P5 = 2870177450012600261UL;

        private readonly ulong _seed;
        private readonly byte[] _buffer = new byte[32];
        private int _bufferLength;
        private ulong _totalLength;
        private ulong _v1;
        private ulong _v2;
        private ulong _v3;
        private ulong _v4;

        public XxHash64State(ulong seed = 0)
        {
            _seed = seed;
            Reset();
        }

        public void Reset()
        {
            _v1 = _seed + P1 + P2;
            _v2 = _seed + P2;
            _v3 = _seed;
            _v4 = _seed - P1;
            _bufferLength = 0;
            _totalLength = 0;
        }

        private static ulong RotateLeft(ulong value, int bits)
        {
            return (value << bits) | (value >> (64 - bits));
        }

        private static ulong Round(ulong acc, ulong input)
        {
            acc += input * P2;
            acc = RotateLeft(acc, 31);
            acc *= P1;
            return acc;
        }

        private static ulong MergeRound(ulong acc, ulong val)
        {
            val = Round(0, val);
            acc ^= val;
            acc = acc * P1 + P4;
            return acc;
        }

        private static ulong ReadU64(byte[] data, int offset)
        {
            return (ulong)data[offset]
                | ((ulong)data[offset + 1] << 8)
                | ((ulong)data[offset + 2] << 16)
                | ((ulong)data[offset + 3] << 24)
                | ((ulong)data[offset + 4] << 32)
                | ((ulong)data[offset + 5] << 40)
                | ((ulong)data[offset + 6] << 48)
                | ((ulong)data[offset + 7] << 56);
        }

        private static uint ReadU32(byte[] data, int offset)
        {
            return (uint)data[offset]
                | ((uint)data[offset + 1] << 8)
                | ((uint)data[offset + 2] << 16)
                | ((uint)data[offset + 3] << 24);
        }

        private void ProcessStripe(byte[] data, int offset)
        {
            _v1 = Round(_v1, ReadU64(data, offset));
            _v2 = Round(_v2, ReadU64(data, offset + 8));
            _v3 = Round(_v3, ReadU64(data, offset + 16));
            _v4 = Round(_v4, ReadU64(data, offset + 24));
        }

        public void Update(byte[] data, int offset, int length)
        {
            if (data == null || length <= 0) return;
            _totalLength += (ulong)length;
            int index = offset;
            int remaining = length;

            if (_bufferLength + remaining < 32)
            {
                Buffer.BlockCopy(data, index, _buffer, _bufferLength, remaining);
                _bufferLength += remaining;
                return;
            }

            if (_bufferLength > 0)
            {
                int fill = 32 - _bufferLength;
                Buffer.BlockCopy(data, index, _buffer, _bufferLength, fill);
                ProcessStripe(_buffer, 0);
                index += fill;
                remaining -= fill;
                _bufferLength = 0;
            }

            while (remaining >= 32)
            {
                ProcessStripe(data, index);
                index += 32;
                remaining -= 32;
            }

            if (remaining > 0)
            {
                Buffer.BlockCopy(data, index, _buffer, 0, remaining);
                _bufferLength = remaining;
            }
        }

        public ulong FinalizeHash()
        {
            ulong h;
            if (_totalLength >= 32)
            {
                h = RotateLeft(_v1, 1) + RotateLeft(_v2, 7) + RotateLeft(_v3, 12) + RotateLeft(_v4, 18);
                h = MergeRound(h, _v1);
                h = MergeRound(h, _v2);
                h = MergeRound(h, _v3);
                h = MergeRound(h, _v4);
            }
            else
            {
                h = _seed + P5;
            }

            h += _totalLength;
            int index = 0;
            int remaining = _bufferLength;

            while (remaining >= 8)
            {
                ulong k1 = Round(0, ReadU64(_buffer, index));
                h ^= k1;
                h = RotateLeft(h, 27) * P1 + P4;
                index += 8;
                remaining -= 8;
            }

            if (remaining >= 4)
            {
                h ^= (ulong)ReadU32(_buffer, index) * P1;
                h = RotateLeft(h, 23) * P2 + P3;
                index += 4;
                remaining -= 4;
            }

            while (remaining > 0)
            {
                h ^= (ulong)_buffer[index] * P5;
                h = RotateLeft(h, 11) * P1;
                index++;
                remaining--;
            }

            h ^= h >> 33;
            h *= P2;
            h ^= h >> 29;
            h *= P3;
            h ^= h >> 32;
            return h;
        }
    }

    public static class XxHash64
    {
        public static ulong Compute(byte[] data, int offset, int length)
        {
            var state = new XxHash64State();
            state.Update(data, offset, length);
            return state.FinalizeHash();
        }

        public static ulong Compute(byte[] data)
        {
            if (data == null) return new XxHash64State().FinalizeHash();
            return Compute(data, 0, data.Length);
        }
    }

    public sealed class FixedBufferPool
    {
        private readonly ConcurrentBag<byte[]> _bag = new ConcurrentBag<byte[]>();
        private readonly int _maxBlocks;
        private int _count;

        public FixedBufferPool(int maxBlocks = 16)
        {
            _maxBlocks = maxBlocks;
        }

        public static int BlockSize => WarpConstants.ChunkSize;

        public byte[] Rent()
        {
            if (_bag.TryTake(out var buffer))
            {
                Interlocked.Decrement(ref _count);
                return buffer;
            }
            return new byte[BlockSize];
        }

        public void Return(byte[] buffer)
        {
            if (buffer == null || buffer.Length != BlockSize) return;
            if (Interlocked.Increment(ref _count) <= _maxBlocks)
            {
                _bag.Add(buffer);
            }
            else
            {
                Interlocked.Decrement(ref _count);
            }
        }
    }

    public static class WarpFraming
    {
        public static void ConfigureHighThroughputSocket(Socket socket)
        {
            if (socket == null) return;
            try { socket.NoDelay = true; } catch { }
            try { socket.SendBufferSize = 4 * 1024 * 1024; } catch { }
            try { socket.ReceiveBufferSize = 4 * 1024 * 1024; } catch { }
            try { socket.SendTimeout = 30000; } catch { }
            try { socket.ReceiveTimeout = 30000; } catch { }
        }

        public static async Task ReadExactAsync(Stream stream, byte[] buffer, int offset, int count, CancellationToken ct)
        {
            int read = 0;
            while (read < count)
            {
                ct.ThrowIfCancellationRequested();
                int n;
                try
                {
                    n = await stream.ReadAsync(buffer, offset + read, count - read, ct).ConfigureAwait(false);
                }
                catch (IOException)
                {
                    if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                    throw;
                }
                catch (ObjectDisposedException)
                {
                    if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                    throw;
                }
                if (n <= 0)
                {
                    if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                    throw new EndOfStreamException("连接已关闭");
                }
                read += n;
            }
        }

        public static async Task<bool> ReadFrameHeaderAsync(Stream stream, byte[] header, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            int first;
            try
            {
                first = await stream.ReadAsync(header, 0, 1, ct).ConfigureAwait(false);
            }
            catch (IOException)
            {
                if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                return false;
            }
            catch (ObjectDisposedException)
            {
                if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                return false;
            }
            if (first <= 0)
            {
                if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                return false;
            }
            await ReadExactAsync(stream, header, 1, WarpConstants.HeaderSize - 1, ct).ConfigureAwait(false);
            if (header[0] != WarpConstants.FrameMagic[0] || header[1] != WarpConstants.FrameMagic[1] ||
                header[2] != WarpConstants.FrameMagic[2] || header[3] != WarpConstants.FrameMagic[3])
            {
                throw new InvalidDataException("协议魔数不匹配");
            }
            return true;
        }

        public static CancellationTokenRegistration BindSocketCancellation(Socket socket, CancellationToken ct)
        {
            if (socket == null || !ct.CanBeCanceled) return default(CancellationTokenRegistration);
            return ct.Register(() =>
            {
                try { socket.Close(); } catch { }
            });
        }

        public static WarpCommand GetCommand(byte[] header)
        {
            return (WarpCommand)header[4];
        }

        public static int GetPayloadLength(byte[] header)
        {
            int len = header[5] | (header[6] << 8) | (header[7] << 16) | (header[8] << 24);
            if (len < 0 || len > WarpConstants.MaxFramePayload)
                throw new InvalidDataException("帧长度非法: " + len);
            return len;
        }

        public static byte[] BuildHeader(WarpCommand command, int payloadLength)
        {
            var header = new byte[WarpConstants.HeaderSize];
            header[0] = WarpConstants.FrameMagic[0];
            header[1] = WarpConstants.FrameMagic[1];
            header[2] = WarpConstants.FrameMagic[2];
            header[3] = WarpConstants.FrameMagic[3];
            header[4] = (byte)command;
            header[5] = (byte)(payloadLength & 0xFF);
            header[6] = (byte)((payloadLength >> 8) & 0xFF);
            header[7] = (byte)((payloadLength >> 16) & 0xFF);
            header[8] = (byte)((payloadLength >> 24) & 0xFF);
            return header;
        }

        public static async Task WriteFrameAsync(Stream stream, WarpCommand command, byte[] payload, int offset, int length, CancellationToken ct)
        {
            var header = BuildHeader(command, length);
            await stream.WriteAsync(header, 0, WarpConstants.HeaderSize, ct).ConfigureAwait(false);
            if (length > 0)
            {
                await stream.WriteAsync(payload, offset, length, ct).ConfigureAwait(false);
            }
        }

        public static async Task WriteFrameAsync(Stream stream, WarpCommand command, byte[] payload, CancellationToken ct)
        {
            await WriteFrameAsync(stream, command, payload, 0, payload == null ? 0 : payload.Length, ct).ConfigureAwait(false);
        }

        public static Task WriteJsonFrameAsync(Stream stream, WarpCommand command, object value, CancellationToken ct)
        {
            string json = JsonConvert.SerializeObject(value);
            byte[] bytes = WarpConstants.Utf8NoBom.GetBytes(json);
            return WriteFrameAsync(stream, command, bytes, 0, bytes.Length, ct);
        }

        public static async Task<byte[]> ReadPayloadAsync(Stream stream, int length, CancellationToken ct)
        {
            if (length == 0) return Array.Empty<byte>();
            var payload = new byte[length];
            await ReadExactAsync(stream, payload, 0, length, ct).ConfigureAwait(false);
            return payload;
        }

        public static T ParseJson<T>(byte[] payload)
        {
            string json = WarpConstants.Utf8NoBom.GetString(payload ?? Array.Empty<byte>());
            return JsonConvert.DeserializeObject<T>(json);
        }

        public static async Task<T> ReadJsonPayloadAsync<T>(Stream stream, int length, CancellationToken ct)
        {
            byte[] payload = await ReadPayloadAsync(stream, length, ct).ConfigureAwait(false);
            return ParseJson<T>(payload);
        }

        public static async Task<object> ReadJsonFramePayloadAsync(Stream stream, int length, Type type, CancellationToken ct)
        {
            byte[] payload = await ReadPayloadAsync(stream, length, ct).ConfigureAwait(false);
            string json = WarpConstants.Utf8NoBom.GetString(payload);
            return JsonConvert.DeserializeObject(json, type);
        }

        public static void WriteInt32(byte[] buffer, int offset, int value)
        {
            buffer[offset] = (byte)(value & 0xFF);
            buffer[offset + 1] = (byte)((value >> 8) & 0xFF);
            buffer[offset + 2] = (byte)((value >> 16) & 0xFF);
            buffer[offset + 3] = (byte)((value >> 24) & 0xFF);
        }

        public static void WriteInt64(byte[] buffer, int offset, long value)
        {
            WriteUInt64(buffer, offset, unchecked((ulong)value));
        }

        public static void WriteUInt64(byte[] buffer, int offset, ulong value)
        {
            buffer[offset] = (byte)(value & 0xFF);
            buffer[offset + 1] = (byte)((value >> 8) & 0xFF);
            buffer[offset + 2] = (byte)((value >> 16) & 0xFF);
            buffer[offset + 3] = (byte)((value >> 24) & 0xFF);
            buffer[offset + 4] = (byte)((value >> 32) & 0xFF);
            buffer[offset + 5] = (byte)((value >> 40) & 0xFF);
            buffer[offset + 6] = (byte)((value >> 48) & 0xFF);
            buffer[offset + 7] = (byte)((value >> 56) & 0xFF);
        }

        public static int ReadInt32(byte[] buffer, int offset)
        {
            return buffer[offset] | (buffer[offset + 1] << 8) | (buffer[offset + 2] << 16) | (buffer[offset + 3] << 24);
        }

        public static long ReadInt64(byte[] buffer, int offset)
        {
            return unchecked((long)ReadUInt64(buffer, offset));
        }

        public static ulong ReadUInt64(byte[] buffer, int offset)
        {
            return (ulong)buffer[offset]
                | ((ulong)buffer[offset + 1] << 8)
                | ((ulong)buffer[offset + 2] << 16)
                | ((ulong)buffer[offset + 3] << 24)
                | ((ulong)buffer[offset + 4] << 32)
                | ((ulong)buffer[offset + 5] << 40)
                | ((ulong)buffer[offset + 6] << 48)
                | ((ulong)buffer[offset + 7] << 56);
        }
    }

    public static class SafePathSanitizer
    {
        private static readonly char[] InvalidChars = Path.GetInvalidFileNameChars();
        private static readonly HashSet<string> ReservedDeviceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        private static bool IsReservedDeviceName(string segment)
        {
            if (string.IsNullOrEmpty(segment)) return false;
            int dot = segment.IndexOf('.');
            string stem = dot >= 0 ? segment.Substring(0, dot) : segment;
            return ReservedDeviceNames.Contains(stem.TrimEnd());
        }

        public static string ResolveSafePath(string saveRoot, string relativePath)
        {
            if (string.IsNullOrWhiteSpace(saveRoot)) throw new ArgumentException("保存目录无效");
            string root = Path.GetFullPath(saveRoot);
            if (!root.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                root += Path.DirectorySeparatorChar;
            string cleaned = SanitizeRelative(relativePath);
            string combined = Path.GetFullPath(Path.Combine(root, cleaned));
            if (!combined.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("路径越界");
            if (string.Equals(combined, root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("目标路径无效");
            return combined;
        }

        public static string SanitizeRelative(string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath)) return "unnamed";
            string normalized = relativePath.Replace('\\', '/').Replace(':', '_').TrimStart('/');
            string[] parts = normalized.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            var cleaned = new List<string>();
            for (int p = 0; p < parts.Length; p++)
            {
                string segment = parts[p].Trim();
                if (segment.Length == 0 || segment == "." || segment == "..") continue;
                char[] chars = segment.ToCharArray();
                for (int i = 0; i < chars.Length; i++)
                {
                    if (Array.IndexOf(InvalidChars, chars[i]) >= 0) chars[i] = '_';
                }
                string seg = new string(chars).Trim().TrimEnd('.');
                if (string.IsNullOrEmpty(seg) || seg == "." || seg == "..") seg = "_";
                if (IsReservedDeviceName(seg)) seg = "_" + seg;
                cleaned.Add(seg);
            }
            if (cleaned.Count == 0) return "unnamed";
            return string.Join(Path.DirectorySeparatorChar.ToString(), cleaned.ToArray());
        }

        public static string EnsureUniquePath(string fullPath)
        {
            if (!File.Exists(fullPath) && !Directory.Exists(fullPath)) return fullPath;
            string dir = Path.GetDirectoryName(fullPath);
            string name = Path.GetFileNameWithoutExtension(fullPath);
            string ext = Path.GetExtension(fullPath);
            for (int i = 1; i < 10000; i++)
            {
                string candidate = Path.Combine(dir, name + " (" + i + ")" + ext);
                if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
            }
            return Path.Combine(dir, name + "_" + Guid.NewGuid().ToString("N") + ext);
        }
    }
}
