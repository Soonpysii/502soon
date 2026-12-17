using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Soon502.Plugin.EtherNetIp
{
    public sealed class EtherNetIpDeviceInfo
    {
        public string StatusText { get; set; } = "在线";
        public string IpAddress { get; set; }
        public int Port { get; set; } = 44818;
        public string MacAddress { get; set; }
        public ushort VendorId { get; set; }
        public string VendorName => OdvaLookup.GetVendorName(VendorId);
        public ushort DeviceTypeId { get; set; }
        public string DeviceTypeName => OdvaLookup.GetDeviceTypeName(DeviceTypeId);
        public ushort ProductCode { get; set; }
        public byte MajorRevision { get; set; }
        public byte MinorRevision { get; set; }
        public string RevisionText => $"{MajorRevision}.{MinorRevision:D3}";
        public ushort DeviceStatus { get; set; }
        public string StatusHex => $"0x{DeviceStatus:X4}";
        public uint SerialNumber { get; set; }
        public string SerialHex => $"0x{SerialNumber:X8}";
        public string ProductName { get; set; }
        public byte State { get; set; }
    }

    public static class OdvaLookup
    {
        private static readonly Lazy<Dictionary<ushort, string>> Vendors = new Lazy<Dictionary<ushort, string>>(LoadVendors, LazyThreadSafetyMode.ExecutionAndPublication);

        private static Dictionary<ushort, string> LoadVendors()
        {
            var map = new Dictionary<ushort, string>(2048);
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using (var raw = asm.GetManifestResourceStream("Soon502.Plugin.EtherNetIp.Data.odva-vendors.dat.gz"))
                {
                    if (raw != null)
                    {
                        using (var gz = new GZipStream(raw, CompressionMode.Decompress))
                        using (var reader = new StreamReader(gz, Encoding.UTF8))
                        {
                            string line;
                            while ((line = reader.ReadLine()) != null)
                            {
                                int tab = line.IndexOf('\t');
                                if (tab <= 0 || tab >= line.Length - 1) continue;
                                if (ushort.TryParse(line.Substring(0, tab), out ushort id))
                                    map[id] = line.Substring(tab + 1);
                            }
                        }
                    }
                }
            }
            catch { }

            if (!map.ContainsKey(1660)) map[1660] = "Shenzhen Inovance Technology Co., Ltd";
            if (!map.ContainsKey(603)) map[603] = "Robox S.p.a.";
            return map;
        }

        private static readonly Dictionary<ushort, string> DeviceTypes = new Dictionary<ushort, string>
        {
            [0x00] = "通用设备",
            [0x02] = "变频器 / 驱动器",
            [0x03] = "电机过载保护",
            [0x04] = "限位开关",
            [0x05] = "接近传感器",
            [0x06] = "光电传感器",
            [0x07] = "通用离散 I/O",
            [0x0C] = "通信适配器",
            [0x0E] = "PLC 控制器",
            [0x10] = "位置控制器",
            [0x13] = "直流驱动器",
            [0x18] = "HMI 人机界面",
            [0x25] = "运动驱动器",
            [0x2B] = "通用设备 (可配置)"
        };

        public static string GetVendorName(ushort id) => Vendors.Value.TryGetValue(id, out var v) ? v : $"Vendor #{id}";
        public static string GetDeviceTypeName(ushort id) => DeviceTypes.TryGetValue(id, out var d) ? d : $"Type 0x{id:X2}";
    }

    public static class EtherNetIpCodec
    {
        public const int DefaultPort = 44818;
        public const ushort CmdListIdentity = 0x0063;
        public const ushort CmdRegisterSession = 0x0065;
        public const ushort CmdUnregisterSession = 0x0066;
        public const ushort CmdSendRRData = 0x006F;

        public static byte[] BuildListIdentityRequest()
        {
            var packet = new byte[24];
            WriteUInt16LE(packet, 0, CmdListIdentity);
            Encoding.ASCII.GetBytes("502SOON").CopyTo(packet, 12);
            return packet;
        }

        public static EtherNetIpDeviceInfo ParseListIdentityResponse(byte[] buffer, IPAddress fallbackIp = null)
        {
            if (buffer == null || buffer.Length < 26) return null;
            ushort cmd = ReadUInt16LE(buffer, 0);
            if (cmd != CmdListIdentity) return null;

            ushort itemCount = ReadUInt16LE(buffer, 24);
            int offset = 26;

            for (int i = 0; i < itemCount && offset + 4 <= buffer.Length; i++)
            {
                ushort itemType = ReadUInt16LE(buffer, offset);
                ushort itemLen = ReadUInt16LE(buffer, offset + 2);
                offset += 4;
                if (offset + itemLen > buffer.Length) break;

                if (itemType == 0x000C && itemLen >= 33)
                {
                    int p = offset;
                    p += 2;
                    int port = (buffer[p + 2] << 8) | buffer[p + 3];
                    var ip = new IPAddress(new[] { buffer[p + 4], buffer[p + 5], buffer[p + 6], buffer[p + 7] });
                    if (IPAddress.Any.Equals(ip) && fallbackIp != null) ip = fallbackIp;
                    p += 16;

                    ushort vendorId = ReadUInt16LE(buffer, p); p += 2;
                    ushort deviceType = ReadUInt16LE(buffer, p); p += 2;
                    ushort productCode = ReadUInt16LE(buffer, p); p += 2;
                    byte major = buffer[p++];
                    byte minor = buffer[p++];
                    ushort status = ReadUInt16LE(buffer, p); p += 2;
                    uint serial = ReadUInt32LE(buffer, p); p += 4;

                    string productName = string.Empty;
                    if (p < offset + itemLen)
                    {
                        byte nameLen = buffer[p++];
                        int safeLen = Math.Min(nameLen, (offset + itemLen) - p);
                        if (safeLen > 0)
                        {
                            productName = Encoding.ASCII.GetString(buffer, p, safeLen).Trim('\0');
                            p += safeLen;
                        }
                    }

                    byte state = p < offset + itemLen ? buffer[p] : (byte)0;

                    return new EtherNetIpDeviceInfo
                    {
                        IpAddress = ip.ToString(),
                        Port = port > 0 ? port : DefaultPort,
                        VendorId = vendorId,
                        DeviceTypeId = deviceType,
                        ProductCode = productCode,
                        MajorRevision = major,
                        MinorRevision = minor,
                        DeviceStatus = status,
                        SerialNumber = serial,
                        ProductName = productName,
                        State = state
                    };
                }

                offset += itemLen;
            }

            return null;
        }

        public static byte[] BuildRegisterSessionRequest()
        {
            var buf = new byte[28];
            WriteUInt16LE(buf, 0, CmdRegisterSession);
            WriteUInt16LE(buf, 2, 4);
            WriteUInt16LE(buf, 24, 1);
            WriteUInt16LE(buf, 26, 0);
            return buf;
        }

        public static byte[] BuildSetTcpIpConfigurationRequest(uint sessionHandle, IPAddress ip, IPAddress mask, IPAddress gateway)
        {
            var cip = new MemoryStream();
            cip.WriteByte(0x10);
            cip.WriteByte(0x03);
            cip.Write(new byte[] { 0x20, 0xF5, 0x24, 0x01, 0x30, 0x05 }, 0, 6);

            WriteIpLittleEndian(cip, ip);
            WriteIpLittleEndian(cip, mask);
            WriteIpLittleEndian(cip, gateway ?? IPAddress.Any);
            cip.Write(new byte[10], 0, 10);

            return WrapSendRRData(sessionHandle, cip.ToArray());
        }

        public static byte[] BuildSetConfigControlRequest(uint sessionHandle, uint configControl)
        {
            var cip = new byte[12];
            cip[0] = 0x10;
            cip[1] = 0x03;
            cip[2] = 0x20; cip[3] = 0xF5;
            cip[4] = 0x24; cip[5] = 0x01;
            cip[6] = 0x30; cip[7] = 0x03;
            WriteUInt32LE(cip, 8, configControl);
            return WrapSendRRData(sessionHandle, cip);
        }

        private static byte[] WrapSendRRData(uint sessionHandle, byte[] cipPayload)
        {
            int dataLen = 4 + 2 + 2 + 4 + 4 + cipPayload.Length;
            var frame = new byte[24 + dataLen];
            WriteUInt16LE(frame, 0, CmdSendRRData);
            WriteUInt16LE(frame, 2, (ushort)dataLen);
            WriteUInt32LE(frame, 4, sessionHandle);

            int p = 24;
            WriteUInt32LE(frame, p, 0); p += 4;
            WriteUInt16LE(frame, p, 5); p += 2;
            WriteUInt16LE(frame, p, 2); p += 2;
            WriteUInt16LE(frame, p, 0x0000); p += 2;
            WriteUInt16LE(frame, p, 0); p += 2;
            WriteUInt16LE(frame, p, 0x00B2); p += 2;
            WriteUInt16LE(frame, p, (ushort)cipPayload.Length); p += 2;
            Buffer.BlockCopy(cipPayload, 0, frame, p, cipPayload.Length);
            return frame;
        }

        public static async Task<string> ApplyDeviceIpOverCipAsync(
            string currentIp,
            IPAddress newIp,
            IPAddress newMask,
            IPAddress newGateway,
            uint configControlMode,
            CancellationToken ct)
        {
            using (var client = new TcpClient())
            {
                var connect = client.ConnectAsync(currentIp, DefaultPort);
                if (await Task.WhenAny(connect, Task.Delay(3000, ct)).ConfigureAwait(false) != connect)
                    throw new TimeoutException($"连接设备 {currentIp}:44818 超时。");
                await connect.ConfigureAwait(false);

                var stream = client.GetStream();
                var regReq = BuildRegisterSessionRequest();
                await stream.WriteAsync(regReq, 0, regReq.Length, ct).ConfigureAwait(false);

                var resp = new byte[256];
                int n = await stream.ReadAsync(resp, 0, resp.Length, ct).ConfigureAwait(false);
                if (n < 24) throw new InvalidDataException("RegisterSession 响应不完整。");
                uint session = ReadUInt32LE(resp, 4);
                if (session == 0) throw new InvalidOperationException("设备拒绝建立 EtherNet/IP 会话。");

                var ctrlReq = BuildSetConfigControlRequest(session, configControlMode);
                await stream.WriteAsync(ctrlReq, 0, ctrlReq.Length, ct).ConfigureAwait(false);
                n = await stream.ReadAsync(resp, 0, resp.Length, ct).ConfigureAwait(false);
                CheckCipGeneralStatus(resp, n, "设置配置模式(Attr 3)");

                if (configControlMode == 0)
                {
                    var ipReq = BuildSetTcpIpConfigurationRequest(session, newIp, newMask, newGateway);
                    await stream.WriteAsync(ipReq, 0, ipReq.Length, ct).ConfigureAwait(false);
                    n = await stream.ReadAsync(resp, 0, resp.Length, ct).ConfigureAwait(false);
                    CheckCipGeneralStatus(resp, n, "写入 IP/子网掩码/网关(Attr 5)");
                }

                return "CIP 0xF5 参数写入成功（部分器件需重启电源后生效）。";
            }
        }

        private static void CheckCipGeneralStatus(byte[] resp, int len, string step)
        {
            if (len < 42) throw new InvalidDataException($"{step} 响应长度不足 ({len}B)。");
            uint encapStatus = ReadUInt32LE(resp, 8);
            if (encapStatus != 0) throw new InvalidOperationException($"{step} 封装错误码: 0x{encapStatus:X8}");
            byte cipStatus = resp[42];
            if (cipStatus != 0x00)
                throw new InvalidOperationException($"{step} 设备返回 CIP 错误码: 0x{cipStatus:X2}（可能设备处于运行保护状态）");
        }

        private static void WriteIpLittleEndian(Stream s, IPAddress ip)
        {
            var b = ip.GetAddressBytes();
            s.WriteByte(b[3]);
            s.WriteByte(b[2]);
            s.WriteByte(b[1]);
            s.WriteByte(b[0]);
        }

        private static ushort ReadUInt16LE(byte[] b, int off) => (ushort)(b[off] | (b[off + 1] << 8));
        private static uint ReadUInt32LE(byte[] b, int off) => (uint)(b[off] | (b[off + 1] << 8) | (b[off + 2] << 16) | (b[off + 3] << 24));
        private static void WriteUInt16LE(byte[] b, int off, ushort v) { b[off] = (byte)(v & 0xFF); b[off + 1] = (byte)((v >> 8) & 0xFF); }
        private static void WriteUInt32LE(byte[] b, int off, uint v) { b[off] = (byte)(v & 0xFF); b[off + 1] = (byte)((v >> 8) & 0xFF); b[off + 2] = (byte)((v >> 16) & 0xFF); b[off + 3] = (byte)((v >> 24) & 0xFF); }
    }

    internal static class EipArpHelper
    {
        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern int SendARP(int destIp, int srcIp, byte[] macAddr, ref uint physicalAddrLen);

        public static string ResolveMac(string ipStr)
        {
            try
            {
                if (!IPAddress.TryParse(ipStr, out var ip)) return string.Empty;
                int dest = BitConverter.ToInt32(ip.GetAddressBytes(), 0);
                var mac = new byte[6];
                uint len = 6;
                if (SendARP(dest, 0, mac, ref len) == 0 && len == 6)
                    return $"{mac[0]:X2}:{mac[1]:X2}:{mac[2]:X2}:{mac[3]:X2}:{mac[4]:X2}:{mac[5]:X2}";
            }
            catch { }
            return string.Empty;
        }
    }
}
