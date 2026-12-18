using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Soon502.Harness.Abstractions;

namespace Soon502.Plugin.IpScannerPro.Engine
{
    public static class PcapNative
    {
        [DllImport("wpcap.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr pcap_open_live(string device, int snaplen, int promisc, int to_ms, byte[] errbuf);

        [DllImport("wpcap.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern void pcap_close(IntPtr handle);

        [DllImport("wpcap.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int pcap_sendpacket(IntPtr handle, byte[] buf, int size);

        [DllImport("wpcap.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int pcap_setnonblock(IntPtr handle, int nonblock, byte[] errbuf);

        [DllImport("wpcap.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int pcap_next_ex(IntPtr handle, out IntPtr header, out IntPtr data);

        [DllImport("wpcap.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr pcap_geterr(IntPtr handle);

        [StructLayout(LayoutKind.Sequential)]
        private struct PcapHeader
        {
            public int tv_sec;
            public int tv_usec;
            public uint caplen;
            public uint len;
        }

        public static string GetDeviceName(NicInfo nic)
        {
            if (nic == null) return null;
            string id = nic.Id ?? string.Empty;
            if (id.StartsWith("\\Device\\NPF_", StringComparison.OrdinalIgnoreCase)) return id;
            if (id.StartsWith("{", StringComparison.Ordinal)) return "\\Device\\NPF_" + id;
            return id;
        }

        public static IntPtr Open(string deviceName)
        {
            if (string.IsNullOrWhiteSpace(deviceName)) return IntPtr.Zero;
            try
            {
                var errbuf = new byte[256];
                IntPtr handle = pcap_open_live(deviceName, 65535, 1, 50, errbuf);
                if (handle == IntPtr.Zero) return IntPtr.Zero;
                pcap_setnonblock(handle, 1, errbuf);
                return handle;
            }
            catch
            {
                return IntPtr.Zero;
            }
        }

        public static void Close(IntPtr handle)
        {
            if (handle == IntPtr.Zero) return;
            try { pcap_close(handle); } catch { }
        }

        public static bool TryRead(IntPtr handle, out byte[] packet)
        {
            packet = null;
            if (handle == IntPtr.Zero) return false;
            try
            {
                int rc = pcap_next_ex(handle, out IntPtr hdrPtr, out IntPtr dataPtr);
                if (rc != 1 || hdrPtr == IntPtr.Zero || dataPtr == IntPtr.Zero) return false;
                var hdr = Marshal.PtrToStructure<PcapHeader>(hdrPtr);
                if (hdr.caplen == 0 || hdr.caplen > 65535) return false;
                packet = new byte[hdr.caplen];
                Marshal.Copy(dataPtr, packet, 0, (int)hdr.caplen);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool Send(IntPtr handle, byte[] packet)
        {
            if (handle == IntPtr.Zero || packet == null || packet.Length == 0) return false;
            try { return pcap_sendpacket(handle, packet, packet.Length) == 0; }
            catch { return false; }
        }

        public static bool IsAvailable()
        {
            try
            {
                var errbuf = new byte[256];
                IntPtr h = pcap_open_live("__probe__", 64, 0, 1, errbuf);
                if (h != IntPtr.Zero) pcap_close(h);
                return true;
            }
            catch (DllNotFoundException) { return false; }
            catch (EntryPointNotFoundException) { return false; }
            catch { return true; }
        }
    }

    public sealed class RawArpScanner : IDisposable
    {
        private readonly string _deviceName;
        private readonly byte[] _localMac;
        private readonly IPAddress _localIp;
        private IntPtr _handle;
        private CancellationTokenSource _cts;
        private Task _receiveTask;
        private volatile bool _disposed;

        public RawArpScanner(string deviceName, string localMac, IPAddress localIp)
        {
            _deviceName = deviceName;
            _localMac = ParseMac(localMac);
            _localIp = localIp ?? IPAddress.Any;
        }

        public static bool IsSupported => PcapNative.IsAvailable();

        public bool Open()
        {
            _handle = PcapNative.Open(_deviceName);
            return _handle != IntPtr.Zero;
        }

        public void StartReceive(Action<string, string, int, DiscoverySource> onObserved)
        {
            if (_handle == IntPtr.Zero) return;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _receiveTask = Task.Run(() =>
            {
                var lastNotify = Stopwatch.StartNew();
                while (!ct.IsCancellationRequested && !_disposed)
                {
                    if (!PcapNative.TryRead(_handle, out var packet))
                    {
                        try { Thread.Sleep(2); } catch { }
                        continue;
                    }
                    if (packet == null || packet.Length < 14) continue;
                    ushort etherType = (ushort)((packet[12] << 8) | packet[13]);
                    if (etherType == 0x0806 && packet.Length >= 42)
                    {
                        ushort op = (ushort)((packet[20] << 8) | packet[21]);
                        if (op == 2 || op == 1)
                        {
                            string senderMac = string.Join(":", packet.Skip(22).Take(6).Select(b => b.ToString("X2")));
                            string senderIp = $"{packet[28]}.{packet[29]}.{packet[30]}.{packet[31]}";
                            string targetIp = $"{packet[38]}.{packet[39]}.{packet[40]}.{packet[41]}";
                            if (op == 2) onObserved?.Invoke(senderIp, senderMac, 0, DiscoverySource.ActiveArp);
                            else if (senderIp != "0.0.0.0" && senderIp == targetIp) onObserved?.Invoke(senderIp, senderMac, 0, DiscoverySource.PassiveArp);
                        }
                    }
                    else if (etherType == 0x0800 && packet.Length >= 34)
                    {
                        int ihl = (packet[14] & 0x0F) * 4;
                        if (ihl >= 20 && packet.Length >= 14 + ihl)
                        {
                            int ttl = packet[14 + 8];
                            string srcIp = $"{packet[26]}.{packet[27]}.{packet[28]}.{packet[29]}";
                            string srcMac = string.Join(":", packet.Skip(6).Take(6).Select(b => b.ToString("X2")));
                            if (ttl > 0 && !string.IsNullOrEmpty(srcIp) && srcIp != "0.0.0.0")
                                onObserved?.Invoke(srcIp, srcMac, ttl, DiscoverySource.PassiveArp);
                        }
                    }
                }
            }, ct);
        }

        public async Task ScanAsync(IEnumerable<uint> targets, Action<string, string, int, DiscoverySource> onObserved, int ratePerSecond, Action<long> progress, CancellationToken ct)
        {
            if (_handle == IntPtr.Zero) return;
            byte[] packet = BuildArpRequest(_localMac, _localIp, "0.0.0.0");
            var sw = Stopwatch.StartNew();
            long totalSent = 0;
            int chunk = 0;
            int chunkSize = ratePerSecond >= 20000 ? 500 : 100;
            foreach (uint ip in targets)
            {
                if (ct.IsCancellationRequested) break;
                packet[38] = (byte)((ip >> 24) & 0xFF);
                packet[39] = (byte)((ip >> 16) & 0xFF);
                packet[40] = (byte)((ip >> 8) & 0xFF);
                packet[41] = (byte)(ip & 0xFF);
                PcapNative.Send(_handle, packet);
                totalSent++;
                chunk++;
                if (chunk >= chunkSize)
                {
                    chunk = 0;
                    double targetMs = totalSent * 1000.0 / Math.Max(100, ratePerSecond);
                    while (!ct.IsCancellationRequested)
                    {
                        double remain = targetMs - sw.Elapsed.TotalMilliseconds;
                        if (remain <= 0.5) break;
                        if (remain > 3) Thread.Sleep(1);
                        else Thread.SpinWait(40);
                    }
                    progress?.Invoke(totalSent);
                    if ((totalSent & 0x1FFF) == 0) await Task.Yield();
                }
            }
            progress?.Invoke(totalSent);
        }

        public static byte[] BuildArpRequest(byte[] localMac, IPAddress localIp, string targetIp)
        {
            var packet = new byte[42];
            for (int i = 0; i < 6; i++) packet[i] = 0xFF;
            for (int i = 0; i < 6; i++) packet[6 + i] = localMac[i];
            packet[12] = 0x08;
            packet[13] = 0x06;
            packet[14] = 0x00;
            packet[15] = 0x01;
            packet[16] = 0x08;
            packet[17] = 0x00;
            packet[18] = 6;
            packet[19] = 4;
            packet[20] = 0x00;
            packet[21] = 0x01;
            for (int i = 0; i < 6; i++) packet[22 + i] = localMac[i];
            var lip = (localIp ?? IPAddress.Any).GetAddressBytes();
            for (int i = 0; i < 4; i++) packet[28 + i] = lip[i];
            for (int i = 0; i < 6; i++) packet[32 + i] = 0;
            if (IPAddress.TryParse(targetIp, out var tip))
            {
                var b = tip.GetAddressBytes();
                for (int i = 0; i < 4; i++) packet[38 + i] = b[i];
            }
            return packet;
        }

        public static bool TryParseArpReply(byte[] packet, out string ip, out string mac)
        {
            ip = null;
            mac = null;
            if (packet == null || packet.Length < 42) return false;
            if (packet[12] != 0x08 || packet[13] != 0x06) return false;
            ushort op = (ushort)((packet[20] << 8) | packet[21]);
            if (op != 2) return false;
            mac = string.Join(":", packet.Skip(22).Take(6).Select(b => b.ToString("X2")));
            ip = $"{packet[28]}.{packet[29]}.{packet[30]}.{packet[31]}";
            return true;
        }

        private static byte[] ParseMac(string mac)
        {
            var result = new byte[6];
            if (string.IsNullOrWhiteSpace(mac)) return result;
            var parts = mac.Replace('-', ':').Split(':');
            if (parts.Length != 6) return result;
            for (int i = 0; i < 6; i++)
            {
                if (byte.TryParse(parts[i], System.Globalization.NumberStyles.HexNumber, null, out byte b)) result[i] = b;
            }
            return result;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _cts?.Cancel(); } catch { }
            try { _receiveTask?.Wait(400); } catch { }
            PcapNative.Close(_handle);
            _handle = IntPtr.Zero;
            try { _cts?.Dispose(); } catch { }
        }
    }
}
