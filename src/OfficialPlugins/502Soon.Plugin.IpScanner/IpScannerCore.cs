using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Soon502.Plugin.IpScanner
{
    public static class IpRangeParser
    {
        public static List<IPAddress> Parse(string expression, int maxAddresses = 4096)
        {
            var results = new List<IPAddress>();
            if (string.IsNullOrWhiteSpace(expression)) return results;

            var parts = expression.Split(new[] { ',', ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var raw in parts)
            {
                var token = raw.Trim();
                if (string.IsNullOrEmpty(token)) continue;

                if (token.Contains("/"))
                {
                    AddCidr(token, results, maxAddresses);
                }
                else if (token.Contains("-"))
                {
                    AddRange(token, results, maxAddresses);
                }
                else if (IPAddress.TryParse(token, out var single))
                {
                    results.Add(single);
                }

                if (results.Count >= maxAddresses) break;
            }
            return results;
        }

        private static void AddCidr(string token, List<IPAddress> list, int limit)
        {
            var seg = token.Split('/');
            if (seg.Length != 2 || !IPAddress.TryParse(seg[0].Trim(), out var ip) || !int.TryParse(seg[1].Trim(), out int prefix))
                return;
            if (prefix < 16 || prefix > 32) return;

            uint baseVal = ToUInt32(ip);
            uint mask = prefix == 0 ? 0 : 0xFFFFFFFFu << (32 - prefix);
            uint start = baseVal & mask;
            uint end = start | ~mask;

            if (prefix < 31) { start++; end--; }
            for (uint cur = start; cur <= end && list.Count < limit; cur++)
            {
                list.Add(FromUInt32(cur));
            }
        }

        private static void AddRange(string token, List<IPAddress> list, int limit)
        {
            var seg = token.Split('-');
            if (seg.Length != 2) return;
            var left = seg[0].Trim();
            var right = seg[1].Trim();

            if (!IPAddress.TryParse(left, out var startIp)) return;
            IPAddress endIp;

            if (right.Contains(".") && IPAddress.TryParse(right, out var fullRight))
            {
                endIp = fullRight;
            }
            else if (int.TryParse(right, out int lastOctet) && lastOctet >= 0 && lastOctet <= 255)
            {
                var b = startIp.GetAddressBytes();
                endIp = new IPAddress(new[] { b[0], b[1], b[2], (byte)lastOctet });
            }
            else
            {
                return;
            }

            uint s = ToUInt32(startIp);
            uint e = ToUInt32(endIp);
            if (e < s) { var t = s; s = e; e = t; }

            for (uint cur = s; cur <= e && list.Count < limit; cur++)
            {
                list.Add(FromUInt32(cur));
            }
        }

        public static uint ToUInt32(IPAddress ip)
        {
            var b = ip.GetAddressBytes();
            return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
        }

        public static IPAddress FromUInt32(uint value)
        {
            return new IPAddress(new[]
            {
                (byte)((value >> 24) & 0xFF),
                (byte)((value >> 16) & 0xFF),
                (byte)((value >> 8) & 0xFF),
                (byte)(value & 0xFF)
            });
        }
    }

    public static class IndustrialOuiDatabase
    {
        private sealed class OuiIndex
        {
            public readonly Dictionary<string, string> Map24 = new Dictionary<string, string>(42000, StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, string> Map28 = new Dictionary<string, string>(8000, StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, string> Map36 = new Dictionary<string, string>(13000, StringComparer.OrdinalIgnoreCase);
        }

        private static readonly Lazy<OuiIndex> Index = new Lazy<OuiIndex>(LoadEmbeddedIndex, LazyThreadSafetyMode.ExecutionAndPublication);

        private static OuiIndex LoadEmbeddedIndex()
        {
            var idx = new OuiIndex();
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using (var raw = asm.GetManifestResourceStream("Soon502.Plugin.IpScanner.Data.oui.dat.gz"))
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
            if (string.IsNullOrWhiteSpace(macAddress))
                return string.Empty;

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

            if (hex.Length >= 9 && idx.Map36.TryGetValue(hex.Substring(0, 9), out var v36))
                return v36;
            if (hex.Length >= 7 && idx.Map28.TryGetValue(hex.Substring(0, 7), out var v28))
                return v28;
            if (idx.Map24.TryGetValue(hex.Substring(0, 6), out var v24))
                return v24;

            if (byte.TryParse(hex.Substring(0, 2), System.Globalization.NumberStyles.HexNumber, null, out byte b0) && (b0 & 0x02) != 0)
                return "本地随机 MAC (LAA)";

            return string.Empty;
        }
    }

    internal static class NativeArp
    {
        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern int SendARP(int destIp, int srcIp, byte[] macAddr, ref uint physicalAddrLen);

        public static string ResolveMac(IPAddress target, IPAddress sourceIp = null)
        {
            try
            {
                int dest = BitConverter.ToInt32(target.GetAddressBytes(), 0);
                int src = sourceIp != null && !IPAddress.Any.Equals(sourceIp)
                    ? BitConverter.ToInt32(sourceIp.GetAddressBytes(), 0)
                    : 0;
                var mac = new byte[6];
                uint len = (uint)mac.Length;
                if (SendARP(dest, src, mac, ref len) == 0 && len == 6)
                {
                    return $"{mac[0]:X2}:{mac[1]:X2}:{mac[2]:X2}:{mac[3]:X2}:{mac[4]:X2}:{mac[5]:X2}";
                }
            }
            catch { }
            return string.Empty;
        }

        public static async Task<string> ResolveMacAsync(IPAddress target, IPAddress sourceIp, CancellationToken ct)
        {
            if (ct.IsCancellationRequested) return string.Empty;
            var arpTask = Task.Run(() => ResolveMac(target, sourceIp));
            var cancelTask = Task.Delay(Timeout.Infinite, ct);
            var completed = await Task.WhenAny(arpTask, cancelTask).ConfigureAwait(false);
            if (completed != arpTask) return string.Empty;
            return await arpTask.ConfigureAwait(false);
        }
    }
}
