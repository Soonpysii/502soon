using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Soon502.Harness.Core.Resilience;

namespace Soon502.Plugin.InovanceEip
{
    public enum EipErrorNo : int
    {
        ErrEipStopped = -2,
        OtherError = -1,
        Success = 0,
        InvalidConnectionInstance = 1,
        InvalidNetworkPathLocal = 2,
        ConnectionCountLimit = 3,
        OutOfMemory = 4,
        InvalidNetworkPathRemote = 5,
        NoResponse = 6,
        ErrorResponse = 7,
        InvalidDestination = 8,
        TagNameTooLong = 9,
        RequestDataTooLarge = 10,
        ConnectionTimedOut = 11,
        TagNameConvertFailed = 12,
        WriteDataSizeInconsistent = 13,
        ScanError = 14
    }

    public enum EipTagType : int
    {
        Undefine = -1,
        Bool = 0xC1,
        Sint = 0xC2,
        Int = 0xC3,
        Dint = 0xC4,
        Lint = 0xC5,
        Usint = 0xC6,
        Uint = 0xC7,
        Udint = 0xC8,
        Ulint = 0xC9,
        Real = 0xCA,
        Lreal = 0xCB,
        String = 0xD0,
        Wstring = 0xD5,
        Byte = 0xD1,
        Word = 0xD2,
        Dword = 0xD3,
        Lword = 0xD4,
        Struct = 0xA2,
        Time = 0xDB,
        Ltime = 0xD7,
        Date = 0xCD,
        TimeOfDay = 0xCE,
        DateAndTime = 0xCF,
        Array = 0xA3
    }

    public enum EipConnectionState : int
    {
        NonExistent = 0x0,
        Configuring = 0x1,
        Established = 0x3,
        TimedOut = 0x4,
        Closing = 0x6
    }

    public enum EipAlignType : int
    {
        Default = 0x00,
        InoProShop = 0x01
    }

    public sealed class EipTagReadResult
    {
        public string TagName { get; set; }
        public EipTagType DataType { get; set; }
        public byte[] RawBytes { get; set; } = Array.Empty<byte>();
        public string DisplayValue { get; set; }
        public string HexValue { get; set; }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeTagReadDataBase
    {
        public IntPtr pName;
        public int iElementCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeTagRetValue
    {
        public IntPtr pData;
        public EipTagType eType;
        public int iDataLength;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeTagWriteDataBase
    {
        public IntPtr pName;
        public IntPtr pData;
        public EipTagType eType;
        public int iDataLength;
        public int iElementCount;
    }

    public static class InovanceEipValueCodec
    {
        public static string TypeName(EipTagType t)
        {
            switch (t)
            {
                case EipTagType.Bool: return "BOOL";
                case EipTagType.Sint: return "SINT";
                case EipTagType.Int: return "INT";
                case EipTagType.Dint: return "DINT";
                case EipTagType.Lint: return "LINT";
                case EipTagType.Usint: return "USINT";
                case EipTagType.Uint: return "UINT";
                case EipTagType.Udint: return "UDINT";
                case EipTagType.Ulint: return "ULINT";
                case EipTagType.Real: return "REAL";
                case EipTagType.Lreal: return "LREAL";
                case EipTagType.String: return "STRING";
                case EipTagType.Wstring: return "WSTRING";
                case EipTagType.Byte: return "BYTE";
                case EipTagType.Word: return "WORD";
                case EipTagType.Dword: return "DWORD";
                case EipTagType.Lword: return "LWORD";
                case EipTagType.Struct: return "STRUCT";
                case EipTagType.Time: return "TIME";
                case EipTagType.Ltime: return "LTIME";
                case EipTagType.Date: return "DATE";
                case EipTagType.TimeOfDay: return "TOD";
                case EipTagType.DateAndTime: return "DT";
                case EipTagType.Array: return "ARRAY";
                default: return "RAW";
            }
        }

        public static string DescribeError(EipErrorNo err)
        {
            switch (err)
            {
                case EipErrorNo.Success: return "成功";
                case EipErrorNo.ErrEipStopped: return "EIP 协议栈未开启";
                case EipErrorNo.InvalidConnectionInstance: return "连接实例 ID 无效或已达上限";
                case EipErrorNo.InvalidNetworkPathLocal: return "网络路径格式错误";
                case EipErrorNo.ConnectionCountLimit: return "已达最大连接数限制";
                case EipErrorNo.OutOfMemory: return "协议栈内存溢出";
                case EipErrorNo.InvalidNetworkPathRemote: return "目标网络地址无效";
                case EipErrorNo.NoResponse: return "目标 PLC 无响应（请检查 IP / 防火墙 / EIP 从站是否启用）";
                case EipErrorNo.ErrorResponse: return "PLC 拒绝连接响应";
                case EipErrorNo.InvalidDestination: return "目标标签不存在（InoProShop 需加前缀如 Application__GVL__Tag）";
                case EipErrorNo.TagNameTooLong: return "标签名超过 255 字节";
                case EipErrorNo.RequestDataTooLarge: return "请求数据量超过分包上限";
                case EipErrorNo.ConnectionTimedOut: return "连接响应超时，请检查 PLC 是否离线";
                case EipErrorNo.TagNameConvertFailed: return "标签名语法解析失败";
                case EipErrorNo.WriteDataSizeInconsistent: return "写入数据字节长度与 PLC 标签实际长度不一致";
                case EipErrorNo.ScanError: return "扫描标签元信息失败（若刚下载过 PLC 程序请点「清理标签缓存」）";
                default: return $"错误码 {(int)err}";
            }
        }

        public static string DescribeState(EipConnectionState st)
        {
            switch (st)
            {
                case EipConnectionState.Established: return "已连接 (Class 3)";
                case EipConnectionState.Configuring: return "建链中";
                case EipConnectionState.TimedOut: return "连接超时";
                case EipConnectionState.Closing: return "关闭中";
                default: return "未连接";
            }
        }

        public static string FormatDecodedValue(EipTagType type, byte[] data)
        {
            if (data == null || data.Length == 0) return string.Empty;

            switch (type)
            {
                case EipTagType.Bool:
                    return string.Join(", ", data.Select(b => (b & 1) != 0 ? "True" : "False"));
                case EipTagType.Sint:
                    return string.Join(", ", data.Select(b => ((sbyte)b).ToString(CultureInfo.InvariantCulture)));
                case EipTagType.Usint:
                case EipTagType.Byte:
                    return string.Join(", ", data.Select(b => b.ToString(CultureInfo.InvariantCulture)));
                case EipTagType.Int:
                    return FormatFixedArray(data, 2, (b, o) => BitConverter.ToInt16(b, o).ToString(CultureInfo.InvariantCulture));
                case EipTagType.Uint:
                case EipTagType.Word:
                    return FormatFixedArray(data, 2, (b, o) => BitConverter.ToUInt16(b, o).ToString(CultureInfo.InvariantCulture));
                case EipTagType.Dint:
                case EipTagType.Time:
                    return FormatFixedArray(data, 4, (b, o) => BitConverter.ToInt32(b, o).ToString(CultureInfo.InvariantCulture));
                case EipTagType.Udint:
                case EipTagType.Dword:
                    return FormatFixedArray(data, 4, (b, o) => BitConverter.ToUInt32(b, o).ToString(CultureInfo.InvariantCulture));
                case EipTagType.Lint:
                case EipTagType.Ltime:
                    return FormatFixedArray(data, 8, (b, o) => BitConverter.ToInt64(b, o).ToString(CultureInfo.InvariantCulture));
                case EipTagType.Ulint:
                case EipTagType.Lword:
                    return FormatFixedArray(data, 8, (b, o) => BitConverter.ToUInt64(b, o).ToString(CultureInfo.InvariantCulture));
                case EipTagType.Real:
                    return FormatFixedArray(data, 4, (b, o) => BitConverter.ToSingle(b, o).ToString("G6", CultureInfo.InvariantCulture));
                case EipTagType.Lreal:
                    return FormatFixedArray(data, 8, (b, o) => BitConverter.ToDouble(b, o).ToString("G10", CultureInfo.InvariantCulture));
                case EipTagType.String:
                    return Encoding.UTF8.GetString(data).TrimEnd('\0');
                case EipTagType.Wstring:
                    return Encoding.Unicode.GetString(data).TrimEnd('\0');
                default:
                    return HexUtility.ToHexString(data);
            }
        }

        private static string FormatFixedArray(byte[] data, int elemSize, Func<byte[], int, string> formatter)
        {
            if (data.Length < elemSize || data.Length % elemSize != 0)
                return HexUtility.ToHexString(data);

            int count = data.Length / elemSize;
            var items = new string[count];
            for (int i = 0; i < count; i++) items[i] = formatter(data, i * elemSize);
            return string.Join(", ", items);
        }

        public static byte[] EncodeWriteValue(string typeKey, string text, out EipTagType hintType, out int inferredCount)
        {
            hintType = EipTagType.Undefine;
            inferredCount = 1;
            string raw = text ?? string.Empty;

            if (string.Equals(typeKey, "HEX", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(typeKey, "STRUCT", StringComparison.OrdinalIgnoreCase))
            {
                var bytes = HexUtility.ParseHex(raw);
                if (bytes.Length == 0) throw new ArgumentException("请输入有效的十六进制写入字节。");
                return bytes;
            }

            if (string.Equals(typeKey, "STRING", StringComparison.OrdinalIgnoreCase))
            {
                hintType = EipTagType.String;
                return Encoding.UTF8.GetBytes(raw);
            }

            if (string.Equals(typeKey, "WSTRING", StringComparison.OrdinalIgnoreCase))
            {
                hintType = EipTagType.Wstring;
                return Encoding.Unicode.GetBytes(raw);
            }

            var tokens = raw.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0) throw new ArgumentException("请输入要写入的数值。");
            inferredCount = tokens.Length;

            using (var ms = new MemoryStream())
            {
                foreach (var tok in tokens)
                {
                    switch (typeKey.ToUpperInvariant())
                    {
                        case "BOOL":
                            hintType = EipTagType.Bool;
                            bool bv = tok == "1" || string.Equals(tok, "true", StringComparison.OrdinalIgnoreCase);
                            ms.WriteByte(bv ? (byte)1 : (byte)0);
                            break;
                        case "SINT":
                            hintType = EipTagType.Sint;
                            ms.WriteByte((byte)sbyte.Parse(tok, CultureInfo.InvariantCulture));
                            break;
                        case "USINT":
                        case "BYTE":
                            hintType = EipTagType.Usint;
                            ms.WriteByte(byte.Parse(tok, CultureInfo.InvariantCulture));
                            break;
                        case "INT":
                            hintType = EipTagType.Int;
                            WriteBytes(ms, BitConverter.GetBytes(short.Parse(tok, CultureInfo.InvariantCulture)));
                            break;
                        case "UINT":
                        case "WORD":
                            hintType = EipTagType.Uint;
                            WriteBytes(ms, BitConverter.GetBytes(ushort.Parse(tok, CultureInfo.InvariantCulture)));
                            break;
                        case "DINT":
                            hintType = EipTagType.Dint;
                            WriteBytes(ms, BitConverter.GetBytes(int.Parse(tok, CultureInfo.InvariantCulture)));
                            break;
                        case "UDINT":
                        case "DWORD":
                            hintType = EipTagType.Udint;
                            WriteBytes(ms, BitConverter.GetBytes(uint.Parse(tok, CultureInfo.InvariantCulture)));
                            break;
                        case "LINT":
                            hintType = EipTagType.Lint;
                            WriteBytes(ms, BitConverter.GetBytes(long.Parse(tok, CultureInfo.InvariantCulture)));
                            break;
                        case "ULINT":
                        case "LWORD":
                            hintType = EipTagType.Ulint;
                            WriteBytes(ms, BitConverter.GetBytes(ulong.Parse(tok, CultureInfo.InvariantCulture)));
                            break;
                        case "REAL":
                            hintType = EipTagType.Real;
                            WriteBytes(ms, BitConverter.GetBytes(float.Parse(tok, CultureInfo.InvariantCulture)));
                            break;
                        case "LREAL":
                            hintType = EipTagType.Lreal;
                            WriteBytes(ms, BitConverter.GetBytes(double.Parse(tok, CultureInfo.InvariantCulture)));
                            break;
                        default:
                            throw new ArgumentException($"不支持的写入数据类型: {typeKey}");
                    }
                }
                return ms.ToArray();
            }
        }

        private static void WriteBytes(MemoryStream ms, byte[] data) => ms.Write(data, 0, data.Length);
    }

    public static class InovanceEipNativeBridge
    {
        private const uint LoadWithAlteredSearchPath = 0x00000008;
        private static readonly object StackLock = new object();
        private static bool _nativeLoaded;
        private static bool _stackStarted;
        private static string _claimedHostIp = string.Empty;
        private static int _activeConnectionCount;

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadLibraryEx(string lpFileName, IntPtr hFile, uint dwFlags);

        [DllImport("EipTagSimple.dll", CharSet = CharSet.Ansi, CallingConvention = CallingConvention.Cdecl)]
        private static extern bool EipStartExt(string pIpAddress, uint iPort);

        [DllImport("EipTagSimple.dll", CharSet = CharSet.Ansi, CallingConvention = CallingConvention.Cdecl)]
        private static extern void EipStop();

        [DllImport("EipTagSimple.dll", CharSet = CharSet.Ansi, CallingConvention = CallingConvention.Cdecl)]
        private static extern EipErrorNo EipOpenConnection(string pIpAddress, out int pInstanceID);

        [DllImport("EipTagSimple.dll", CharSet = CharSet.Ansi, CallingConvention = CallingConvention.Cdecl)]
        private static extern EipErrorNo EipCloseConnection(int iInstanceID);

        [DllImport("EipTagSimple.dll", CharSet = CharSet.Ansi, CallingConvention = CallingConvention.Cdecl)]
        private static extern EipConnectionState EipGetConnectionState(int iInstanceID);

        [DllImport("EipTagSimple.dll", CharSet = CharSet.Ansi, CallingConvention = CallingConvention.Cdecl)]
        private static extern bool DeleteTagListStru([In, Out] NativeTagRetValue[] pRetValue, int iNumOfTags);

        [DllImport("EipTagSimple.dll", CharSet = CharSet.Ansi, CallingConvention = CallingConvention.Cdecl)]
        private static extern EipErrorNo EipReadTagExt2(int iInstanceID, [In] NativeTagReadDataBase[] pTagReadData, [In, Out] NativeTagRetValue[] pTagDest);

        [DllImport("EipTagSimple.dll", CharSet = CharSet.Ansi, CallingConvention = CallingConvention.Cdecl)]
        private static extern EipErrorNo EipWriteTagExt2(int iInstanceID, [In] NativeTagWriteDataBase[] pTagWritenData);

        [DllImport("EipTagSimple.dll", CharSet = CharSet.Ansi, CallingConvention = CallingConvention.Cdecl)]
        private static extern EipErrorNo EipReadTagWithAlignment(int iInstanceID, EipAlignType eAlignType, [In] NativeTagReadDataBase[] pTagReadData, [In, Out] NativeTagRetValue[] pTagDest);

        [DllImport("EipTagSimple.dll", CharSet = CharSet.Ansi, CallingConvention = CallingConvention.Cdecl)]
        private static extern EipErrorNo EipWriteTagWithAlignment(int iInstanceID, EipAlignType eAlignType, [In] NativeTagWriteDataBase[] pTagWritenData);

        [DllImport("EipTagSimple.dll", CharSet = CharSet.Ansi, CallingConvention = CallingConvention.Cdecl)]
        private static extern EipErrorNo EipReadTagListExt(int iInstanceID, uint iNumOfTags, [In] NativeTagReadDataBase[] pTagList, [In, Out] NativeTagRetValue[] pDest, [MarshalAs(UnmanagedType.I1)] bool bScan);

        [DllImport("EipTagSimple.dll", CharSet = CharSet.Ansi, CallingConvention = CallingConvention.Cdecl)]
        private static extern EipErrorNo EipReadTagListWithAlignment(int iInstanceID, uint iNumOfTags, EipAlignType eAlignType, [In] NativeTagReadDataBase[] pTagList, [In, Out] NativeTagRetValue[] pDest);

        [DllImport("EipTagSimple.dll", CharSet = CharSet.Ansi, CallingConvention = CallingConvention.Cdecl)]
        private static extern void ResetTagInfo();

        public static string ActiveHostIp { get { lock (StackLock) { return _claimedHostIp; } } }
        public static bool IsNativeReady { get { lock (StackLock) { return _nativeLoaded; } } }

        public static void EnsureNativeLoaded(string pluginInstallDir)
        {
            lock (StackLock)
            {
                if (_nativeLoaded) return;

                string arch = Environment.Is64BitProcess ? "x64" : "x86";
                string nativeDir = ResolveNativeDirectory(pluginInstallDir, arch);
                if (string.IsNullOrWhiteSpace(nativeDir) || !Directory.Exists(nativeDir))
                    throw new DirectoryNotFoundException($"未找到汇川 EIP 原生库目录 (native\\{arch})。");

                string[] loadOrder = { "ucrtbased.dll", "vcruntime140d.dll", "ethernetip.dll", "EipTagSimple.dll" };
                foreach (var dll in loadOrder)
                {
                    string full = Path.Combine(nativeDir, dll);
                    if (!File.Exists(full)) continue;
                    var handle = LoadLibraryEx(full, IntPtr.Zero, LoadWithAlteredSearchPath);
                    if (handle == IntPtr.Zero && (dll == "ethernetip.dll" || dll == "EipTagSimple.dll"))
                    {
                        int winErr = Marshal.GetLastWin32Error();
                        throw new DllNotFoundException($"加载 {dll} ({arch}) 失败 (Win32={winErr})，请确认已安装 Visual C++ 2015-2022 Redistributable ({arch})。");
                    }
                }

                _nativeLoaded = true;
            }
        }

        private static string ResolveNativeDirectory(string pluginInstallDir, string arch)
        {
            if (!string.IsNullOrWhiteSpace(pluginInstallDir))
            {
                var p = Path.Combine(pluginInstallDir, "native", arch);
                if (Directory.Exists(p)) return p;
            }

            try
            {
                var asmLoc = typeof(InovanceEipNativeBridge).Assembly.Location;
                if (!string.IsNullOrWhiteSpace(asmLoc))
                {
                    var p = Path.Combine(Path.GetDirectoryName(asmLoc) ?? string.Empty, "native", arch);
                    if (Directory.Exists(p)) return p;
                }
            }
            catch { }

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            var direct = Path.Combine(baseDir, "native", arch);
            if (Directory.Exists(direct)) return direct;

            var pluginRoot = Path.Combine(baseDir, "plugins", "502soon.plugin.inovance-eip");
            if (Directory.Exists(pluginRoot))
            {
                var found = Directory.GetDirectories(pluginRoot, arch, SearchOption.AllDirectories)
                    .FirstOrDefault(d => File.Exists(Path.Combine(d, "EipTagSimple.dll")));
                if (!string.IsNullOrWhiteSpace(found)) return found;
            }

            return null;
        }

        public static int OpenSession(string pluginInstallDir, string hostNicIp, string plcIp)
        {
            EnsureNativeLoaded(pluginInstallDir);
            if (string.Equals(hostNicIp, plcIp, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("本机网卡 IP 与目标 PLC IP 相同，请修改目标 PLC IP。");

            lock (StackLock)
            {
                if (!_stackStarted)
                {
                    if (!EipStartExt(hostNicIp, 0))
                        throw new InvalidOperationException($"开启 EIP 协议栈失败（网卡 {hostNicIp}）。请检查本机 44818 端口是否被 CIPCore 或其他软件占用。");
                    _stackStarted = true;
                    _claimedHostIp = hostNicIp;
                }
                else if (!string.Equals(_claimedHostIp, hostNicIp, StringComparison.OrdinalIgnoreCase))
                {
                    if (_activeConnectionCount > 0)
                        throw new InvalidOperationException($"当前已有其他窗口在网卡 {_claimedHostIp} 上保持 EIP 连接，切换网卡前请先断开它们。");
                    EipStop();
                    _stackStarted = false;
                    if (!EipStartExt(hostNicIp, 0))
                        throw new InvalidOperationException($"切换网卡 {hostNicIp} 重启 EIP 协议栈失败。");
                    _stackStarted = true;
                    _claimedHostIp = hostNicIp;
                }

                var err = EipOpenConnection(plcIp, out int instanceId);
                if (err != EipErrorNo.Success || instanceId <= 0)
                {
                    if (_activeConnectionCount == 0 && _stackStarted)
                    {
                        try { EipStop(); } catch { }
                        _stackStarted = false;
                        _claimedHostIp = string.Empty;
                    }
                    throw new InvalidOperationException($"创建 Class 3 连接失败: {InovanceEipValueCodec.DescribeError(err)}");
                }

                _activeConnectionCount++;
                return instanceId;
            }
        }

        public static void CloseSession(int instanceId)
        {
            if (instanceId <= 0) return;
            lock (StackLock)
            {
                if (!_nativeLoaded) return;
                try { EipCloseConnection(instanceId); } catch { }
                if (_activeConnectionCount > 0) _activeConnectionCount--;
                if (_activeConnectionCount == 0 && _stackStarted)
                {
                    try { EipStop(); } catch { }
                    _stackStarted = false;
                    _claimedHostIp = string.Empty;
                }
            }
        }

        public static EipConnectionState GetConnectionState(int instanceId)
        {
            if (instanceId <= 0 || !_nativeLoaded) return EipConnectionState.NonExistent;
            return EipGetConnectionState(instanceId);
        }

        public static void ClearTagCache()
        {
            if (!_nativeLoaded) return;
            ResetTagInfo();
        }

        public static EipTagReadResult ReadSingleTag(int instanceId, string tagName, int elementCount, EipAlignType align)
        {
            var list = ReadTagBatch(instanceId, new[] { (tagName, elementCount) }, align, singleMode: true);
            return list[0];
        }

        public static List<EipTagReadResult> ReadTagBatch(
            int instanceId,
            IReadOnlyList<(string TagName, int ElementCount)> tags,
            EipAlignType align,
            bool singleMode = false)
        {
            if (tags == null || tags.Count == 0) return new List<EipTagReadResult>();
            int count = tags.Count;
            var reqs = new NativeTagReadDataBase[count];
            var rets = new NativeTagRetValue[count];
            var namePtrs = new IntPtr[count];

            try
            {
                for (int i = 0; i < count; i++)
                {
                    namePtrs[i] = AllocUtf8Z(tags[i].TagName);
                    reqs[i] = new NativeTagReadDataBase
                    {
                        pName = namePtrs[i],
                        iElementCount = Math.Max(1, tags[i].ElementCount)
                    };
                }

                EipErrorNo err;
                if (singleMode && count == 1)
                {
                    err = align == EipAlignType.Default
                        ? EipReadTagExt2(instanceId, reqs, rets)
                        : EipReadTagWithAlignment(instanceId, align, reqs, rets);
                }
                else
                {
                    err = align == EipAlignType.Default
                        ? EipReadTagListExt(instanceId, (uint)count, reqs, rets, true)
                        : EipReadTagListWithAlignment(instanceId, (uint)count, align, reqs, rets);
                }

                if (err != EipErrorNo.Success)
                    throw new InvalidOperationException(InovanceEipValueCodec.DescribeError(err));

                var results = new List<EipTagReadResult>(count);
                for (int i = 0; i < count; i++)
                {
                    int len = Math.Max(0, rets[i].iDataLength);
                    var bytes = new byte[len];
                    if (len > 0 && rets[i].pData != IntPtr.Zero)
                    {
                        Marshal.Copy(rets[i].pData, bytes, 0, len);
                    }
                    results.Add(new EipTagReadResult
                    {
                        TagName = tags[i].TagName,
                        DataType = rets[i].eType,
                        RawBytes = bytes,
                        DisplayValue = InovanceEipValueCodec.FormatDecodedValue(rets[i].eType, bytes),
                        HexValue = HexUtility.ToHexString(bytes)
                    });
                }

                try { DeleteTagListStru(rets, count); } catch { }
                return results;
            }
            finally
            {
                for (int i = 0; i < namePtrs.Length; i++)
                {
                    if (namePtrs[i] != IntPtr.Zero) Marshal.FreeHGlobal(namePtrs[i]);
                }
            }
        }

        public static void WriteSingleTag(int instanceId, string tagName, byte[] data, int elementCount, EipTagType hintType, EipAlignType align)
        {
            if (data == null || data.Length == 0)
                throw new ArgumentException("写入数据不能为空。");

            IntPtr namePtr = IntPtr.Zero;
            IntPtr dataPtr = IntPtr.Zero;
            try
            {
                namePtr = AllocUtf8Z(tagName);
                dataPtr = Marshal.AllocHGlobal(data.Length);
                Marshal.Copy(data, 0, dataPtr, data.Length);

                var req = new[]
                {
                    new NativeTagWriteDataBase
                    {
                        pName = namePtr,
                        pData = dataPtr,
                        eType = hintType,
                        iDataLength = data.Length,
                        iElementCount = Math.Max(1, elementCount)
                    }
                };

                var err = align == EipAlignType.Default
                    ? EipWriteTagExt2(instanceId, req)
                    : EipWriteTagWithAlignment(instanceId, align, req);

                if (err != EipErrorNo.Success)
                    throw new InvalidOperationException(InovanceEipValueCodec.DescribeError(err));
            }
            finally
            {
                if (namePtr != IntPtr.Zero) Marshal.FreeHGlobal(namePtr);
                if (dataPtr != IntPtr.Zero) Marshal.FreeHGlobal(dataPtr);
            }
        }

        private static IntPtr AllocUtf8Z(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text ?? string.Empty);
            if (bytes.Length > 255) throw new ArgumentException("标签名 UTF-8 长度超过 255 字节。");
            var ptr = Marshal.AllocHGlobal(bytes.Length + 1);
            Marshal.Copy(bytes, 0, ptr, bytes.Length);
            Marshal.WriteByte(ptr, bytes.Length, 0);
            return ptr;
        }
    }
}
