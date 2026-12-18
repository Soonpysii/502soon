using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;

namespace Soon502.Plugin.IpScannerPro
{
    public static class OuiDatabase
    {
        private sealed class OuiIndex
        {
            public readonly Dictionary<string, string> Map24 = new Dictionary<string, string>(42000, StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, string> Map28 = new Dictionary<string, string>(8000, StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, string> Map36 = new Dictionary<string, string>(13000, StringComparer.OrdinalIgnoreCase);
        }

        private static readonly Lazy<OuiIndex> Index = new Lazy<OuiIndex>(LoadEmbeddedIndex, System.Threading.LazyThreadSafetyMode.ExecutionAndPublication);

        private static OuiIndex LoadEmbeddedIndex()
        {
            var idx = new OuiIndex();
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using (var raw = asm.GetManifestResourceStream("Soon502.Plugin.IpScannerPro.Data.oui.dat.gz"))
                {
                    if (raw == null) return idx;
                    using (var gz = new GZipStream(raw, CompressionMode.Decompress))
                    using (var reader = new StreamReader(gz, Encoding.UTF8))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            int tab = line.IndexOf('\t');
                            if (tab <= 0 || tab >= line.Length - 1) continue;
                            string key = line.Substring(0, tab);
                            string val = line.Substring(tab + 1);
                            if (key.Length == 6) idx.Map24[key] = val;
                            else if (key.Length == 7) idx.Map28[key] = val;
                            else if (key.Length == 9) idx.Map36[key] = val;
                        }
                    }
                }
            }
            catch { }
            return idx;
        }

        public static string LookupVendor(string macAddress)
        {
            if (string.IsNullOrWhiteSpace(macAddress)) return string.Empty;
            var sb = new StringBuilder(12);
            for (int i = 0; i < macAddress.Length && sb.Length < 12; i++)
            {
                char c = macAddress[i];
                if ((c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f'))
                    sb.Append(char.ToUpperInvariant(c));
            }
            if (sb.Length < 6) return string.Empty;
            string hex = sb.ToString();
            var idx = Index.Value;
            if (hex.Length >= 9 && idx.Map36.TryGetValue(hex.Substring(0, 9), out var v36)) return v36;
            if (hex.Length >= 7 && idx.Map28.TryGetValue(hex.Substring(0, 7), out var v28)) return v28;
            if (idx.Map24.TryGetValue(hex.Substring(0, 6), out var v24)) return v24;
            if (byte.TryParse(hex.Substring(0, 2), System.Globalization.NumberStyles.HexNumber, null, out byte b0) && (b0 & 0x02) != 0)
                return "本地随机 MAC (LAA)";
            return string.Empty;
        }

        public static string NormalizeMac(string mac)
        {
            if (string.IsNullOrWhiteSpace(mac)) return string.Empty;
            var hex = new StringBuilder(12);
            foreach (char c in mac)
            {
                if ((c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f'))
                    hex.Append(char.ToUpperInvariant(c));
            }
            if (hex.Length != 12) return mac.Replace('-', ':').ToUpperInvariant();
            string s = hex.ToString();
            return $"{s.Substring(0, 2)}:{s.Substring(2, 2)}:{s.Substring(4, 2)}:{s.Substring(6, 2)}:{s.Substring(8, 2)}:{s.Substring(10, 2)}";
        }
    }

    public static class OdvaVendorDatabase
    {
        private static readonly Lazy<Dictionary<ushort, string>> Vendors = new Lazy<Dictionary<ushort, string>>(LoadVendors, System.Threading.LazyThreadSafetyMode.ExecutionAndPublication);

        private static Dictionary<ushort, string> LoadVendors()
        {
            var map = new Dictionary<ushort, string>(2048);
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using (var raw = asm.GetManifestResourceStream("Soon502.Plugin.IpScannerPro.Data.odva-vendors.dat.gz"))
                {
                    if (raw == null) return map;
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
            catch { }
            if (!map.ContainsKey(1660)) map[1660] = "Shenzhen Inovance Technology Co., Ltd";
            if (!map.ContainsKey(603)) map[603] = "Robox S.p.a.";
            if (!map.ContainsKey(367)) map[367] = "Keyence Corporation";
            return map;
        }

        public static string GetVendorName(ushort id)
        {
            return Vendors.Value.TryGetValue(id, out var name) ? name : "Vendor #" + id;
        }
    }

    public static class IpMath
    {
        public static uint ToUInt32(string ip)
        {
            if (!System.Net.IPAddress.TryParse(ip, out var addr)) return 0;
            var b = addr.GetAddressBytes();
            return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
        }

        public static string ToIpString(uint value)
        {
            return $"{(value >> 24) & 0xFF}.{(value >> 16) & 0xFF}.{(value >> 8) & 0xFF}.{value & 0xFF}";
        }
    }
}
