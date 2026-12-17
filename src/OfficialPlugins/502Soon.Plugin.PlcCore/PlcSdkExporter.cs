using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CSharp;

namespace Soon502.Plugin.PlcCore
{
    public sealed class PlcExportPoint
    {
        public string Name { get; set; }
        public string Address { get; set; }
        public string DataType { get; set; }
    }

    public sealed class PlcSdkExportRequest
    {
        public string BrandId { get; set; }
        public string BrandName { get; set; }
        public PlcConnectionConfig Config { get; set; }
        public IReadOnlyList<PlcExportPoint> WatchPoints { get; set; }
        public string OutputDllPath { get; set; }
        public string SyCommunicationDllPath { get; set; }
        public string NewtonsoftJsonDllPath { get; set; }
    }

    public sealed class PlcSdkExportResult
    {
        public string OutputDirectory { get; set; }
        public string DllPath { get; set; }
        public string XmlDocPath { get; set; }
        public string SourcePath { get; set; }
        public string ExamplePath { get; set; }
        public string ReadmePath { get; set; }
        public string ClassName { get; set; }
        public string NamespaceName { get; set; }
        public int TypedPointCount { get; set; }
    }

    public static class PlcSdkExporter
    {
        private const string DocPrefix = "/" + "/" + "/ ";

        public static string SuggestDefaultDllFileName(string brandId, string model)
        {
            string b = SanitizeAsciiToken(brandId, "Plc");
            string m = SanitizeAsciiToken(model, "Client");
            return $"Soon502.Plc.{b}_{m}.dll";
        }

        public static PlcSdkExportResult Export(PlcSdkExportRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (request.Config == null) throw new ArgumentNullException(nameof(request.Config));
            if (string.IsNullOrWhiteSpace(request.OutputDllPath))
                throw new ArgumentException("请指定导出 DLL 文件路径。", nameof(request.OutputDllPath));

            string syDll = ResolveSyCommunicationDll(request.SyCommunicationDllPath);
            if (string.IsNullOrWhiteSpace(syDll) || !File.Exists(syDll))
                throw new FileNotFoundException("未找到底层通讯库 Sy.Communication.dll，无法编译导出。");

            string fullDllPath = Path.GetFullPath(request.OutputDllPath);
            if (!fullDllPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                fullDllPath += ".dll";

            string outputDir = Path.GetDirectoryName(fullDllPath);
            Directory.CreateDirectory(outputDir);

            string baseName = Path.GetFileNameWithoutExtension(fullDllPath);
            string className = BuildClientClassName(baseName);
            string nsName = "Soon502.PlcSdk";

            string xmlDocPath = Path.Combine(outputDir, baseName + ".xml");
            string sourcePath = Path.Combine(outputDir, className + ".cs");
            string examplePath = Path.Combine(outputDir, "Example.cs");
            string readmePath = Path.Combine(outputDir, "README.md");

            var points = (request.WatchPoints ?? Array.Empty<PlcExportPoint>())
                .Where(p => p != null && !string.IsNullOrWhiteSpace(p.Address))
                .ToList();

            var pointMethods = AssignUniqueMethodNames(points);
            string sourceCode = GenerateClientSource(nsName, className, request.BrandId, request.BrandName, request.Config, pointMethods);
            File.WriteAllText(sourcePath, sourceCode, new UTF8Encoding(false));

            CompileToDll(sourceCode, fullDllPath, xmlDocPath, syDll);

            string copiedSy = Path.Combine(outputDir, "Sy.Communication.dll");
            if (!string.Equals(Path.GetFullPath(syDll), Path.GetFullPath(copiedSy), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(syDll, copiedSy, overwrite: true);
            }

            string newtonsoft = ResolveNewtonsoftDll(request.NewtonsoftJsonDllPath, syDll);
            if (!string.IsNullOrWhiteSpace(newtonsoft) && File.Exists(newtonsoft))
            {
                string copiedJson = Path.Combine(outputDir, "Newtonsoft.Json.dll");
                if (!string.Equals(Path.GetFullPath(newtonsoft), Path.GetFullPath(copiedJson), StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(newtonsoft, copiedJson, overwrite: true);
                }
            }

            File.WriteAllText(examplePath, GenerateExampleSource(nsName, className, request.Config, pointMethods), new UTF8Encoding(false));
            File.WriteAllText(readmePath, GenerateReadme(nsName, className, baseName, request.BrandName, request.Config, pointMethods), new UTF8Encoding(false));

            return new PlcSdkExportResult
            {
                OutputDirectory = outputDir,
                DllPath = fullDllPath,
                XmlDocPath = xmlDocPath,
                SourcePath = sourcePath,
                ExamplePath = examplePath,
                ReadmePath = readmePath,
                ClassName = className,
                NamespaceName = nsName,
                TypedPointCount = pointMethods.Count
            };
        }

        private static void CompileToDll(string sourceCode, string outputDllPath, string xmlDocPath, string syDllPath)
        {
            var providerOptions = new Dictionary<string, string> { { "CompilerVersion", "v4.0" } };
            using (var provider = new CSharpCodeProvider(providerOptions))
            {
                var cp = new CompilerParameters
                {
                    GenerateExecutable = false,
                    GenerateInMemory = false,
                    OutputAssembly = outputDllPath,
                    IncludeDebugInformation = false,
                    TreatWarningsAsErrors = false,
                    CompilerOptions = $"/optimize+ /platform:anycpu /doc:\"{xmlDocPath}\""
                };

                cp.ReferencedAssemblies.Add("System.dll");
                cp.ReferencedAssemblies.Add("System.Core.dll");
                cp.ReferencedAssemblies.Add(syDllPath);

                var res = provider.CompileAssemblyFromSource(cp, sourceCode);
                if (res.Errors.HasErrors)
                {
                    var sb = new StringBuilder();
                    foreach (CompilerError err in res.Errors)
                    {
                        if (!err.IsWarning)
                            sb.AppendLine($"Line {err.Line}: [{err.ErrorNumber}] {err.ErrorText}");
                    }
                    throw new InvalidOperationException("编译集成 DLL 失败：\n" + sb);
                }
            }
        }

        private static string ResolveSyCommunicationDll(string explicitPath)
        {
            if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath))
                return explicitPath;

            try
            {
                var loc = typeof(Sy.Communication.OperateResult).Assembly.Location;
                if (!string.IsNullOrWhiteSpace(loc) && File.Exists(loc))
                    return loc;
            }
            catch { }

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            var direct = Path.Combine(baseDir, "Sy.Communication.dll");
            if (File.Exists(direct)) return direct;

            var plcCoreRoot = Path.Combine(baseDir, "plugins", "502soon.plugin.plc-core");
            if (Directory.Exists(plcCoreRoot))
            {
                var found = Directory.GetFiles(plcCoreRoot, "Sy.Communication.dll", SearchOption.AllDirectories)
                    .OrderByDescending(f => File.GetLastWriteTimeUtc(f))
                    .FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(found)) return found;
            }

            var pluginsRoot = Path.Combine(baseDir, "plugins");
            if (Directory.Exists(pluginsRoot))
            {
                var any = Directory.GetFiles(pluginsRoot, "Sy.Communication.dll", SearchOption.AllDirectories)
                    .OrderByDescending(f => File.GetLastWriteTimeUtc(f))
                    .FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(any)) return any;
            }

            return null;
        }

        private static string ResolveNewtonsoftDll(string explicitPath, string syDllPath)
        {
            if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath))
                return explicitPath;

            var nearSy = Path.Combine(Path.GetDirectoryName(syDllPath) ?? string.Empty, "Newtonsoft.Json.dll");
            if (File.Exists(nearSy)) return nearSy;

            var inBase = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Newtonsoft.Json.dll");
            if (File.Exists(inBase)) return inBase;

            return null;
        }

        private sealed class ResolvedPoint
        {
            public string RawName { get; set; }
            public string Address { get; set; }
            public string DataType { get; set; }
            public string MethodSuffix { get; set; }
            public string CsType { get; set; }
            public string ReadCall { get; set; }
        }

        private static List<ResolvedPoint> AssignUniqueMethodNames(List<PlcExportPoint> points)
        {
            var result = new List<ResolvedPoint>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var p in points)
            {
                string rawLabel = !string.IsNullOrWhiteSpace(p.Name) ? p.Name : p.Address;
                string suffix = SanitizeIdentifier(rawLabel);
                if (string.IsNullOrEmpty(suffix)) suffix = SanitizeIdentifier(p.Address);
                if (string.IsNullOrEmpty(suffix)) suffix = "Point";

                string candidate = suffix;
                int n = 2;
                while (!used.Add(candidate))
                {
                    candidate = suffix + "_" + n;
                    n++;
                }

                string dt = (p.DataType ?? "Int16").Trim();
                MapDataType(dt, out string csType, out string readCall);
                result.Add(new ResolvedPoint
                {
                    RawName = rawLabel,
                    Address = p.Address.Trim(),
                    DataType = dt,
                    MethodSuffix = candidate,
                    CsType = csType,
                    ReadCall = readCall
                });
            }

            return result;
        }

        private static void MapDataType(string dataType, out string csType, out string readCall)
        {
            switch (dataType)
            {
                case "Bool":
                    csType = "bool";
                    readCall = "ReadBool";
                    break;
                case "UInt16":
                    csType = "ushort";
                    readCall = "ReadUInt16";
                    break;
                case "Int32":
                    csType = "int";
                    readCall = "ReadInt32";
                    break;
                case "Float":
                    csType = "float";
                    readCall = "ReadFloat";
                    break;
                case "Double":
                    csType = "double";
                    readCall = "ReadDouble";
                    break;
                case "String":
                    csType = "string";
                    readCall = "ReadString";
                    break;
                default:
                    csType = "short";
                    readCall = "ReadInt16";
                    break;
            }
        }

        private static string GenerateClientSource(
            string nsName,
            string className,
            string brandId,
            string brandName,
            PlcConnectionConfig cfg,
            List<ResolvedPoint> points)
        {
            var sb = new StringBuilder(8192);
            string brandKey = (brandId ?? string.Empty).Trim().ToLowerInvariant();
            string brandTitle = string.IsNullOrWhiteSpace(brandName) ? brandKey : brandName;
            string model = cfg.Model ?? string.Empty;
            string ip = cfg.IpAddress ?? "127.0.0.1";
            int port = cfg.Port > 0 ? cfg.Port : 502;
            string localBind = cfg.LocalBindIp ?? "0.0.0.0";
            string extra = cfg.ExtraParam ?? string.Empty;

            sb.AppendLine("using System;");
            sb.AppendLine("using System.Net;");
            sb.AppendLine("using Sy.Communication;");
            sb.AppendLine("using Sy.Communication.Core;");
            sb.AppendLine("using Sy.Communication.Core.Device;");
            AppendBrandUsing(sb, brandKey);
            sb.AppendLine();
            sb.AppendLine("namespace " + nsName);
            sb.AppendLine("{");
            sb.AppendLine("    " + DocPrefix + "<summary>");
            sb.AppendLine("    " + DocPrefix + EscapeXml($"{brandTitle} ({model}) 通讯客户端，由 502速连 自动生成。"));
            sb.AppendLine("    " + DocPrefix + "</summary>");
            sb.AppendLine("    public sealed class " + className + " : IDisposable");
            sb.AppendLine("    {");
            sb.AppendLine("        " + DocPrefix + "<summary>默认 PLC IP 地址。</summary>");
            sb.AppendLine("        public const string DefaultIp = " + Quote(ip) + ";");
            sb.AppendLine("        " + DocPrefix + "<summary>默认 PLC 端口。</summary>");
            sb.AppendLine("        public const int DefaultPort = " + port + ";");
            sb.AppendLine("        " + DocPrefix + "<summary>默认 PLC 型号/协议。</summary>");
            sb.AppendLine("        public const string DefaultModel = " + Quote(model) + ";");
            sb.AppendLine("        " + DocPrefix + "<summary>默认本机出口网卡 IP（0.0.0.0 表示自动路由）。</summary>");
            sb.AppendLine("        public const string DefaultLocalBindIp = " + Quote(localBind) + ";");
            sb.AppendLine("        " + DocPrefix + "<summary>默认机架号 (Rack)。</summary>");
            sb.AppendLine("        public const byte DefaultRack = " + cfg.Rack + ";");
            sb.AppendLine("        " + DocPrefix + "<summary>默认槽位号 (Slot)。</summary>");
            sb.AppendLine("        public const byte DefaultSlot = " + cfg.Slot + ";");
            sb.AppendLine("        " + DocPrefix + "<summary>默认站号 (Station)。</summary>");
            sb.AppendLine("        public const byte DefaultStation = " + cfg.Station + ";");
            sb.AppendLine("        " + DocPrefix + "<summary>默认扩展参数。</summary>");
            sb.AppendLine("        public const string DefaultExtraParam = " + Quote(extra) + ";");
            sb.AppendLine();
            sb.AppendLine("        private readonly object _ioLock = new object();");
            sb.AppendLine("        private IReadWriteNet _client;");
            sb.AppendLine("        private Action _disconnectAction;");
            sb.AppendLine("        private bool _connected;");
            sb.AppendLine("        private bool _disposed;");
            sb.AppendLine();
            sb.AppendLine("        " + DocPrefix + "<summary>当前目标 PLC IP 地址。</summary>");
            sb.AppendLine("        public string IpAddress { get; private set; }");
            sb.AppendLine("        " + DocPrefix + "<summary>当前目标 PLC 端口。</summary>");
            sb.AppendLine("        public int Port { get; private set; }");
            sb.AppendLine("        " + DocPrefix + "<summary>当前本机出口网卡 IP。</summary>");
            sb.AppendLine("        public string LocalBindIp { get; private set; }");
            sb.AppendLine("        " + DocPrefix + "<summary>当前连接状态。</summary>");
            sb.AppendLine("        public bool IsConnected { get { return _connected && !_disposed && _client != null; } }");
            sb.AppendLine("        " + DocPrefix + "<summary>最近一次操作错误信息。</summary>");
            sb.AppendLine("        public string LastError { get; private set; }");
            sb.AppendLine("        " + DocPrefix + "<summary>底层 Sy.Communication 原始读写接口（用于高级批量/自定义读写）。</summary>");
            sb.AppendLine("        public IReadWriteNet RawClient { get { return _client; } }");
            sb.AppendLine();
            sb.AppendLine("        " + DocPrefix + "<summary>使用在 502速连 中已测试通过的默认参数创建客户端。</summary>");
            sb.AppendLine("        public " + className + "() : this(DefaultIp, DefaultPort, DefaultLocalBindIp)");
            sb.AppendLine("        {");
            sb.AppendLine("        }");
            sb.AppendLine();
            sb.AppendLine("        " + DocPrefix + "<summary>使用自定义 IP、端口与可选出口网卡创建客户端。</summary>");
            sb.AppendLine("        " + DocPrefix + "<param name=\"ipAddress\">目标 PLC IP 地址。</param>");
            sb.AppendLine("        " + DocPrefix + "<param name=\"port\">目标 PLC 端口。</param>");
            sb.AppendLine("        " + DocPrefix + "<param name=\"localBindIp\">本机出口网卡 IP，留空或 0.0.0.0 表示系统自动选择。</param>");
            sb.AppendLine("        public " + className + "(string ipAddress, int port = DefaultPort, string localBindIp = DefaultLocalBindIp)");
            sb.AppendLine("        {");
            sb.AppendLine("            IpAddress = string.IsNullOrWhiteSpace(ipAddress) ? DefaultIp : ipAddress.Trim();");
            sb.AppendLine("            Port = port > 0 ? port : DefaultPort;");
            sb.AppendLine("            LocalBindIp = string.IsNullOrWhiteSpace(localBindIp) ? \"0.0.0.0\" : localBindIp.Trim();");
            sb.AppendLine("            LastError = string.Empty;");
            sb.AppendLine("        }");
            sb.AppendLine();
            sb.AppendLine("        " + DocPrefix + "<summary>建立与 PLC 的通讯连接。</summary>");
            sb.AppendLine("        " + DocPrefix + "<returns>true 表示连接成功；false 可查看 LastError 获取失败原因。</returns>");
            sb.AppendLine("        public bool Connect()");
            sb.AppendLine("        {");
            sb.AppendLine("            lock (_ioLock)");
            sb.AppendLine("            {");
            sb.AppendLine("                DisconnectInternal();");
            sb.AppendLine("                LastError = string.Empty;");
            sb.AppendLine("                try");
            sb.AppendLine("                {");
            AppendBrandConnectBody(sb, brandKey, model, cfg);
            sb.AppendLine("                    _connected = true;");
            sb.AppendLine("                    return true;");
            sb.AppendLine("                }");
            sb.AppendLine("                catch (Exception ex)");
            sb.AppendLine("                {");
            sb.AppendLine("                    LastError = ex.Message;");
            sb.AppendLine("                    DisconnectInternal();");
            sb.AppendLine("                    return false;");
            sb.AppendLine("                }");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
            sb.AppendLine();
            sb.AppendLine("        " + DocPrefix + "<summary>断开与 PLC 的通讯连接并释放套接字。</summary>");
            sb.AppendLine("        public void Disconnect()");
            sb.AppendLine("        {");
            sb.AppendLine("            lock (_ioLock)");
            sb.AppendLine("            {");
            sb.AppendLine("                DisconnectInternal();");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
            sb.AppendLine();
            sb.AppendLine("        private void DisconnectInternal()");
            sb.AppendLine("        {");
            sb.AppendLine("            _connected = false;");
            sb.AppendLine("            Action act = _disconnectAction;");
            sb.AppendLine("            IReadWriteNet cli = _client;");
            sb.AppendLine("            _disconnectAction = null;");
            sb.AppendLine("            _client = null;");
            sb.AppendLine("            if (act != null) { try { act(); } catch { } }");
            sb.AppendLine("            IDisposable disp = cli as IDisposable;");
            sb.AppendLine("            if (disp != null) { try { disp.Dispose(); } catch { } }");
            sb.AppendLine("        }");
            sb.AppendLine();
            sb.AppendLine("        private IReadWriteNet EnsureClient()");
            sb.AppendLine("        {");
            sb.AppendLine("            if (_disposed) throw new ObjectDisposedException(" + Quote(className) + ");");
            sb.AppendLine("            if (_client == null || !_connected) throw new InvalidOperationException(\"PLC 未连接，请先调用 Connect()。\");");
            sb.AppendLine("            return _client;");
            sb.AppendLine("        }");
            sb.AppendLine();
            AppendGenericReadWriteMethods(sb);
            AppendTypedPointMethods(sb, points);
            sb.AppendLine("        " + DocPrefix + "<summary>释放通讯连接资源。</summary>");
            sb.AppendLine("        public void Dispose()");
            sb.AppendLine("        {");
            sb.AppendLine("            lock (_ioLock)");
            sb.AppendLine("            {");
            sb.AppendLine("                if (_disposed) return;");
            sb.AppendLine("                _disposed = true;");
            sb.AppendLine("                DisconnectInternal();");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static void AppendBrandUsing(StringBuilder sb, string brandKey)
        {
            switch (brandKey)
            {
                case "siemens":
                    sb.AppendLine("using Sy.Communication.Profinet.Siemens;");
                    break;
                case "melsec":
                    sb.AppendLine("using Sy.Communication.Profinet.Melsec;");
                    break;
                case "omron":
                    sb.AppendLine("using Sy.Communication.Profinet.Omron;");
                    break;
                case "inovance":
                    sb.AppendLine("using Sy.Communication.Profinet.Inovance;");
                    break;
                case "keyence":
                    sb.AppendLine("using Sy.Communication.Profinet.Keyence;");
                    break;
                case "allenbradley":
                    sb.AppendLine("using Sy.Communication.Profinet.AllenBradley;");
                    break;
                default:
                    sb.AppendLine("using Sy.Communication.ModBus;");
                    break;
            }
        }

        private static void AppendBrandConnectBody(StringBuilder sb, string brandKey, string model, PlcConnectionConfig cfg)
        {
            sb.AppendLine("                    IPAddress bindIp;");
            sb.AppendLine("                    bool hasBind = IPAddress.TryParse(LocalBindIp, out bindIp) && !IPAddress.Any.Equals(bindIp);");

            switch (brandKey)
            {
                case "siemens":
                    sb.AppendLine("                    SiemensPLCS series;");
                    sb.AppendLine("                    if (!Enum.TryParse(DefaultModel, out series)) series = SiemensPLCS.S1200;");
                    sb.AppendLine("                    SiemensS7Net plc = new SiemensS7Net(series, IpAddress);");
                    sb.AppendLine("                    plc.Port = Port;");
                    sb.AppendLine("                    plc.Rack = DefaultRack;");
                    sb.AppendLine("                    plc.Slot = DefaultSlot;");
                    sb.AppendLine("                    plc.ConnectTimeOut = 3500;");
                    sb.AppendLine("                    plc.ReceiveTimeOut = 3000;");
                    sb.AppendLine("                    if (hasBind) plc.LocalBinding = new IPEndPoint(bindIp, 0);");
                    sb.AppendLine("                    OperateResult r = plc.ConnectServer();");
                    sb.AppendLine("                    if (!r.IsSuccess) { plc.Dispose(); LastError = r.Message; return false; }");
                    sb.AppendLine("                    _client = plc;");
                    sb.AppendLine("                    _disconnectAction = delegate { plc.ConnectClose(); };");
                    break;

                case "melsec":
                    if (model.Contains("ASCII"))
                        sb.AppendLine("                    DeviceTcpNet plc = new MelsecMcAsciiNet(IpAddress, Port);");
                    else if (model.Contains("iQ-R"))
                        sb.AppendLine("                    DeviceTcpNet plc = new MelsecMcRNet(IpAddress, Port);");
                    else if (model.Contains("A1E"))
                        sb.AppendLine("                    DeviceTcpNet plc = new MelsecA1ENet(IpAddress, Port);");
                    else
                        sb.AppendLine("                    DeviceTcpNet plc = new MelsecMcNet(IpAddress, Port);");
                    sb.AppendLine("                    plc.ConnectTimeOut = 3500;");
                    sb.AppendLine("                    plc.ReceiveTimeOut = 3000;");
                    sb.AppendLine("                    if (hasBind) plc.LocalBinding = new IPEndPoint(bindIp, 0);");
                    sb.AppendLine("                    OperateResult r = plc.ConnectServer();");
                    sb.AppendLine("                    if (!r.IsSuccess) { plc.Dispose(); LastError = r.Message; return false; }");
                    sb.AppendLine("                    _client = plc;");
                    sb.AppendLine("                    _disconnectAction = delegate { plc.ConnectClose(); };");
                    break;

                case "omron":
                    byte sa1 = 0, da1 = 0;
                    if (!string.IsNullOrWhiteSpace(cfg.ExtraParam))
                    {
                        var parts = cfg.ExtraParam.Split(',');
                        if (parts.Length > 0) byte.TryParse(parts[0].Trim(), out sa1);
                        if (parts.Length > 1) byte.TryParse(parts[1].Trim(), out da1);
                    }
                    if (model.Contains("UDP"))
                    {
                        sb.AppendLine("                    OmronFinsUdp plc = new OmronFinsUdp(IpAddress, Port);");
                        sb.AppendLine("                    plc.SA1 = " + sa1 + ";");
                        sb.AppendLine("                    plc.DA1 = " + da1 + ";");
                        sb.AppendLine("                    plc.ReceiveTimeOut = 3000;");
                        sb.AppendLine("                    _client = plc;");
                        sb.AppendLine("                    _disconnectAction = delegate { };");
                    }
                    else if (model.Contains("CIP"))
                    {
                        sb.AppendLine("                    int cipPort = Port == 9600 ? 44818 : Port;");
                        sb.AppendLine("                    OmronCipNet plc = new OmronCipNet(IpAddress, cipPort);");
                        sb.AppendLine("                    plc.ConnectTimeOut = 3500;");
                        sb.AppendLine("                    plc.ReceiveTimeOut = 3000;");
                        sb.AppendLine("                    if (hasBind) plc.LocalBinding = new IPEndPoint(bindIp, 0);");
                        sb.AppendLine("                    OperateResult r = plc.ConnectServer();");
                        sb.AppendLine("                    if (!r.IsSuccess) { plc.Dispose(); LastError = r.Message; return false; }");
                        sb.AppendLine("                    _client = plc;");
                        sb.AppendLine("                    _disconnectAction = delegate { plc.ConnectClose(); };");
                    }
                    else
                    {
                        sb.AppendLine("                    OmronFinsNet plc = new OmronFinsNet(IpAddress, Port);");
                        sb.AppendLine("                    plc.SA1 = " + sa1 + ";");
                        sb.AppendLine("                    plc.DA1 = " + da1 + ";");
                        sb.AppendLine("                    plc.ConnectTimeOut = 3500;");
                        sb.AppendLine("                    plc.ReceiveTimeOut = 3000;");
                        sb.AppendLine("                    if (hasBind) plc.LocalBinding = new IPEndPoint(bindIp, 0);");
                        sb.AppendLine("                    OperateResult r = plc.ConnectServer();");
                        sb.AppendLine("                    if (!r.IsSuccess) { plc.Dispose(); LastError = r.Message; return false; }");
                        sb.AppendLine("                    _client = plc;");
                        sb.AppendLine("                    _disconnectAction = delegate { plc.ConnectClose(); };");
                    }
                    break;

                case "inovance":
                    sb.AppendLine("                    InovanceSeries series;");
                    sb.AppendLine("                    if (!Enum.TryParse(DefaultModel, out series)) series = InovanceSeries.AM;");
                    sb.AppendLine("                    InovanceTcpNet plc = new InovanceTcpNet(IpAddress, Port, DefaultStation);");
                    sb.AppendLine("                    plc.Series = series;");
                    sb.AppendLine("                    plc.ConnectTimeOut = 3500;");
                    sb.AppendLine("                    plc.ReceiveTimeOut = 3000;");
                    sb.AppendLine("                    if (hasBind) plc.LocalBinding = new IPEndPoint(bindIp, 0);");
                    sb.AppendLine("                    OperateResult r = plc.ConnectServer();");
                    sb.AppendLine("                    if (!r.IsSuccess) { plc.Dispose(); LastError = r.Message; return false; }");
                    sb.AppendLine("                    _client = plc;");
                    sb.AppendLine("                    _disconnectAction = delegate { plc.ConnectClose(); };");
                    break;

                case "keyence":
                    if (model.Contains("ASCII"))
                        sb.AppendLine("                    DeviceTcpNet plc = new KeyenceMcAsciiNet(IpAddress, Port);");
                    else if (model.Contains("Nano"))
                        sb.AppendLine("                    DeviceTcpNet plc = new KeyenceNanoSerialOverTcp(IpAddress, Port);");
                    else
                        sb.AppendLine("                    DeviceTcpNet plc = new KeyenceMcNet(IpAddress, Port);");
                    sb.AppendLine("                    plc.ConnectTimeOut = 3500;");
                    sb.AppendLine("                    plc.ReceiveTimeOut = 3000;");
                    sb.AppendLine("                    if (hasBind) plc.LocalBinding = new IPEndPoint(bindIp, 0);");
                    sb.AppendLine("                    OperateResult r = plc.ConnectServer();");
                    sb.AppendLine("                    if (!r.IsSuccess) { plc.Dispose(); LastError = r.Message; return false; }");
                    sb.AppendLine("                    _client = plc;");
                    sb.AppendLine("                    _disconnectAction = delegate { plc.ConnectClose(); };");
                    break;

                case "allenbradley":
                    if (model.Contains("Micro800"))
                        sb.AppendLine("                    AllenBradleyNet plc = new AllenBradleyMicroCip(IpAddress, Port);");
                    else
                        sb.AppendLine("                    AllenBradleyNet plc = new AllenBradleyNet(IpAddress, Port);");
                    sb.AppendLine("                    plc.Slot = DefaultSlot;");
                    sb.AppendLine("                    plc.ConnectTimeOut = 3500;");
                    sb.AppendLine("                    plc.ReceiveTimeOut = 3000;");
                    sb.AppendLine("                    if (hasBind) plc.LocalBinding = new IPEndPoint(bindIp, 0);");
                    sb.AppendLine("                    OperateResult r = plc.ConnectServer();");
                    sb.AppendLine("                    if (!r.IsSuccess) { plc.Dispose(); LastError = r.Message; return false; }");
                    sb.AppendLine("                    _client = plc;");
                    sb.AppendLine("                    _disconnectAction = delegate { plc.ConnectClose(); };");
                    break;

                default:
                    sb.AppendLine("                    ModbusTcpNet plc = new ModbusTcpNet(IpAddress, Port, DefaultStation);");
                    sb.AppendLine("                    plc.ConnectTimeOut = 3500;");
                    sb.AppendLine("                    plc.ReceiveTimeOut = 3000;");
                    sb.AppendLine("                    if (hasBind) plc.LocalBinding = new IPEndPoint(bindIp, 0);");
                    sb.AppendLine("                    OperateResult r = plc.ConnectServer();");
                    sb.AppendLine("                    if (!r.IsSuccess) { plc.Dispose(); LastError = r.Message; return false; }");
                    sb.AppendLine("                    _client = plc;");
                    sb.AppendLine("                    _disconnectAction = delegate { plc.ConnectClose(); };");
                    break;
            }
        }

        private static void AppendGenericReadWriteMethods(StringBuilder sb)
        {
            var specs = new[]
            {
                new[] { "Bool", "bool", "布尔值" },
                new[] { "Int16", "short", "16 位有符号整数" },
                new[] { "UInt16", "ushort", "16 位无符号整数" },
                new[] { "Int32", "int", "32 位有符号整数" },
                new[] { "UInt32", "uint", "32 位无符号整数" },
                new[] { "Float", "float", "32 位单精度浮点数" },
                new[] { "Double", "double", "64 位双精度浮点数" }
            };

            foreach (var s in specs)
            {
                string m = s[0];
                string t = s[1];
                string desc = s[2];

                sb.AppendLine("        " + DocPrefix + "<summary>读取指定地址的" + desc + "，失败抛出异常。</summary>");
                sb.AppendLine("        public " + t + " Read" + m + "(string address)");
                sb.AppendLine("        {");
                sb.AppendLine("            lock (_ioLock)");
                sb.AppendLine("            {");
                sb.AppendLine("                OperateResult<" + t + "> r = EnsureClient().Read" + m + "(address);");
                sb.AppendLine("                if (!r.IsSuccess) { LastError = r.Message; throw new InvalidOperationException(r.Message); }");
                sb.AppendLine("                LastError = string.Empty;");
                sb.AppendLine("                return r.Content;");
                sb.AppendLine("            }");
                sb.AppendLine("        }");
                sb.AppendLine();
                sb.AppendLine("        " + DocPrefix + "<summary>尝试读取指定地址的" + desc + "，不抛出通信异常。</summary>");
                sb.AppendLine("        public bool TryRead" + m + "(string address, out " + t + " value)");
                sb.AppendLine("        {");
                sb.AppendLine("            value = default(" + t + ");");
                sb.AppendLine("            lock (_ioLock)");
                sb.AppendLine("            {");
                sb.AppendLine("                if (_client == null || !_connected) { LastError = \"PLC 未连接\"; return false; }");
                sb.AppendLine("                OperateResult<" + t + "> r = _client.Read" + m + "(address);");
                sb.AppendLine("                if (!r.IsSuccess) { LastError = r.Message; return false; }");
                sb.AppendLine("                LastError = string.Empty;");
                sb.AppendLine("                value = r.Content;");
                sb.AppendLine("                return true;");
                sb.AppendLine("            }");
                sb.AppendLine("        }");
                sb.AppendLine();
                sb.AppendLine("        " + DocPrefix + "<summary>向指定地址写入" + desc + "。</summary>");
                sb.AppendLine("        public bool Write(string address, " + t + " value)");
                sb.AppendLine("        {");
                sb.AppendLine("            lock (_ioLock)");
                sb.AppendLine("            {");
                sb.AppendLine("                if (_client == null || !_connected) { LastError = \"PLC 未连接\"; return false; }");
                sb.AppendLine("                OperateResult r = _client.Write(address, value);");
                sb.AppendLine("                LastError = r.IsSuccess ? string.Empty : r.Message;");
                sb.AppendLine("                return r.IsSuccess;");
                sb.AppendLine("            }");
                sb.AppendLine("        }");
                sb.AppendLine();
            }

            sb.AppendLine("        " + DocPrefix + "<summary>读取指定地址的 ASCII/UTF-8 字符串。</summary>");
            sb.AppendLine("        public string ReadString(string address, ushort length = 12)");
            sb.AppendLine("        {");
            sb.AppendLine("            lock (_ioLock)");
            sb.AppendLine("            {");
            sb.AppendLine("                OperateResult<string> r = EnsureClient().ReadString(address, length);");
            sb.AppendLine("                if (!r.IsSuccess) { LastError = r.Message; throw new InvalidOperationException(r.Message); }");
            sb.AppendLine("                LastError = string.Empty;");
            sb.AppendLine("                return r.Content;");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
            sb.AppendLine();
            sb.AppendLine("        " + DocPrefix + "<summary>尝试读取指定地址的字符串。</summary>");
            sb.AppendLine("        public bool TryReadString(string address, ushort length, out string value)");
            sb.AppendLine("        {");
            sb.AppendLine("            value = string.Empty;");
            sb.AppendLine("            lock (_ioLock)");
            sb.AppendLine("            {");
            sb.AppendLine("                if (_client == null || !_connected) { LastError = \"PLC 未连接\"; return false; }");
            sb.AppendLine("                OperateResult<string> r = _client.ReadString(address, length);");
            sb.AppendLine("                if (!r.IsSuccess) { LastError = r.Message; return false; }");
            sb.AppendLine("                LastError = string.Empty;");
            sb.AppendLine("                value = r.Content;");
            sb.AppendLine("                return true;");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
            sb.AppendLine();
            sb.AppendLine("        " + DocPrefix + "<summary>向指定地址写入字符串。</summary>");
            sb.AppendLine("        public bool Write(string address, string value)");
            sb.AppendLine("        {");
            sb.AppendLine("            lock (_ioLock)");
            sb.AppendLine("            {");
            sb.AppendLine("                if (_client == null || !_connected) { LastError = \"PLC 未连接\"; return false; }");
            sb.AppendLine("                OperateResult r = _client.Write(address, value ?? string.Empty);");
            sb.AppendLine("                LastError = r.IsSuccess ? string.Empty : r.Message;");
            sb.AppendLine("                return r.IsSuccess;");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
            sb.AppendLine();
        }

        private static void AppendTypedPointMethods(StringBuilder sb, List<ResolvedPoint> points)
        {
            foreach (var p in points)
            {
                string addrLit = Quote(p.Address);
                string docMeta = EscapeXml($"{p.RawName} ({p.Address} / {p.DataType})");

                sb.AppendLine("        " + DocPrefix + "<summary>读取点位：" + docMeta + "。</summary>");
                if (p.CsType == "string")
                {
                    sb.AppendLine("        public string Read_" + p.MethodSuffix + "(ushort length = 12)");
                    sb.AppendLine("        {");
                    sb.AppendLine("            return ReadString(" + addrLit + ", length);");
                    sb.AppendLine("        }");
                }
                else
                {
                    sb.AppendLine("        public " + p.CsType + " Read_" + p.MethodSuffix + "()");
                    sb.AppendLine("        {");
                    sb.AppendLine("            return " + p.ReadCall + "(" + addrLit + ");");
                    sb.AppendLine("        }");
                }
                sb.AppendLine();
                sb.AppendLine("        " + DocPrefix + "<summary>写入点位：" + docMeta + "。</summary>");
                sb.AppendLine("        public bool Write_" + p.MethodSuffix + "(" + p.CsType + " value)");
                sb.AppendLine("        {");
                sb.AppendLine("            return Write(" + addrLit + ", value);");
                sb.AppendLine("        }");
                sb.AppendLine();
            }
        }

        private static string GenerateExampleSource(string nsName, string className, PlcConnectionConfig cfg, List<ResolvedPoint> points)
        {
            var sb = new StringBuilder();
            sb.AppendLine("using System;");
            sb.AppendLine("using " + nsName + ";");
            sb.AppendLine();
            sb.AppendLine("public static class PlcIntegrationExample");
            sb.AppendLine("{");
            sb.AppendLine("    public static void Main()");
            sb.AppendLine("    {");
            sb.AppendLine("        using (var plc = new " + className + "())");
            sb.AppendLine("        {");
            sb.AppendLine("            if (!plc.Connect())");
            sb.AppendLine("            {");
            sb.AppendLine("                Console.WriteLine(\"连接失败: \" + plc.LastError);");
            sb.AppendLine("                return;");
            sb.AppendLine("            }");
            sb.AppendLine();
            if (points.Count > 0)
            {
                var first = points[0];
                sb.AppendLine("            var val = plc.Read_" + first.MethodSuffix + "();");
                sb.AppendLine("            Console.WriteLine(\"" + EscapeString(first.RawName) + " = \" + val);");
            }
            else
            {
                sb.AppendLine("            short val;");
                sb.AppendLine("            if (plc.TryReadInt16(\"D100\", out val))");
                sb.AppendLine("            {");
                sb.AppendLine("                Console.WriteLine(\"D100 = \" + val);");
                sb.AppendLine("            }");
            }
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static string GenerateReadme(
            string nsName,
            string className,
            string baseName,
            string brandName,
            PlcConnectionConfig cfg,
            List<ResolvedPoint> points)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"# {brandName} ({cfg.Model}) 集成通讯库");
            sb.AppendLine();
            sb.AppendLine("由 **502速连** 导出，已固化调试验证通过的连接参数与变量监控点位，可直接集成到 C# / WinForms / WPF / .NET 4.8 / .NET 6-8 上位机项目。");
            sb.AppendLine();
            sb.AppendLine("## 1. 导出文件清单");
            sb.AppendLine($"- `{baseName}.dll` — 封装后的强类型通讯库（目标类：`{nsName}.{className}`）");
            sb.AppendLine($"- `{baseName}.xml` — Visual Studio 智能提示 XML 文档");
            sb.AppendLine("- `Sy.Communication.dll` — 底层工业通讯协议库（需随程序一起分发）");
            sb.AppendLine($"- `{className}.cs` — 自动生成的完整 C# 源码（可供二次定制）");
            sb.AppendLine("- `Example.cs` — 快速调用示例");
            sb.AppendLine();
            sb.AppendLine("## 2. 固化的连接参数");
            sb.AppendLine($"- 品牌 / 型号：`{brandName}` / `{cfg.Model}`");
            sb.AppendLine($"- 目标地址：`{cfg.IpAddress}:{cfg.Port}`");
            sb.AppendLine($"- 出口网卡：`{cfg.LocalBindIp}`");
            sb.AppendLine($"- Rack / Slot / 站号：`{cfg.Rack}` / `{cfg.Slot}` / `{cfg.Station}`");
            if (!string.IsNullOrWhiteSpace(cfg.ExtraParam))
                sb.AppendLine($"- 扩展参数：`{cfg.ExtraParam}`");
            sb.AppendLine();
            sb.AppendLine("## 3. 快速集成（2 步）");
            sb.AppendLine($"1. 在目标上位机项目中添加引用：`{baseName}.dll` 与 `Sy.Communication.dll`（若项目未引用过 `Newtonsoft.Json.dll`，请一并放到运行目录）。");
            sb.AppendLine($"2. 调用 `{className}`：");
            sb.AppendLine("```csharp");
            sb.AppendLine($"using {nsName};");
            sb.AppendLine();
            sb.AppendLine($"using (var plc = new {className}())");
            sb.AppendLine("{");
            sb.AppendLine("    if (plc.Connect())");
            sb.AppendLine("    {");
            if (points.Count > 0)
                sb.AppendLine($"        var v = plc.Read_{points[0].MethodSuffix}();");
            else
                sb.AppendLine("        short v = plc.ReadInt16(\"D100\");");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            sb.AppendLine("```");

            if (points.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("## 4. 自动生成的强类型点位方法");
                sb.AppendLine("| 点位名称 | PLC 地址 | 数据类型 | 读取方法 | 写入方法 |");
                sb.AppendLine("| --- | --- | --- | --- | --- |");
                foreach (var p in points)
                {
                    sb.AppendLine($"| {p.RawName} | `{p.Address}` | `{p.DataType}` | `Read_{p.MethodSuffix}()` | `Write_{p.MethodSuffix}({p.CsType})` |");
                }
            }

            return sb.ToString();
        }

        private static string BuildClientClassName(string baseName)
        {
            string cleaned = SanitizeIdentifier(baseName.Replace("Soon502.Plc.", string.Empty).Replace(".", "_"));
            if (string.IsNullOrWhiteSpace(cleaned)) cleaned = "Plc";
            if (!cleaned.EndsWith("Client", StringComparison.OrdinalIgnoreCase))
                cleaned += "Client";
            return cleaned;
        }

        private static string SanitizeAsciiToken(string input, string fallback)
        {
            if (string.IsNullOrWhiteSpace(input)) return fallback;
            var sb = new StringBuilder();
            bool prevUnderscore = false;
            foreach (char c in input)
            {
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))
                {
                    sb.Append(c);
                    prevUnderscore = false;
                }
                else if (!prevUnderscore && sb.Length > 0)
                {
                    sb.Append('_');
                    prevUnderscore = true;
                }
            }
            string s = sb.ToString().Trim('_');
            if (string.IsNullOrEmpty(s)) return fallback;
            if (char.IsLetter(s[0])) return char.ToUpperInvariant(s[0]) + s.Substring(1);
            return s;
        }

        private static string SanitizeIdentifier(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;
            var sb = new StringBuilder();
            bool prevUnderscore = false;
            foreach (char c in input.Trim())
            {
                if (char.IsLetterOrDigit(c) || c == '_')
                {
                    sb.Append(c);
                    prevUnderscore = false;
                }
                else if (!prevUnderscore && sb.Length > 0)
                {
                    sb.Append('_');
                    prevUnderscore = true;
                }
            }
            string s = sb.ToString().Trim('_');
            if (string.IsNullOrEmpty(s)) return string.Empty;
            if (char.IsDigit(s[0])) s = "_" + s;
            return s;
        }

        private static string Quote(string value) => "\"" + EscapeString(value) + "\"";

        private static string EscapeString(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            return value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n");
        }

        private static string EscapeXml(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            return value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }
    }
}
