using System;
using System.Collections.Generic;
using System.Linq;

namespace Soon502.Plugin.IpScannerPro.Engine
{
    public static class DeviceRoleClassifier
    {
        public static string GuessOsFromTtl(int ttl)
        {
            if (ttl <= 0) return string.Empty;
            if (ttl <= 32) return "嵌入式 / 工业设备";
            if (ttl <= 64) return "Linux / Android";
            if (ttl <= 128) return "Windows";
            return "网络设备 / 交换机";
        }

        public static string GuessRole(string ip, string vendor, string hostName, string eipProduct, IEnumerable<string> openPorts)
        {
            string v = vendor ?? string.Empty;
            string h = hostName ?? string.Empty;
            string e = eipProduct ?? string.Empty;
            var ports = openPorts != null ? new HashSet<string>(openPorts, StringComparer.OrdinalIgnoreCase) : new HashSet<string>();

            if (e.IndexOf("PLC", StringComparison.OrdinalIgnoreCase) >= 0 ||
                e.IndexOf("ControlLogix", StringComparison.OrdinalIgnoreCase) >= 0 ||
                e.IndexOf("CompactLogix", StringComparison.OrdinalIgnoreCase) >= 0 ||
                e.IndexOf("S7", StringComparison.OrdinalIgnoreCase) >= 0 ||
                ports.Any(p => p.StartsWith("102", StringComparison.OrdinalIgnoreCase) || p.StartsWith("502", StringComparison.OrdinalIgnoreCase) || p.StartsWith("9600", StringComparison.OrdinalIgnoreCase)))
                return "PLC / 控制器";
            if (e.IndexOf("HMI", StringComparison.OrdinalIgnoreCase) >= 0 || e.IndexOf("PanelView", StringComparison.OrdinalIgnoreCase) >= 0)
                return "HMI 人机界面";
            if (e.IndexOf("IO", StringComparison.OrdinalIgnoreCase) >= 0 || e.IndexOf("Valve", StringComparison.OrdinalIgnoreCase) >= 0 || e.IndexOf("Festo", StringComparison.OrdinalIgnoreCase) >= 0)
                return "远程 IO / 阀岛";
            if (v.IndexOf("Siemens", StringComparison.OrdinalIgnoreCase) >= 0 ||
                v.IndexOf("Rockwell", StringComparison.OrdinalIgnoreCase) >= 0 ||
                v.IndexOf("Omron", StringComparison.OrdinalIgnoreCase) >= 0 ||
                v.IndexOf("Mitsubishi", StringComparison.OrdinalIgnoreCase) >= 0 ||
                v.IndexOf("Keyence", StringComparison.OrdinalIgnoreCase) >= 0 ||
                v.IndexOf("Inovance", StringComparison.OrdinalIgnoreCase) >= 0 ||
                v.IndexOf("Schneider", StringComparison.OrdinalIgnoreCase) >= 0)
                return "工业设备";
            if (ports.Any(p => p.StartsWith("44818", StringComparison.OrdinalIgnoreCase)))
                return "EtherNet/IP 设备";
            if (v.IndexOf("Cisco", StringComparison.OrdinalIgnoreCase) >= 0 ||
                v.IndexOf("Huawei", StringComparison.OrdinalIgnoreCase) >= 0 ||
                v.IndexOf("H3C", StringComparison.OrdinalIgnoreCase) >= 0 ||
                v.IndexOf("TP-LINK", StringComparison.OrdinalIgnoreCase) >= 0 ||
                v.IndexOf("D-Link", StringComparison.OrdinalIgnoreCase) >= 0 ||
                h.IndexOf("switch", StringComparison.OrdinalIgnoreCase) >= 0)
                return "交换机 / 网络设备";
            if (!string.IsNullOrEmpty(h) || ports.Contains("445") || ports.Contains("3389"))
                return "电脑 / 终端";
            return "未知设备";
        }
    }

    public sealed class DeviceStore
    {
        private sealed class InternalRecord
        {
            public string Ip;
            public uint SortKey;
            public List<MacInfo> Macs = new List<MacInfo>();
            public string HostName = string.Empty;
            public string EipProduct = string.Empty;
            public string EipVendor = string.Empty;
            public string EipSerial = string.Empty;
            public string Note = string.Empty;
            public int Ttl;
            public long LatencyMs = -1;
            public List<string> OpenPorts = new List<string>();
            public HashSet<DiscoverySource> Sources = new HashSet<DiscoverySource>();
            public DateTime FirstSeen;
            public DateTime LastSeen;
        }

        private readonly object _sync = new object();
        private readonly Dictionary<string, InternalRecord> _records = new Dictionary<string, InternalRecord>(StringComparer.OrdinalIgnoreCase);

        public int Version { get; private set; }

        public int Count
        {
            get { lock (_sync) return _records.Count; }
        }

        public int ConflictCount
        {
            get { lock (_sync) return _records.Values.Count(r => r.Macs.Select(m => m.Mac).Where(m => !string.IsNullOrEmpty(m)).Distinct(StringComparer.OrdinalIgnoreCase).Count() >= 2); }
        }

        public void Clear()
        {
            lock (_sync)
            {
                _records.Clear();
                Version++;
            }
        }

        public void Observe(DeviceObservation obs)
        {
            if (obs == null || string.IsNullOrWhiteSpace(obs.Ip)) return;
            string ip = obs.Ip.Trim();
            string mac = OuiDatabase.NormalizeMac(obs.Mac);
            string vendor = string.IsNullOrWhiteSpace(obs.Mac) ? string.Empty : OuiDatabase.LookupVendor(mac);
            DateTime now = DateTime.Now;

            lock (_sync)
            {
                if (!_records.TryGetValue(ip, out var rec))
                {
                    rec = new InternalRecord
                    {
                        Ip = ip,
                        SortKey = IpMath.ToUInt32(ip),
                        FirstSeen = now
                    };
                    _records[ip] = rec;
                }
                rec.LastSeen = now;
                rec.Sources.Add(obs.Source);

                if (!string.IsNullOrEmpty(mac))
                {
                    var m = rec.Macs.FirstOrDefault(x => string.Equals(x.Mac, mac, StringComparison.OrdinalIgnoreCase));
                    if (m == null)
                    {
                        m = new MacInfo { Mac = mac, Vendor = vendor, FirstSeen = now };
                        rec.Macs.Add(m);
                    }
                    else if (string.IsNullOrEmpty(m.Vendor) && !string.IsNullOrEmpty(vendor))
                    {
                        m.Vendor = vendor;
                    }
                    m.LastSeen = now;
                }
                if (!string.IsNullOrWhiteSpace(obs.HostName)) rec.HostName = obs.HostName.Trim();
                if (!string.IsNullOrWhiteSpace(obs.EipProductName)) rec.EipProduct = obs.EipProductName.Trim();
                if (!string.IsNullOrWhiteSpace(obs.EipVendor)) rec.EipVendor = obs.EipVendor.Trim();
                if (!string.IsNullOrWhiteSpace(obs.EipSerial)) rec.EipSerial = obs.EipSerial.Trim();
                if (!string.IsNullOrWhiteSpace(obs.Note)) rec.Note = obs.Note.Trim();
                if (obs.Ttl > 0) rec.Ttl = obs.Ttl;
                if (obs.LatencyMs >= 0) rec.LatencyMs = obs.LatencyMs;
                if (obs.OpenPorts != null && obs.OpenPorts.Count > 0)
                {
                    foreach (var p in obs.OpenPorts)
                    {
                        if (!string.IsNullOrWhiteSpace(p) && !rec.OpenPorts.Contains(p)) rec.OpenPorts.Add(p);
                    }
                }
                Version++;
            }
        }

        public List<DeviceRow> Snapshot()
        {
            lock (_sync)
            {
                var rows = new List<DeviceRow>(_records.Count);
                foreach (var rec in _records.Values)
                {
                    var distinctMacs = rec.Macs.Where(m => !string.IsNullOrEmpty(m.Mac))
                        .GroupBy(m => m.Mac, StringComparer.OrdinalIgnoreCase)
                        .Select(g => g.First()).ToList();
                    bool conflict = distinctMacs.Count >= 2;
                    string macText = conflict ? string.Join(" / ", distinctMacs.Select(m => m.Mac)) : (distinctMacs.FirstOrDefault()?.Mac ?? string.Empty);
                    string vendorText = conflict
                        ? string.Join(" / ", distinctMacs.Select(m => string.IsNullOrEmpty(m.Vendor) ? m.Mac : m.Vendor).Distinct())
                        : (distinctMacs.FirstOrDefault()?.Vendor ?? string.Empty);
                    var openPorts = rec.OpenPorts.ToList();
                    string role = DeviceRoleClassifier.GuessRole(rec.Ip, vendorText, rec.HostName, rec.EipProduct, openPorts);
                    string os = DeviceRoleClassifier.GuessOsFromTtl(rec.Ttl);
                    string conflictText = conflict
                        ? string.Join("\n", distinctMacs.Select(m => $"{m.Mac}  {m.Vendor}  首次 {m.FirstSeen:HH:mm:ss}"))
                        : string.Empty;
                    rows.Add(new DeviceRow
                    {
                        Ip = rec.Ip,
                        SortKey = rec.SortKey,
                        StatusText = conflict ? "冲突" : "在线",
                        Mac = macText,
                        Vendor = vendorText,
                        DeviceRole = role,
                        HostName = rec.HostName,
                        OpenPorts = string.Join(", ", openPorts),
                        EipProduct = rec.EipProduct,
                        LatencyText = rec.LatencyMs >= 0 ? rec.LatencyMs + " ms" : "-",
                        SourceText = FormatSources(rec.Sources),
                        FirstSeenText = rec.FirstSeen.ToString("HH:mm:ss"),
                        LastSeenText = rec.LastSeen.ToString("HH:mm:ss"),
                        OsGuess = os,
                        IsConflict = conflict,
                        ConflictText = conflictText
                    });
                }
                return rows.OrderBy(r => r.SortKey).ToList();
            }
        }

        private static string FormatSources(HashSet<DiscoverySource> sources)
        {
            var names = new List<string>();
            if (sources.Contains(DiscoverySource.ActiveArp)) names.Add("主动ARP");
            if (sources.Contains(DiscoverySource.PassiveArp)) names.Add("被动ARP");
            if (sources.Contains(DiscoverySource.Ping)) names.Add("Ping");
            if (sources.Contains(DiscoverySource.Mdns)) names.Add("mDNS");
            if (sources.Contains(DiscoverySource.Eip)) names.Add("EIP");
            return string.Join(" + ", names);
        }
    }
}
