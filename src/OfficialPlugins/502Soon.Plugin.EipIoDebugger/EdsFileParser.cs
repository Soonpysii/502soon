using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Soon502.Plugin.EipIoDebugger
{
    public sealed class EdsAssemblyInfo
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public ushort Instance { get; set; }
        public int ByteSize { get; set; }
    }

    public sealed class EdsConnectionProfile
    {
        public string Name { get; set; }
        public ushort ConfigInstance { get; set; }
        public ushort OutputInstance { get; set; }
        public int OutputBytes { get; set; }
        public ushort InputInstance { get; set; }
        public int InputBytes { get; set; }
        public bool IncludeRunIdleHeader { get; set; } = true;

        public string DisplayText =>
            $"{Name}  ·  Out:{OutputInstance}({OutputBytes}B) / In:{InputInstance}({InputBytes}B)" +
            (ConfigInstance > 0 ? $" / Cfg:{ConfigInstance}" : string.Empty);
    }

    public sealed class EdsDocument
    {
        public string VendorName { get; set; }
        public string ProductName { get; set; }
        public string Revision { get; set; }
        public List<EdsAssemblyInfo> Assemblies { get; } = new List<EdsAssemblyInfo>();
        public List<EdsConnectionProfile> Connections { get; } = new List<EdsConnectionProfile>();
    }

    public static class EdsFileParser
    {
        public static EdsDocument ParseFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                throw new FileNotFoundException("找不到指定的 EDS 文件。", path);

            string text = File.ReadAllText(path, Encoding.UTF8);
            return Parse(text);
        }

        public static EdsDocument Parse(string content)
        {
            var doc = new EdsDocument();
            if (string.IsNullOrWhiteSpace(content)) return doc;

            var sections = ParseIniSections(content);

            if (sections.TryGetValue("Device", out var dev))
            {
                doc.VendorName = Unquote(GetVal(dev, "VendName"));
                doc.ProductName = Unquote(GetVal(dev, "ProdName"));
                var maj = GetVal(dev, "MajRev");
                var min = GetVal(dev, "MinRev");
                if (!string.IsNullOrEmpty(maj)) doc.Revision = $"{maj}.{min}";
            }

            var paramDefaults = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (sections.TryGetValue("Params", out var prms))
            {
                foreach (var kv in prms)
                {
                    if (!kv.Key.StartsWith("Param", StringComparison.OrdinalIgnoreCase)) continue;
                    var fields = SplitCsvRespectingQuotes(kv.Value);
                    if (fields.Count >= 11 && TryParseInt(fields[10], out int defVal))
                    {
                        paramDefaults[kv.Key] = defVal;
                    }
                }
            }

            var assemByKey = new Dictionary<string, EdsAssemblyInfo>(StringComparer.OrdinalIgnoreCase);
            var assemByInst = new Dictionary<ushort, EdsAssemblyInfo>();
            if (sections.TryGetValue("Assembly", out var asmSec))
            {
                foreach (var kv in asmSec)
                {
                    if (!kv.Key.StartsWith("Assem", StringComparison.OrdinalIgnoreCase)) continue;
                    var fields = SplitCsvRespectingQuotes(kv.Value);
                    if (fields.Count < 4) continue;

                    string name = Unquote(fields[0]);
                    ushort inst = ParseInstanceFromPath(Unquote(fields[1]));
                    if (inst == 0 && TryParseUShort(kv.Key.Substring(5), out ushort kIdx)) inst = kIdx;

                    int byteSize = ResolveSizeField(fields[2], paramDefaults);
                    if (byteSize <= 0 && fields.Count > 6)
                    {
                        int totalBits = 0;
                        for (int i = 6; i < fields.Count; i += 2)
                        {
                            if (TryParseInt(fields[i], out int bits)) totalBits += bits;
                        }
                        if (totalBits > 0) byteSize = (totalBits + 7) / 8;
                    }

                    var info = new EdsAssemblyInfo
                    {
                        Key = kv.Key,
                        Name = string.IsNullOrWhiteSpace(name) ? kv.Key : name,
                        Instance = inst,
                        ByteSize = Math.Max(0, byteSize)
                    };
                    doc.Assemblies.Add(info);
                    assemByKey[kv.Key] = info;
                    if (inst > 0 && !assemByInst.ContainsKey(inst)) assemByInst[inst] = info;
                }
            }

            if (sections.TryGetValue("Connection Manager", out var cmSec))
            {
                foreach (var kv in cmSec)
                {
                    if (!kv.Key.StartsWith("Connection", StringComparison.OrdinalIgnoreCase)) continue;
                    var fields = SplitCsvRespectingQuotes(kv.Value);
                    if (fields.Count < 7) continue;

                    var o2t = SplitSpaceOrComma(fields[2]);
                    var t2o = SplitSpaceOrComma(fields[3]);
                    int outBytes = o2t.Count >= 2 ? ResolveSizeField(o2t[1], paramDefaults) : 0;
                    int inBytes = t2o.Count >= 2 ? ResolveSizeField(t2o[1], paramDefaults) : 0;

                    string pathSpec = Unquote(fields[5]);
                    ParseConnectionPath(pathSpec, assemByKey, out ushort cfgInst, out ushort outInst, out ushort inInst);

                    if (outBytes <= 0 && outInst > 0 && assemByInst.TryGetValue(outInst, out var oa)) outBytes = oa.ByteSize;
                    if (inBytes <= 0 && inInst > 0 && assemByInst.TryGetValue(inInst, out var ia)) inBytes = ia.ByteSize;

                    string connName = Unquote(fields[6]);
                    if (string.IsNullOrWhiteSpace(connName)) connName = kv.Key;

                    if (outInst > 0 || inInst > 0)
                    {
                        doc.Connections.Add(new EdsConnectionProfile
                        {
                            Name = connName,
                            ConfigInstance = cfgInst,
                            OutputInstance = outInst,
                            OutputBytes = Math.Max(0, outBytes),
                            InputInstance = inInst,
                            InputBytes = Math.Max(0, inBytes),
                            IncludeRunIdleHeader = outInst > 0
                        });
                    }
                }
            }

            if (doc.Connections.Count == 0 && doc.Assemblies.Count > 0)
            {
                var outAsm = doc.Assemblies.FirstOrDefault(a =>
                    a.Name.IndexOf("out", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    a.Name.IndexOf("produce", StringComparison.OrdinalIgnoreCase) >= 0);
                var inAsm = doc.Assemblies.FirstOrDefault(a =>
                    a.Name.IndexOf("in", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    a.Name.IndexOf("consume", StringComparison.OrdinalIgnoreCase) >= 0);
                var cfgAsm = doc.Assemblies.FirstOrDefault(a =>
                    a.Name.IndexOf("cfg", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    a.Name.IndexOf("config", StringComparison.OrdinalIgnoreCase) >= 0);

                if (outAsm != null || inAsm != null)
                {
                    doc.Connections.Add(new EdsConnectionProfile
                    {
                        Name = "默认组合 (自动推导)",
                        ConfigInstance = cfgAsm?.Instance ?? 0,
                        OutputInstance = outAsm?.Instance ?? 100,
                        OutputBytes = outAsm?.ByteSize ?? 4,
                        InputInstance = inAsm?.Instance ?? 101,
                        InputBytes = inAsm?.ByteSize ?? 4,
                        IncludeRunIdleHeader = true
                    });
                }
            }

            return doc;
        }

        private static Dictionary<string, Dictionary<string, string>> ParseIniSections(string content)
        {
            var sections = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> cur = null;
            var currentKey = new StringBuilder();
            var currentVal = new StringBuilder();
            bool inEntry = false;

            void Flush()
            {
                if (cur != null && inEntry && currentKey.Length > 0)
                {
                    cur[currentKey.ToString().Trim()] = currentVal.ToString().Trim().TrimEnd(';');
                }
                currentKey.Clear();
                currentVal.Clear();
                inEntry = false;
            }

            using (var reader = new StringReader(content))
            {
                string raw;
                while ((raw = reader.ReadLine()) != null)
                {
                    string line = StripEdsComment(raw).Trim();
                    if (string.IsNullOrEmpty(line)) continue;

                    if (line.StartsWith("[") && line.EndsWith("]"))
                    {
                        Flush();
                        string secName = line.Substring(1, line.Length - 2).Trim();
                        if (!sections.TryGetValue(secName, out cur))
                        {
                            cur = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                            sections[secName] = cur;
                        }
                        continue;
                    }

                    if (cur == null) continue;

                    if (!inEntry)
                    {
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        currentKey.Append(line.Substring(0, eq).Trim());
                        string rest = line.Substring(eq + 1).Trim();
                        currentVal.Append(rest);
                        inEntry = true;
                        if (rest.EndsWith(";")) Flush();
                    }
                    else
                    {
                        currentVal.Append(' ').Append(line);
                        if (line.EndsWith(";")) Flush();
                    }
                }
                Flush();
            }

            return sections;
        }

        private static string StripEdsComment(string line)
        {
            bool inQuote = false;
            for (int i = 0; i < line.Length; i++)
            {
                if (line[i] == '"') inQuote = !inQuote;
                else if (line[i] == '$' && !inQuote) return line.Substring(0, i);
            }
            return line;
        }

        private static List<string> SplitCsvRespectingQuotes(string input)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(input)) return list;
            var sb = new StringBuilder();
            bool inQuote = false;
            foreach (char c in input)
            {
                if (c == '"')
                {
                    inQuote = !inQuote;
                    sb.Append(c);
                }
                else if (c == ',' && !inQuote)
                {
                    list.Add(sb.ToString().Trim());
                    sb.Clear();
                }
                else
                {
                    sb.Append(c);
                }
            }
            list.Add(sb.ToString().Trim());
            return list;
        }

        private static List<string> SplitSpaceOrComma(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return new List<string>();
            return input.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        }

        private static void ParseConnectionPath(
            string pathText,
            Dictionary<string, EdsAssemblyInfo> assemblies,
            out ushort cfgInst,
            out ushort outInst,
            out ushort inInst)
        {
            cfgInst = 0;
            outInst = 0;
            inInst = 0;
            if (string.IsNullOrWhiteSpace(pathText)) return;

            var expanded = Regex.Replace(pathText, @"\[?(Assem\d+)\]?", m =>
            {
                if (assemblies.TryGetValue(m.Groups[1].Value, out var a) && a.Instance > 0)
                    return a.Instance <= 0xFF
                        ? a.Instance.ToString("X2", CultureInfo.InvariantCulture)
                        : $"{(a.Instance & 0xFF):X2} {(a.Instance >> 8):X2}";
                return m.Value;
            }, RegexOptions.IgnoreCase);

            var tokens = expanded.Split(new[] { ' ', '\t', ',', '[', ']' }, StringSplitOptions.RemoveEmptyEntries);
            var bytes = new List<byte>();
            foreach (var tok in tokens)
            {
                if (byte.TryParse(tok, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
                    bytes.Add(b);
            }

            var connPoints = new List<ushort>();
            int idx = 0;
            while (idx < bytes.Count)
            {
                byte seg = bytes[idx++];
                if (seg == 0x20 && idx < bytes.Count) { idx++; }
                else if (seg == 0x21 && idx + 2 < bytes.Count) { idx += 3; }
                else if (seg == 0x24 && idx < bytes.Count) { cfgInst = bytes[idx++]; }
                else if (seg == 0x25 && idx + 2 < bytes.Count)
                {
                    idx++;
                    cfgInst = (ushort)(bytes[idx] | (bytes[idx + 1] << 8));
                    idx += 2;
                }
                else if (seg == 0x2C && idx < bytes.Count) { connPoints.Add(bytes[idx++]); }
                else if (seg == 0x2D && idx + 2 < bytes.Count)
                {
                    idx++;
                    connPoints.Add((ushort)(bytes[idx] | (bytes[idx + 1] << 8)));
                    idx += 2;
                }
            }

            if (connPoints.Count >= 1) outInst = connPoints[0];
            if (connPoints.Count >= 2) inInst = connPoints[1];
        }

        private static ushort ParseInstanceFromPath(string pathText)
        {
            if (string.IsNullOrWhiteSpace(pathText)) return 0;
            var tokens = pathText.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < tokens.Length; i++)
            {
                if (string.Equals(tokens[i], "24", StringComparison.OrdinalIgnoreCase) && i + 1 < tokens.Length)
                {
                    if (byte.TryParse(tokens[i + 1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte v)) return v;
                }
                if (string.Equals(tokens[i], "25", StringComparison.OrdinalIgnoreCase) && i + 3 < tokens.Length)
                {
                    if (byte.TryParse(tokens[i + 2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte lo) &&
                        byte.TryParse(tokens[i + 3], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte hi))
                        return (ushort)(lo | (hi << 8));
                }
            }
            return 0;
        }

        private static int ResolveSizeField(string token, Dictionary<string, int> paramDefaults)
        {
            if (string.IsNullOrWhiteSpace(token)) return 0;
            string clean = token.Trim().Trim('[', ']');
            if (TryParseInt(clean, out int v)) return v;
            if (paramDefaults.TryGetValue(clean, out int pv)) return pv;
            return 0;
        }

        private static string GetVal(Dictionary<string, string> sec, string key) =>
            sec.TryGetValue(key, out var v) ? v : string.Empty;

        private static string Unquote(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return string.Empty;
            s = s.Trim();
            if (s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"')
                return s.Substring(1, s.Length - 2);
            return s;
        }

        private static bool TryParseInt(string s, out int val)
        {
            val = 0;
            if (string.IsNullOrWhiteSpace(s)) return false;
            s = s.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return int.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out val);
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out val);
        }

        private static bool TryParseUShort(string s, out ushort val)
        {
            val = 0;
            if (string.IsNullOrWhiteSpace(s)) return false;
            s = s.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return ushort.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out val);
            return ushort.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out val);
        }
    }
}
