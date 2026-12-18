using System;
using System.Collections.Generic;
using System.Linq;

namespace Soon502.Plugin.IpScannerPro.Engine
{
    public sealed class ScanRangePlan
    {
        public ScanMode Mode { get; set; }
        public string Description { get; set; }
        public string RangeText { get; set; }
        public long TotalCount { get; set; }
        public Func<IEnumerable<uint>> Enumerate { get; set; }
    }

    public static class ScanRangePlanner
    {
        public const long QuickCount = 65536L;
        public const long FullCount = 17891328L;

        public static ScanRangePlan Create(ScanMode mode, string customText)
        {
            if (mode == ScanMode.Quick)
            {
                return new ScanRangePlan
                {
                    Mode = mode,
                    Description = "快速 192.168.0.0/16",
                    RangeText = "192.168.0.0/16",
                    TotalCount = QuickCount,
                    Enumerate = () => EnumerateCidr("192.168.0.0/16")
                };
            }
            if (mode == ScanMode.Full)
            {
                return new ScanRangePlan
                {
                    Mode = mode,
                    Description = "全扫 10/8 + 172.16/12 + 192.168/16",
                    RangeText = "10.0.0.0/8,172.16.0.0/12,192.168.0.0/16",
                    TotalCount = FullCount,
                    Enumerate = EnumerateFull
                };
            }
            var ranges = ParseCustomRanges(customText);
            long total = ranges.Sum(r => (long)(r.End - r.Start) + 1L);
            return new ScanRangePlan
            {
                Mode = mode,
                Description = "自定义 " + (string.IsNullOrWhiteSpace(customText) ? "-" : customText.Trim()),
                RangeText = (customText ?? string.Empty).Trim(),
                TotalCount = total,
                Enumerate = () => EnumerateRanges(ranges)
            };
        }

        private static IEnumerable<uint> EnumerateFull()
        {
            foreach (var ip in EnumerateCidr("192.168.0.0/16")) yield return ip;
            foreach (var ip in EnumerateCidr("172.16.0.0/12")) yield return ip;
            foreach (var ip in EnumerateCidr("10.0.0.0/8")) yield return ip;
        }

        public static IEnumerable<uint> EnumerateCidr(string expression)
        {
            foreach (var range in ParseCustomRanges(expression))
            {
                foreach (var ip in EnumerateRanges(new[] { range })) yield return ip;
            }
        }

        public static IEnumerable<uint> EnumerateRanges(IReadOnlyList<CidrRange> ranges)
        {
            foreach (var range in ranges)
            {
                for (uint cur = range.Start; ; cur++)
                {
                    yield return cur;
                    if (cur == range.End) break;
                }
            }
        }

        public sealed class CidrRange
        {
            public uint Start { get; set; }
            public uint End { get; set; }
        }

        public static List<CidrRange> ParseCustomRanges(string expression)
        {
            var result = new List<CidrRange>();
            if (string.IsNullOrWhiteSpace(expression)) return result;
            var parts = expression.Split(new[] { ',', ';', '\r', '\n', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var raw in parts)
            {
                string token = raw.Trim();
                if (token.Length == 0) continue;
                if (token.Contains("/"))
                {
                    var seg = token.Split('/');
                    if (seg.Length != 2) continue;
                    if (!System.Net.IPAddress.TryParse(seg[0], out var ip)) continue;
                    if (!int.TryParse(seg[1], out int prefix) || prefix < 8 || prefix > 32) continue;
                    uint baseVal = IpMath.ToUInt32(ip.ToString());
                    uint mask = prefix == 32 ? 0xFFFFFFFFu : 0xFFFFFFFFu << (32 - prefix);
                    uint start = baseVal & mask;
                    uint end = start | ~mask;
                    result.Add(new CidrRange { Start = start, End = end });
                }
                else if (token.Contains("-"))
                {
                    var seg = token.Split('-');
                    if (seg.Length != 2) continue;
                    string left = seg[0].Trim();
                    string right = seg[1].Trim();
                    if (!System.Net.IPAddress.TryParse(left, out var startIp)) continue;
                    uint start = IpMath.ToUInt32(startIp.ToString());
                    uint end;
                    if (right.Contains("."))
                    {
                        if (!System.Net.IPAddress.TryParse(right, out var endIp)) continue;
                        end = IpMath.ToUInt32(endIp.ToString());
                    }
                    else if (int.TryParse(right, out int last) && last >= 0 && last <= 255)
                    {
                        var b = startIp.GetAddressBytes();
                        end = IpMath.ToUInt32(new System.Net.IPAddress(new[] { b[0], b[1], b[2], (byte)last }).ToString());
                    }
                    else continue;
                    if (end < start) { var t = start; start = end; end = t; }
                    result.Add(new CidrRange { Start = start, End = end });
                }
                else if (System.Net.IPAddress.TryParse(token, out _))
                {
                    uint v = IpMath.ToUInt32(token);
                    result.Add(new CidrRange { Start = v, End = v });
                }
            }
            return result;
        }
    }
}
