using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace Soon502.Harness.Core.Resilience
{
    public sealed class BoundedRingBuffer<T>
    {
        private readonly T[] _buffer;
        private readonly object _sync = new object();
        private int _head;
        private int _count;
        private long _droppedCount;

        public int Capacity => _buffer.Length;
        public long DroppedCount { get { lock (_sync) return _droppedCount; } }
        public int Count { get { lock (_sync) return _count; } }

        public BoundedRingBuffer(int capacity = 5000)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            _buffer = new T[capacity];
        }

        public void Add(T item)
        {
            lock (_sync)
            {
                if (_count < _buffer.Length)
                {
                    int idx = (_head + _count) % _buffer.Length;
                    _buffer[idx] = item;
                    _count++;
                }
                else
                {
                    _buffer[_head] = item;
                    _head = (_head + 1) % _buffer.Length;
                    _droppedCount++;
                }
            }
        }

        public IReadOnlyList<T> Snapshot()
        {
            lock (_sync)
            {
                var result = new T[_count];
                for (int i = 0; i < _count; i++)
                {
                    result[i] = _buffer[(_head + i) % _buffer.Length];
                }
                return result;
            }
        }

        public void Clear()
        {
            lock (_sync)
            {
                Array.Clear(_buffer, 0, _buffer.Length);
                _head = 0;
                _count = 0;
                _droppedCount = 0;
            }
        }
    }

    public enum ResilienceState
    {
        Disconnected = 0,
        Connecting = 1,
        Connected = 2,
        Degraded = 3,
        Reconnecting = 4,
        CircuitOpen = 5
    }

    public sealed class ChannelResilienceGuard
    {
        private readonly object _sync = new object();
        private readonly int _degradeThreshold;
        private readonly int _circuitBreakThreshold;
        private readonly TimeSpan _baseDelay;
        private readonly TimeSpan _maxDelay;
        private readonly Random _jitter = new Random();

        private int _consecutiveFailures;
        private int _reconnectAttempt;

        public ResilienceState State { get; private set; } = ResilienceState.Disconnected;
        public int ConsecutiveFailures { get { lock (_sync) return _consecutiveFailures; } }
        public int ReconnectAttempt { get { lock (_sync) return _reconnectAttempt; } }
        public string LastFailureMessage { get; private set; }

        public event Action<ResilienceState, string> StateChanged;

        public ChannelResilienceGuard(
            int degradeThreshold = 2,
            int circuitBreakThreshold = 5,
            int baseDelayMs = 1000,
            int maxDelayMs = 10000)
        {
            _degradeThreshold = Math.Max(1, degradeThreshold);
            _circuitBreakThreshold = Math.Max(_degradeThreshold, circuitBreakThreshold);
            _baseDelay = TimeSpan.FromMilliseconds(Math.Max(200, baseDelayMs));
            _maxDelay = TimeSpan.FromMilliseconds(Math.Max(baseDelayMs, maxDelayMs));
        }

        public void MarkConnecting(string detail = null) => Transition(ResilienceState.Connecting, detail ?? "正在连接...");

        public void MarkConnected(string detail = null)
        {
            lock (_sync)
            {
                _consecutiveFailures = 0;
                _reconnectAttempt = 0;
                LastFailureMessage = null;
            }
            Transition(ResilienceState.Connected, detail ?? "连接稳定");
        }

        public void MarkDisconnected(string detail = null)
        {
            lock (_sync)
            {
                _consecutiveFailures = 0;
                _reconnectAttempt = 0;
            }
            Transition(ResilienceState.Disconnected, detail ?? "已断开");
        }

        public bool RecordFailure(string errorMessage)
        {
            ResilienceState next;
            bool shouldReconnect = false;
            lock (_sync)
            {
                _consecutiveFailures++;
                LastFailureMessage = errorMessage;

                if (_consecutiveFailures >= _circuitBreakThreshold)
                {
                    next = ResilienceState.CircuitOpen;
                    shouldReconnect = true;
                }
                else if (_consecutiveFailures >= _degradeThreshold)
                {
                    next = ResilienceState.Degraded;
                }
                else
                {
                    next = State;
                }
            }

            Transition(next, errorMessage);
            return shouldReconnect;
        }

        public TimeSpan BeginReconnectAttempt(string reason = null)
        {
            int attempt;
            int jitterMs;
            lock (_sync)
            {
                _reconnectAttempt++;
                attempt = _reconnectAttempt;
                jitterMs = _jitter.Next(0, 250);
            }

            double factor = Math.Pow(2, Math.Min(attempt - 1, 6));
            double ms = Math.Min(_maxDelay.TotalMilliseconds, _baseDelay.TotalMilliseconds * factor) + jitterMs;
            Transition(ResilienceState.Reconnecting, reason ?? $"第 {attempt} 次自动重连 ({ms:F0}ms 后)...");
            return TimeSpan.FromMilliseconds(ms);
        }

        private void Transition(ResilienceState newState, string message)
        {
            bool changed;
            lock (_sync)
            {
                changed = State != newState || !string.IsNullOrEmpty(message);
                State = newState;
            }
            if (changed)
            {
                StateChanged?.Invoke(newState, message);
            }
        }
    }

    public static class HexUtility
    {
        public static string ToHexString(byte[] data, int offset = 0, int count = -1)
        {
            if (data == null || data.Length == 0) return string.Empty;
            int len = count < 0 ? data.Length - offset : Math.Min(count, data.Length - offset);
            if (len <= 0) return string.Empty;

            var sb = new StringBuilder(len * 3);
            for (int i = 0; i < len; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(data[offset + i].ToString("X2"));
            }
            return sb.ToString();
        }

        public static byte[] ParseHex(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return Array.Empty<byte>();
            var cleaned = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                if (Uri.IsHexDigit(c)) cleaned.Append(c);
            }

            if (cleaned.Length == 0) return Array.Empty<byte>();
            if (cleaned.Length % 2 != 0) cleaned.Insert(cleaned.Length - 1, '0');

            var bytes = new byte[cleaned.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = byte.Parse(cleaned.ToString(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            }
            return bytes;
        }

        public static string Utf8TextToHex(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            return ToHexString(Encoding.UTF8.GetBytes(text));
        }

        public static bool TryHexToUtf8Text(string hexText, out string text, out string reason)
        {
            text = string.Empty;
            reason = null;
            if (string.IsNullOrWhiteSpace(hexText)) return true;

            var cleaned = new StringBuilder(hexText.Length);
            for (int i = 0; i < hexText.Length; i++)
            {
                char c = hexText[i];
                if (c == '0' && i + 1 < hexText.Length && (hexText[i + 1] == 'x' || hexText[i + 1] == 'X'))
                {
                    i++;
                    continue;
                }
                if (char.IsWhiteSpace(c) || c == ',' || c == '-' || c == ';') continue;
                if (!Uri.IsHexDigit(c))
                {
                    reason = "当前内容包含非十六进制字符，已保留原内容";
                    return false;
                }
                cleaned.Append(c);
            }

            if (cleaned.Length == 0) return true;
            if (cleaned.Length % 2 != 0)
            {
                reason = "十六进制字符长度为奇数，已保留原内容";
                return false;
            }

            var bytes = new byte[cleaned.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = byte.Parse(cleaned.ToString(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                byte b = bytes[i];
                if (b == 0x00 || (b < 0x20 && b != 0x09 && b != 0x0A && b != 0x0D) || b == 0x7F)
                {
                    reason = "当前 HEX 含不可见控制字节，已保留原内容以防数据丢失";
                    return false;
                }
            }

            try
            {
                var strictUtf8 = new UTF8Encoding(false, throwOnInvalidBytes: true);
                text = strictUtf8.GetString(bytes);
                return true;
            }
            catch (DecoderFallbackException)
            {
                reason = "当前 HEX 非有效 UTF-8 文本，已保留原内容以防乱码";
                return false;
            }
        }

        public static byte[] AppendModbusCrc16(byte[] payload)
        {
            if (payload == null) return Array.Empty<byte>();
            ushort crc = ComputeModbusCrc16(payload, 0, payload.Length);
            var output = new byte[payload.Length + 2];
            Buffer.BlockCopy(payload, 0, output, 0, payload.Length);
            output[payload.Length] = (byte)(crc & 0xFF);
            output[payload.Length + 1] = (byte)((crc >> 8) & 0xFF);
            return output;
        }

        public static ushort ComputeModbusCrc16(byte[] data, int offset, int length)
        {
            ushort crc = 0xFFFF;
            for (int i = offset; i < offset + length; i++)
            {
                crc ^= data[i];
                for (int bit = 0; bit < 8; bit++)
                {
                    if ((crc & 0x0001) != 0)
                    {
                        crc >>= 1;
                        crc ^= 0xA001;
                    }
                    else
                    {
                        crc >>= 1;
                    }
                }
            }
            return crc;
        }

        public static void ApplyIndustrialKeepAlive(Socket socket, uint keepAliveTimeMs = 5000, uint keepAliveIntervalMs = 1000)
        {
            if (socket == null) return;
            try
            {
                socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                var inOptionValues = new byte[12];
                BitConverter.GetBytes((uint)1).CopyTo(inOptionValues, 0);
                BitConverter.GetBytes(keepAliveTimeMs).CopyTo(inOptionValues, 4);
                BitConverter.GetBytes(keepAliveIntervalMs).CopyTo(inOptionValues, 8);
                socket.IOControl(IOControlCode.KeepAliveValues, inOptionValues, null);
            }
            catch
            {
            }
        }
    }
}
