using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Soon502.Plugin.IpScannerPro.Engine
{
    public static class CsvExporter
    {
        private const string Header = "IP,状态,冲突,冲突详情,MAC,厂商,设备类型,操作系统,主机名,开放端口,EIP型号,延迟,来源,首次发现,最后发现";

        public static string BuildCsv(IEnumerable<DeviceRow> rows)
        {
            var sb = new StringBuilder();
            sb.AppendLine(Header);
            if (rows != null)
            {
                foreach (var r in rows)
                {
                    sb.AppendLine(string.Join(",", new[]
                    {
                        Escape(r.Ip),
                        Escape(r.StatusText),
                        r.IsConflict ? "是" : "否",
                        Escape(r.ConflictText),
                        Escape(r.Mac),
                        Escape(r.Vendor),
                        Escape(r.DeviceRole),
                        Escape(r.OsGuess),
                        Escape(r.HostName),
                        Escape(r.OpenPorts),
                        Escape(r.EipProduct),
                        Escape(r.LatencyText),
                        Escape(r.SourceText),
                        Escape(r.FirstSeenText),
                        Escape(r.LastSeenText)
                    }));
                }
            }
            return sb.ToString();
        }

        public static void Export(string path, IEnumerable<DeviceRow> rows)
        {
            File.WriteAllText(path, BuildCsv(rows), new UTF8Encoding(true));
        }

        private static string Escape(string value)
        {
            if (value == null) return "\"\"";
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
    }
}
