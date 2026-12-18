using System;
using System.Net;
using System.Text;

namespace Soon502.Plugin.IpScannerPro.Engine
{
    public sealed class EipIdentity
    {
        public string IpAddress { get; set; }
        public int Port { get; set; }
        public ushort VendorId { get; set; }
        public string VendorName { get; set; }
        public ushort DeviceTypeId { get; set; }
        public ushort ProductCode { get; set; }
        public byte MajorRevision { get; set; }
        public byte MinorRevision { get; set; }
        public ushort Status { get; set; }
        public uint SerialNumber { get; set; }
        public string ProductName { get; set; }
        public byte State { get; set; }
        public string RevisionText => $"{MajorRevision}.{MinorRevision:D3}";
    }

    public static class EipParser
    {
        public const int DefaultPort = 44818;
        public const ushort CmdListIdentity = 0x0063;

        public static byte[] BuildListIdentityRequest()
        {
            var packet = new byte[24];
            WriteUInt16LE(packet, 0, CmdListIdentity);
            Encoding.ASCII.GetBytes("502SOON").CopyTo(packet, 12);
            return packet;
        }

        public static EipIdentity ParseListIdentity(byte[] buffer, IPAddress fallbackIp = null)
        {
            if (buffer == null || buffer.Length < 26) return null;
            if (ReadUInt16LE(buffer, 0) != CmdListIdentity) return null;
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
                    int p = offset + 2;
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
                    return new EipIdentity
                    {
                        IpAddress = ip.ToString(),
                        Port = port > 0 ? port : DefaultPort,
                        VendorId = vendorId,
                        VendorName = OdvaVendorDatabase.GetVendorName(vendorId),
                        DeviceTypeId = deviceType,
                        ProductCode = productCode,
                        MajorRevision = major,
                        MinorRevision = minor,
                        Status = status,
                        SerialNumber = serial,
                        ProductName = productName,
                        State = state
                    };
                }
                offset += itemLen;
            }
            return null;
        }

        public static void WriteUInt16LE(byte[] buffer, int offset, ushort value)
        {
            buffer[offset] = (byte)(value & 0xFF);
            buffer[offset + 1] = (byte)((value >> 8) & 0xFF);
        }

        public static ushort ReadUInt16LE(byte[] buffer, int offset)
        {
            return (ushort)(buffer[offset] | (buffer[offset + 1] << 8));
        }

        public static void WriteUInt32LE(byte[] buffer, int offset, uint value)
        {
            buffer[offset] = (byte)(value & 0xFF);
            buffer[offset + 1] = (byte)((value >> 8) & 0xFF);
            buffer[offset + 2] = (byte)((value >> 16) & 0xFF);
            buffer[offset + 3] = (byte)((value >> 24) & 0xFF);
        }

        public static uint ReadUInt32LE(byte[] buffer, int offset)
        {
            return (uint)(buffer[offset] | (buffer[offset + 1] << 8) | (buffer[offset + 2] << 16) | (buffer[offset + 3] << 24));
        }
    }

    public static class MdnsParser
    {
        public static bool TryParseARecord(byte[] data, int length, out string hostName, out string ipAddress)
        {
            hostName = null;
            ipAddress = null;
            if (data == null || length < 12) return false;
            int qdCount = (data[4] << 8) | data[5];
            int anCount = (data[6] << 8) | data[7];
            int offset = 12;
            for (int i = 0; i < qdCount && offset < length; i++)
            {
                if (!SkipName(data, length, ref offset)) return false;
                offset += 4;
            }
            for (int i = 0; i < anCount && offset + 10 <= length; i++)
            {
                int nameStart = offset;
                if (!SkipName(data, length, ref offset)) return false;
                if (offset + 10 > length) return false;
                ushort type = (ushort)((data[offset] << 8) | data[offset + 1]);
                ushort cls = (ushort)((data[offset + 2] << 8) | data[offset + 3]);
                int rdLen = (data[offset + 8] << 8) | data[offset + 9];
                offset += 10;
                if (offset + rdLen > length) return false;
                if (type == 1 && rdLen == 4)
                {
                    string name = ReadName(data, length, nameStart);
                    string ip = $"{data[offset]}.{data[offset + 1]}.{data[offset + 2]}.{data[offset + 3]}";
                    if (!string.IsNullOrEmpty(name))
                    {
                        hostName = name.TrimEnd('.');
                        if (hostName.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
                            hostName = hostName.Substring(0, hostName.Length - 6);
                        ipAddress = ip;
                        return true;
                    }
                }
                offset += rdLen;
            }
            return false;
        }

        private static bool SkipName(byte[] data, int length, ref int offset)
        {
            int guard = 0;
            while (offset < length && guard++ < 128)
            {
                byte len = data[offset++];
                if (len == 0) return true;
                if ((len & 0xC0) == 0xC0)
                {
                    offset++;
                    return offset <= length;
                }
                offset += len;
            }
            return false;
        }

        private static string ReadName(byte[] data, int length, int offset)
        {
            var parts = new System.Collections.Generic.List<string>();
            int guard = 0;
            while (offset < length && guard++ < 128)
            {
                byte len = data[offset++];
                if (len == 0) break;
                if ((len & 0xC0) == 0xC0)
                {
                    if (offset >= length) break;
                    int ptr = ((len & 0x3F) << 8) | data[offset];
                    string target = ReadName(data, length, ptr);
                    if (!string.IsNullOrEmpty(target)) parts.Add(target);
                    break;
                }
                if (offset + len > length) break;
                parts.Add(Encoding.ASCII.GetString(data, offset, len));
                offset += len;
            }
            return string.Join(".", parts);
        }
    }
}
