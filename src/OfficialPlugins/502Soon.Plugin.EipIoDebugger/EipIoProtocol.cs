using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Soon502.Plugin.EipIoDebugger
{
    public sealed class CipExplicitResponse
    {
        public bool IsSuccess => GeneralStatus == 0x00;
        public byte ReplyService { get; set; }
        public byte GeneralStatus { get; set; }
        public ushort[] ExtendedStatus { get; set; } = Array.Empty<ushort>();
        public byte[] Data { get; set; } = Array.Empty<byte>();
        public string StatusDescription => EipIoCodec.DescribeCipStatus(GeneralStatus, ExtendedStatus);
    }

    public sealed class Class1IoConfig
    {
        public string DeviceIp { get; set; }
        public int TcpPort { get; set; } = 44818;
        public string LocalBindIp { get; set; } = "0.0.0.0";
        public ushort ConfigInstance { get; set; }
        public ushort OutputInstance { get; set; } = 100;
        public int OutputBytes { get; set; } = 4;
        public ushort InputInstance { get; set; } = 101;
        public int InputBytes { get; set; } = 4;
        public int RpiMs { get; set; } = 50;
        public bool IncludeO2TRunIdleHeader { get; set; } = true;
        public bool IncludeT2ORunIdleHeader { get; set; }
    }

    public sealed class ForwardOpenResult
    {
        public bool IsSuccess { get; set; }
        public byte GeneralStatus { get; set; }
        public ushort[] ExtendedStatus { get; set; } = Array.Empty<ushort>();
        public uint O2TConnectionId { get; set; }
        public uint T2OConnectionId { get; set; }
        public ushort ConnectionSerial { get; set; }
        public ushort OriginatorVendorId { get; set; }
        public uint OriginatorSerial { get; set; }
        public uint O2TApiUs { get; set; }
        public uint T2OApiUs { get; set; }
        public string StatusText => EipIoCodec.DescribeCipStatus(GeneralStatus, ExtendedStatus);
    }

    public static class EipIoCodec
    {
        public const int DefaultTcpPort = 44818;
        public const int DefaultUdpIoPort = 2222;

        public const ushort CmdRegisterSession = 0x0065;
        public const ushort CmdUnregisterSession = 0x0066;
        public const ushort CmdSendRRData = 0x006F;

        public static byte[] BuildRegisterSession()
        {
            var pkt = new byte[28];
            WriteUInt16(pkt, 0, CmdRegisterSession);
            WriteUInt16(pkt, 2, 4);
            WriteUInt16(pkt, 24, 1);
            WriteUInt16(pkt, 26, 0);
            return pkt;
        }

        public static byte[] BuildUnregisterSession(uint sessionHandle)
        {
            var pkt = new byte[24];
            WriteUInt16(pkt, 0, CmdUnregisterSession);
            WriteUInt32(pkt, 4, sessionHandle);
            return pkt;
        }

        public static byte[] BuildLogicalEpath(ushort classId, ushort instanceId, ushort? attributeId = null)
        {
            var list = new List<byte>(12);
            AppendLogicalSegment(list, 0x20, 0x21, classId);
            AppendLogicalSegment(list, 0x24, 0x25, instanceId);
            if (attributeId.HasValue)
            {
                AppendLogicalSegment(list, 0x30, 0x31, attributeId.Value);
            }
            return list.ToArray();
        }

        public static byte[] BuildConnectionPath(ushort configInst, ushort outInst, ushort inInst)
        {
            var list = new List<byte>(16);
            AppendLogicalSegment(list, 0x20, 0x21, 0x04);
            if (configInst > 0)
            {
                AppendLogicalSegment(list, 0x24, 0x25, configInst);
            }
            if (outInst > 0)
            {
                AppendLogicalSegment(list, 0x2C, 0x2D, outInst);
            }
            if (inInst > 0)
            {
                AppendLogicalSegment(list, 0x2C, 0x2D, inInst);
            }
            return list.ToArray();
        }

        private static void AppendLogicalSegment(List<byte> list, byte seg8, byte seg16, ushort value)
        {
            if (value <= 0xFF)
            {
                list.Add(seg8);
                list.Add((byte)value);
            }
            else
            {
                list.Add(seg16);
                list.Add(0x00);
                list.Add((byte)(value & 0xFF));
                list.Add((byte)(value >> 8));
            }
        }

        public static byte[] BuildSendRRData(uint sessionHandle, byte[] cipPayload, ushort timeoutSec = 5)
        {
            int dataLen = 6 + 2 + 4 + 4 + cipPayload.Length;
            var pkt = new byte[24 + dataLen];
            WriteUInt16(pkt, 0, CmdSendRRData);
            WriteUInt16(pkt, 2, (ushort)dataLen);
            WriteUInt32(pkt, 4, sessionHandle);

            int p = 24;
            WriteUInt32(pkt, p, 0); p += 4;
            WriteUInt16(pkt, p, timeoutSec); p += 2;
            WriteUInt16(pkt, p, 2); p += 2;

            WriteUInt16(pkt, p, 0x0000); p += 2;
            WriteUInt16(pkt, p, 0x0000); p += 2;

            WriteUInt16(pkt, p, 0x00B2); p += 2;
            WriteUInt16(pkt, p, (ushort)cipPayload.Length); p += 2;
            Buffer.BlockCopy(cipPayload, 0, pkt, p, cipPayload.Length);
            return pkt;
        }

        public static byte[] BuildExplicitCipRequest(byte serviceCode, ushort classId, ushort instanceId, ushort? attributeId, byte[] requestData)
        {
            var path = BuildLogicalEpath(classId, instanceId, attributeId);
            int extraLen = requestData?.Length ?? 0;
            var cip = new byte[2 + path.Length + extraLen];
            cip[0] = serviceCode;
            cip[1] = (byte)(path.Length / 2);
            Buffer.BlockCopy(path, 0, cip, 2, path.Length);
            if (extraLen > 0) Buffer.BlockCopy(requestData, 0, cip, 2 + path.Length, extraLen);
            return cip;
        }

        public static CipExplicitResponse ParseSendRRDataReply(byte[] packet)
        {
            if (packet == null || packet.Length < 24)
                throw new InvalidDataException("EtherNet/IP 响应报文过短。");

            uint encapStatus = ReadUInt32(packet, 8);
            if (encapStatus != 0)
                throw new InvalidOperationException($"EtherNet/IP 封装错误 (Status=0x{encapStatus:X8})");

            if (packet.Length < 32)
                throw new InvalidDataException("SendRRData 响应缺少 CPF 项。");

            ushort itemCount = ReadUInt16(packet, 30);
            int pos = 32;
            for (int i = 0; i < itemCount && pos + 4 <= packet.Length; i++)
            {
                ushort typeId = ReadUInt16(packet, pos);
                ushort itemLen = ReadUInt16(packet, pos + 2);
                pos += 4;
                if (pos + itemLen > packet.Length) break;

                if (typeId == 0x00B2 && itemLen >= 4)
                {
                    byte replySvc = packet[pos];
                    byte genStatus = packet[pos + 2];
                    byte extWords = packet[pos + 3];
                    var ext = new ushort[extWords];
                    int dataPos = pos + 4;
                    for (int w = 0; w < extWords && dataPos + 2 <= pos + itemLen; w++)
                    {
                        ext[w] = ReadUInt16(packet, dataPos);
                        dataPos += 2;
                    }
                    int payloadLen = Math.Max(0, (pos + itemLen) - dataPos);
                    var data = new byte[payloadLen];
                    if (payloadLen > 0) Buffer.BlockCopy(packet, dataPos, data, 0, payloadLen);

                    return new CipExplicitResponse
                    {
                        ReplyService = replySvc,
                        GeneralStatus = genStatus,
                        ExtendedStatus = ext,
                        Data = data
                    };
                }

                pos += itemLen;
            }

            throw new InvalidDataException("响应中未找到 CIP Unconnected Data Item (0x00B2)。");
        }

        public static byte[] BuildForwardOpenCip(
            Class1IoConfig cfg,
            uint o2tConnId,
            uint t2oConnId,
            ushort connSerial,
            ushort origVendorId,
            uint origSerial)
        {
            var connPath = BuildConnectionPath(cfg.ConfigInstance, cfg.OutputInstance, cfg.InputInstance);
            int o2tSize = Math.Max(0, cfg.OutputBytes) + 2 + (cfg.IncludeO2TRunIdleHeader ? 4 : 0);
            int t2oSize = Math.Max(0, cfg.InputBytes) + 2 + (cfg.IncludeT2ORunIdleHeader ? 4 : 0);

            bool useLarge = o2tSize > 511 || t2oSize > 511;
            uint rpiUs = (uint)(Math.Max(5, cfg.RpiMs) * 1000);

            var ms = new MemoryStream(96);
            ms.WriteByte(useLarge ? (byte)0x5B : (byte)0x54);
            ms.WriteByte(0x02);
            ms.WriteByte(0x20); ms.WriteByte(0x06);
            ms.WriteByte(0x24); ms.WriteByte(0x01);

            ms.WriteByte(0x0A);
            ms.WriteByte(0xF0);

            WriteStreamUInt32(ms, o2tConnId);
            WriteStreamUInt32(ms, t2oConnId);
            WriteStreamUInt16(ms, connSerial);
            WriteStreamUInt16(ms, origVendorId);
            WriteStreamUInt32(ms, origSerial);

            ms.WriteByte(0x02);
            ms.WriteByte(0x00); ms.WriteByte(0x00); ms.WriteByte(0x00);

            WriteStreamUInt32(ms, rpiUs);
            if (useLarge)
            {
                uint o2tParam = 0x48000000u | (uint)(o2tSize & 0xFFFF);
                WriteStreamUInt32(ms, o2tParam);
            }
            else
            {
                ushort o2tParam = (ushort)(0x4800 | (o2tSize & 0x01FF));
                WriteStreamUInt16(ms, o2tParam);
            }

            WriteStreamUInt32(ms, rpiUs);
            if (useLarge)
            {
                uint t2oParam = 0x48000000u | (uint)(t2oSize & 0xFFFF);
                WriteStreamUInt32(ms, t2oParam);
            }
            else
            {
                ushort t2oParam = (ushort)(0x4800 | (t2oSize & 0x01FF));
                WriteStreamUInt16(ms, t2oParam);
            }

            ms.WriteByte(0x01);
            ms.WriteByte((byte)(connPath.Length / 2));
            ms.Write(connPath, 0, connPath.Length);
            return ms.ToArray();
        }

        public static ForwardOpenResult ParseForwardOpenReply(CipExplicitResponse cip)
        {
            var res = new ForwardOpenResult
            {
                IsSuccess = cip.IsSuccess,
                GeneralStatus = cip.GeneralStatus,
                ExtendedStatus = cip.ExtendedStatus
            };
            if (!cip.IsSuccess || cip.Data == null || cip.Data.Length < 24)
            {
                res.IsSuccess = false;
                return res;
            }
            res.O2TConnectionId = ReadUInt32(cip.Data, 0);
            res.T2OConnectionId = ReadUInt32(cip.Data, 4);
            res.ConnectionSerial = ReadUInt16(cip.Data, 8);
            res.OriginatorVendorId = ReadUInt16(cip.Data, 10);
            res.OriginatorSerial = ReadUInt32(cip.Data, 12);
            res.O2TApiUs = ReadUInt32(cip.Data, 16);
            res.T2OApiUs = ReadUInt32(cip.Data, 20);
            return res;
        }

        public static byte[] BuildForwardCloseCip(Class1IoConfig cfg, ushort connSerial, ushort origVendorId, uint origSerial)
        {
            var connPath = BuildConnectionPath(cfg.ConfigInstance, cfg.OutputInstance, cfg.InputInstance);
            var ms = new MemoryStream(64);
            ms.WriteByte(0x4E);
            ms.WriteByte(0x02);
            ms.WriteByte(0x20); ms.WriteByte(0x06);
            ms.WriteByte(0x24); ms.WriteByte(0x01);

            ms.WriteByte(0x0A);
            ms.WriteByte(0xF0);
            WriteStreamUInt16(ms, connSerial);
            WriteStreamUInt16(ms, origVendorId);
            WriteStreamUInt32(ms, origSerial);
            ms.WriteByte((byte)(connPath.Length / 2));
            ms.WriteByte(0x00);
            ms.Write(connPath, 0, connPath.Length);
            return ms.ToArray();
        }

        public static byte[] BuildClass1UdpOutputPacket(
            uint o2tConnId,
            uint encapSeq,
            ushort cipSeq,
            bool includeRunIdleHeader,
            bool runMode,
            byte[] outputPayload)
        {
            int payloadLen = outputPayload?.Length ?? 0;
            int dataItemLen = 2 + (includeRunIdleHeader ? 4 : 0) + payloadLen;
            var pkt = new byte[2 + 4 + 8 + 4 + dataItemLen];

            int p = 0;
            WriteUInt16(pkt, p, 2); p += 2;
            WriteUInt16(pkt, p, 0x8002); p += 2;
            WriteUInt16(pkt, p, 8); p += 2;
            WriteUInt32(pkt, p, o2tConnId); p += 4;
            WriteUInt32(pkt, p, encapSeq); p += 4;

            WriteUInt16(pkt, p, 0x00B1); p += 2;
            WriteUInt16(pkt, p, (ushort)dataItemLen); p += 2;
            WriteUInt16(pkt, p, cipSeq); p += 2;
            if (includeRunIdleHeader)
            {
                WriteUInt32(pkt, p, runMode ? 0x00000001u : 0x00000000u);
                p += 4;
            }
            if (payloadLen > 0)
            {
                Buffer.BlockCopy(outputPayload, 0, pkt, p, payloadLen);
            }
            return pkt;
        }

        public static bool TryParseClass1UdpInputPacket(
            byte[] packet,
            uint expectedT2OConnId,
            int expectedInputBytes,
            bool stripRunIdleHeader,
            out byte[] inputPayload,
            out ushort cipSeq)
        {
            inputPayload = null;
            cipSeq = 0;
            if (packet == null || packet.Length < 18) return false;

            ushort itemCount = ReadUInt16(packet, 0);
            if (itemCount < 2) return false;

            int p = 2;
            uint connId = 0;
            bool gotAddr = false;
            for (int i = 0; i < itemCount && p + 4 <= packet.Length; i++)
            {
                ushort typeId = ReadUInt16(packet, p);
                ushort len = ReadUInt16(packet, p + 2);
                p += 4;
                if (p + len > packet.Length) return false;

                if (typeId == 0x8002 && len >= 8)
                {
                    connId = ReadUInt32(packet, p);
                    gotAddr = true;
                }
                else if (typeId == 0x00B1 && len >= 2)
                {
                    if (gotAddr && expectedT2OConnId != 0 && connId != expectedT2OConnId)
                        return false;

                    cipSeq = ReadUInt16(packet, p);
                    int dataStart = p + 2;
                    int dataLen = len - 2;
                    if (stripRunIdleHeader && dataLen >= 4)
                    {
                        dataStart += 4;
                        dataLen -= 4;
                    }
                    else if (!stripRunIdleHeader && expectedInputBytes > 0 && dataLen == expectedInputBytes + 4)
                    {
                        dataStart += 4;
                        dataLen -= 4;
                    }

                    inputPayload = new byte[Math.Max(0, dataLen)];
                    if (dataLen > 0) Buffer.BlockCopy(packet, dataStart, inputPayload, 0, dataLen);
                    return true;
                }
                p += len;
            }
            return false;
        }

        public static string DescribeCipStatus(byte generalStatus, ushort[] extended)
        {
            string desc;
            switch (generalStatus)
            {
                case 0x00: desc = "成功 (0x00)"; break;
                case 0x01: desc = "连接失败 (0x01)"; break;
                case 0x02: desc = "资源不可用 (0x02)"; break;
                case 0x04: desc = "路径段语法错误 (0x04)"; break;
                case 0x05: desc = "路径目标未知 — 请检查 Class/Instance/Assembly 编号 (0x05)"; break;
                case 0x08: desc = "服务不支持 (0x08)"; break;
                case 0x09: desc = "属性值无效 (0x09)"; break;
                case 0x0C: desc = "对象状态冲突 — 可能已有其他主站占用连接 (0x0C)"; break;
                case 0x0E: desc = "属性只读 (0x0E)"; break;
                case 0x0F: desc = "权限拒绝 (0x0F)"; break;
                case 0x13: desc = "写入数据长度不足 (0x13)"; break;
                case 0x14: desc = "属性不支持 (0x14)"; break;
                case 0x15: desc = "写入数据长度超限 (0x15)"; break;
                case 0x16: desc = "对象不存在 (0x16)"; break;
                case 0x1E: desc = "嵌入式服务错误 (0x1E)"; break;
                case 0x20: desc = "参数无效 (0x20)"; break;
                default: desc = $"CIP 状态 0x{generalStatus:X2}"; break;
            }

            if (extended != null && extended.Length > 0)
            {
                var parts = new string[extended.Length];
                for (int i = 0; i < extended.Length; i++) parts[i] = $"0x{extended[i]:X4}";
                string extHint = string.Empty;
                if (generalStatus == 0x01 && extended[0] == 0x0100) extHint = " [连接已被占用]";
                else if (generalStatus == 0x01 && (extended[0] == 0x0127 || extended[0] == 0x0128)) extHint = " [O→T / T→O 字节长度不匹配，请核对 EDS 或切换 Run/Idle 头]";
                else if (generalStatus == 0x01 && extended[0] == 0x0111) extHint = " [RPI 周期不被器件支持]";
                desc += $" · Ext[{string.Join(",", parts)}]{extHint}";
            }
            return desc;
        }

        public static async Task<byte[]> SendAndReadEncapAsync(NetworkStream stream, byte[] request, CancellationToken ct)
        {
            await stream.WriteAsync(request, 0, request.Length, ct).ConfigureAwait(false);
            var header = await ReadExactAsync(stream, 24, ct).ConfigureAwait(false);
            ushort bodyLen = ReadUInt16(header, 2);
            var full = new byte[24 + bodyLen];
            Buffer.BlockCopy(header, 0, full, 0, 24);
            if (bodyLen > 0)
            {
                var body = await ReadExactAsync(stream, bodyLen, ct).ConfigureAwait(false);
                Buffer.BlockCopy(body, 0, full, 24, bodyLen);
            }
            return full;
        }

        private static async Task<byte[]> ReadExactAsync(NetworkStream stream, int count, CancellationToken ct)
        {
            var buf = new byte[count];
            int offset = 0;
            while (offset < count)
            {
                int n = await stream.ReadAsync(buf, offset, count - offset, ct).ConfigureAwait(false);
                if (n <= 0) throw new IOException("远端设备已关闭 TCP 44818 连接。");
                offset += n;
            }
            return buf;
        }

        public static ushort ReadUInt16(byte[] b, int o) => (ushort)(b[o] | (b[o + 1] << 8));
        public static uint ReadUInt32(byte[] b, int o) => (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
        public static void WriteUInt16(byte[] b, int o, ushort v) { b[o] = (byte)(v & 0xFF); b[o + 1] = (byte)(v >> 8); }
        public static void WriteUInt32(byte[] b, int o, uint v) { b[o] = (byte)(v & 0xFF); b[o + 1] = (byte)((v >> 8) & 0xFF); b[o + 2] = (byte)((v >> 16) & 0xFF); b[o + 3] = (byte)((v >> 24) & 0xFF); }

        private static void WriteStreamUInt16(MemoryStream ms, ushort v) { ms.WriteByte((byte)(v & 0xFF)); ms.WriteByte((byte)(v >> 8)); }
        private static void WriteStreamUInt32(MemoryStream ms, uint v) { ms.WriteByte((byte)(v & 0xFF)); ms.WriteByte((byte)((v >> 8) & 0xFF)); ms.WriteByte((byte)((v >> 16) & 0xFF)); ms.WriteByte((byte)((v >> 24) & 0xFF)); }
    }

    public sealed class EipClass1ScannerSession : IDisposable
    {
        private readonly object _bufLock = new object();
        private readonly Class1IoConfig _cfg;
        private TcpClient _tcp;
        private UdpClient _udp;
        private CancellationTokenSource _cts;
        private uint _sessionHandle;
        private ForwardOpenResult _openResult;
        private byte[] _outputBytes;
        private byte[] _inputBytes;
        private volatile bool _runMode = true;
        private volatile bool _running;
        private long _txCount;
        private long _rxCount;
        private long _lastRxTicks;

        public event Action<byte[]> InputDataUpdated;
        public event Action<string, bool> StatusLog;
        public event Action<bool, string> HealthChanged;

        public bool IsRunning => _running;
        public long TxCount => Interlocked.Read(ref _txCount);
        public long RxCount => Interlocked.Read(ref _rxCount);
        public bool RunMode { get => _runMode; set => _runMode = value; }

        public EipClass1ScannerSession(Class1IoConfig cfg)
        {
            _cfg = cfg ?? throw new ArgumentNullException(nameof(cfg));
            _outputBytes = new byte[Math.Max(0, cfg.OutputBytes)];
            _inputBytes = new byte[Math.Max(0, cfg.InputBytes)];
        }

        public void SetOutputBuffer(byte[] data)
        {
            lock (_bufLock)
            {
                if (_outputBytes.Length == 0) return;
                Array.Clear(_outputBytes, 0, _outputBytes.Length);
                if (data != null && data.Length > 0)
                {
                    Buffer.BlockCopy(data, 0, _outputBytes, 0, Math.Min(data.Length, _outputBytes.Length));
                }
            }
        }

        public void SetOutputBit(int byteIndex, int bitIndex, bool value)
        {
            lock (_bufLock)
            {
                if (byteIndex < 0 || byteIndex >= _outputBytes.Length || bitIndex < 0 || bitIndex > 7) return;
                if (value) _outputBytes[byteIndex] |= (byte)(1 << bitIndex);
                else _outputBytes[byteIndex] &= (byte)~(1 << bitIndex);
            }
        }

        public byte[] GetOutputSnapshot()
        {
            lock (_bufLock)
            {
                var copy = new byte[_outputBytes.Length];
                Buffer.BlockCopy(_outputBytes, 0, copy, 0, copy.Length);
                return copy;
            }
        }

        public async Task StartAsync(CancellationToken outerCt)
        {
            if (!IPAddress.TryParse(_cfg.DeviceIp, out var remoteIp))
                throw new ArgumentException("请输入有效的目标设备 IP 地址。");

            IPAddress bindIp = IPAddress.Any;
            if (IPAddress.TryParse(_cfg.LocalBindIp, out var parsedBind) && !IPAddress.IsLoopback(remoteIp))
                bindIp = parsedBind;

            _cts = CancellationTokenSource.CreateLinkedTokenSource(outerCt);
            var ct = _cts.Token;

            _tcp = !IPAddress.Any.Equals(bindIp) ? new TcpClient(new IPEndPoint(bindIp, 0)) : new TcpClient();
            var connectTask = _tcp.ConnectAsync(remoteIp, _cfg.TcpPort);
            var done = await Task.WhenAny(connectTask, Task.Delay(3500, ct)).ConfigureAwait(false);
            if (done != connectTask) throw new TimeoutException("TCP 44818 连接超时 (3500ms)。");
            await connectTask.ConfigureAwait(false);

            var stream = _tcp.GetStream();
            var regResp = await EipIoCodec.SendAndReadEncapAsync(stream, EipIoCodec.BuildRegisterSession(), ct).ConfigureAwait(false);
            if (EipIoCodec.ReadUInt32(regResp, 8) != 0)
                throw new InvalidOperationException("RegisterSession 被拒绝。");
            _sessionHandle = EipIoCodec.ReadUInt32(regResp, 4);

            var rng = new Random();
            uint o2tId = (uint)rng.Next(0x10000, 0x7FFFFFFF);
            uint t2oId = (uint)rng.Next(0x10000, 0x7FFFFFFF);
            ushort connSerial = (ushort)rng.Next(1, 60000);
            uint origSerial = (uint)rng.Next(0x1000, 0x7FFFFFFF);

            var foCip = EipIoCodec.BuildForwardOpenCip(_cfg, o2tId, t2oId, connSerial, 0x0001, origSerial);
            var foResp = await EipIoCodec.SendAndReadEncapAsync(stream, EipIoCodec.BuildSendRRData(_sessionHandle, foCip), ct).ConfigureAwait(false);
            var cipReply = EipIoCodec.ParseSendRRDataReply(foResp);
            _openResult = EipIoCodec.ParseForwardOpenReply(cipReply);
            if (!_openResult.IsSuccess)
            {
                throw new InvalidOperationException($"ForwardOpen 失败: {_openResult.StatusText}");
            }

            _udp = new UdpClient();
            _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _udp.Client.Bind(new IPEndPoint(bindIp, EipIoCodec.DefaultUdpIoPort));

            _running = true;
            _lastRxTicks = Environment.TickCount;
            StatusLog?.Invoke($"Class 1 I/O 已建立: O→T=0x{_openResult.O2TConnectionId:X8} ({_openResult.O2TApiUs / 1000.0:F0}ms), T→O=0x{_openResult.T2OConnectionId:X8} ({_openResult.T2OApiUs / 1000.0:F0}ms)", false);
            HealthChanged?.Invoke(true, "Class 1 运行中");

            var udpRemote = new IPEndPoint(remoteIp, EipIoCodec.DefaultUdpIoPort);
            _ = Task.Run(() => RunTxLoopAsync(udpRemote, ct), ct);
            _ = Task.Run(() => RunRxLoopAsync(ct), ct);
        }

        private async Task RunTxLoopAsync(IPEndPoint remote, CancellationToken ct)
        {
            uint encapSeq = 0;
            ushort cipSeq = 0;
            int intervalMs = Math.Max(5, _cfg.RpiMs);

            while (!ct.IsCancellationRequested && _running)
            {
                try
                {
                    encapSeq++;
                    cipSeq++;
                    var snap = GetOutputSnapshot();
                    var pkt = EipIoCodec.BuildClass1UdpOutputPacket(
                        _openResult.O2TConnectionId,
                        encapSeq,
                        cipSeq,
                        _cfg.IncludeO2TRunIdleHeader,
                        _runMode,
                        snap);
                    var udp = _udp;
                    if (udp == null) break;
                    await udp.SendAsync(pkt, pkt.Length, remote).ConfigureAwait(false);
                    Interlocked.Increment(ref _txCount);

                    int elapsed = unchecked(Environment.TickCount - (int)Interlocked.Read(ref _lastRxTicks));
                    if (elapsed > Math.Max(2500, intervalMs * 10) && Interlocked.Read(ref _rxCount) > 0)
                    {
                        HealthChanged?.Invoke(false, "T→O 响应超时");
                    }
                }
                catch (ObjectDisposedException) { break; }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    if (!ct.IsCancellationRequested && _running)
                        StatusLog?.Invoke($"UDP 2222 发送波动: {ex.Message}", true);
                }

                try { await Task.Delay(intervalMs, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }

        private async Task RunRxLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && _running)
            {
                try
                {
                    var udp = _udp;
                    if (udp == null) break;
                    var res = await udp.ReceiveAsync().ConfigureAwait(false);
                    if (EipIoCodec.TryParseClass1UdpInputPacket(
                        res.Buffer,
                        _openResult.T2OConnectionId,
                        _cfg.InputBytes,
                        _cfg.IncludeT2ORunIdleHeader,
                        out var payload,
                        out _))
                    {
                        Interlocked.Increment(ref _rxCount);
                        Interlocked.Exchange(ref _lastRxTicks, Environment.TickCount);
                        lock (_bufLock)
                        {
                            _inputBytes = payload;
                        }
                        InputDataUpdated?.Invoke(payload);
                    }
                }
                catch (ObjectDisposedException) { break; }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    if (!ct.IsCancellationRequested && _running)
                        StatusLog?.Invoke($"UDP 2222 接收波动: {ex.Message}", true);
                    try { await Task.Delay(50, ct).ConfigureAwait(false); } catch { break; }
                }
            }
        }

        public void Stop()
        {
            _running = false;
            var cts = _cts;
            _cts = null;
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
                try { cts.Dispose(); } catch { }
            }

            try
            {
                if (_tcp != null && _tcp.Connected && _sessionHandle != 0)
                {
                    var stream = _tcp.GetStream();
                    stream.WriteTimeout = 600;
                    stream.ReadTimeout = 600;
                    if (_openResult != null && _openResult.IsSuccess)
                    {
                        var fc = EipIoCodec.BuildForwardCloseCip(_cfg, _openResult.ConnectionSerial, _openResult.OriginatorVendorId, _openResult.OriginatorSerial);
                        var pkt = EipIoCodec.BuildSendRRData(_sessionHandle, fc, 2);
                        stream.Write(pkt, 0, pkt.Length);
                    }
                    var unreg = EipIoCodec.BuildUnregisterSession(_sessionHandle);
                    stream.Write(unreg, 0, unreg.Length);
                }
            }
            catch { }

            try { _udp?.Close(); } catch { }
            try { _udp?.Dispose(); } catch { }
            _udp = null;

            try { _tcp?.Close(); } catch { }
            try { _tcp?.Dispose(); } catch { }
            _tcp = null;
            _sessionHandle = 0;
        }

        public void Dispose() => Stop();
    }
}
