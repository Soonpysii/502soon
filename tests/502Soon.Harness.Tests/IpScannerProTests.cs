using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Soon502.Plugin.IpScannerPro;
using Soon502.Plugin.IpScannerPro.Engine;
using Xunit;

namespace Soon502.Harness.Tests
{
    public sealed class IpScannerProTests
    {
        [Fact]
        public void RangePlanner_QuickFullCustom_AreStreamedAndCounted()
        {
            var quick = ScanRangePlanner.Create(ScanMode.Quick, null);
            Assert.Equal(65536, quick.TotalCount);
            Assert.Equal(65536, quick.Enumerate().Count());

            var full = ScanRangePlanner.Create(ScanMode.Full, null);
            Assert.Equal(17891328, full.TotalCount);
            Assert.Equal(10UL, (ulong)full.Enumerate().Take(10).Count());

            var custom = ScanRangePlanner.Create(ScanMode.Custom, "192.168.1.1-10");
            Assert.Equal(10, custom.TotalCount);
            var list = custom.Enumerate().ToList();
            Assert.Equal("192.168.1.1", IpMath.ToIpString(list.First()));
            Assert.Equal("192.168.1.10", IpMath.ToIpString(list.Last()));

            Assert.Equal(8, ScanRangePlanner.EnumerateCidr("192.168.1.0/29").Count());
            Assert.Equal(0, ScanRangePlanner.Create(ScanMode.Custom, "bad-range").TotalCount);
        }

        [Fact]
        public void DeviceStore_MergesSameIpAndDetectsConflict()
        {
            var store = new DeviceStore();
            store.Observe(new DeviceObservation { Ip = "192.168.1.10", Mac = "00:0E:8C:11:22:33", Source = DiscoverySource.ActiveArp, HostName = "plc-a" });
            store.Observe(new DeviceObservation { Ip = "192.168.1.10", Mac = "00-0E-8C-11-22-33", Source = DiscoverySource.ActiveArp });
            Assert.Equal(1, store.Count);
            Assert.Equal(0, store.ConflictCount);
            var one = store.Snapshot().Single();
            Assert.False(one.IsConflict);
            Assert.Contains("PLC", DeviceRoleClassifier.GuessRole("192.168.1.10", "Siemens", "plc-a", null, new[] { "102(S7)" }));
            Assert.Contains("Windows", DeviceRoleClassifier.GuessOsFromTtl(128));
            Assert.Contains("Siemens", one.Vendor);

            store.Observe(new DeviceObservation { Ip = "192.168.1.10", Mac = "00:11:22:33:44:55", Source = DiscoverySource.PassiveArp });
            Assert.Equal(1, store.ConflictCount);
            var conflict = store.Snapshot().Single();
            Assert.True(conflict.IsConflict);
            Assert.Contains("00:0E:8C:11:22:33", conflict.Mac);
            Assert.Contains("00:11:22:33:44:55", conflict.Mac);
            Assert.Contains("主动ARP", conflict.SourceText);
            Assert.Contains("被动ARP", conflict.SourceText);
        }

        [Fact]
        public void EipParser_ParsesListIdentitySample()
        {
            string product = "KV-8000 PLC";
            int itemLen = 2 + 16 + 2 + 2 + 2 + 2 + 2 + 4 + 1 + product.Length + 1;
            var buffer = new byte[26 + 4 + itemLen];
            EipParser.WriteUInt16LE(buffer, 0, EipParser.CmdListIdentity);
            EipParser.WriteUInt16LE(buffer, 24, 1);
            EipParser.WriteUInt16LE(buffer, 26, 0x000C);
            EipParser.WriteUInt16LE(buffer, 28, (ushort)itemLen);
            int p = 30;
            buffer[p] = 1; p += 2;
            buffer[p + 2] = 0xAF; buffer[p + 3] = 0x12;
            buffer[p + 4] = 192; buffer[p + 5] = 168; buffer[p + 6] = 204; buffer[p + 7] = 55;
            p += 16;
            EipParser.WriteUInt16LE(buffer, p, 367); p += 2;
            EipParser.WriteUInt16LE(buffer, p, 14); p += 2;
            EipParser.WriteUInt16LE(buffer, p, 100); p += 2;
            buffer[p++] = 2;
            buffer[p++] = 5;
            EipParser.WriteUInt16LE(buffer, p, 0); p += 2;
            EipParser.WriteUInt32LE(buffer, p, 0x12345678u); p += 4;
            buffer[p++] = (byte)product.Length;
            System.Text.Encoding.ASCII.GetBytes(product).CopyTo(buffer, p);
            var parsed = EipParser.ParseListIdentity(buffer);
            Assert.NotNull(parsed);
            Assert.Equal("192.168.204.55", parsed.IpAddress);
            Assert.Equal((ushort)367, parsed.VendorId);
            Assert.Contains("Keyence", parsed.VendorName);
            Assert.Equal("KV-8000 PLC", parsed.ProductName);
            Assert.Equal("2.005", parsed.RevisionText);
            Assert.Equal("0x12345678", "0x" + parsed.SerialNumber.ToString("X8"));
        }

        [Fact]
        public void MdnsParser_ExtractsHostNameAndIpv4()
        {
            var msg = new List<byte>
            {
                0, 0, 0x84, 0, 0, 1, 0, 1, 0, 0, 0, 0,
                1, (byte)'x', 5, (byte)'l', (byte)'o', (byte)'c', (byte)'a', (byte)'l', 0, 0, 12, 0, 1,
                0xC0, 0x0C, 0, 1, 0, 1, 0, 0, 0, 120, 0, 4, 192, 168, 1, 50
            };
            Assert.True(MdnsParser.TryParseARecord(msg.ToArray(), msg.Count, out string name, out string ip));
            Assert.Equal("x", name);
            Assert.Equal("192.168.1.50", ip);
        }

        [Fact]
        public void ArpPacket_ConstructsAndParsesReply()
        {
            var localMac = new byte[] { 0x00, 0x11, 0x22, 0x33, 0x44, 0x55 };
            var req = RawArpScanner.BuildArpRequest(localMac, System.Net.IPAddress.Parse("192.168.1.10"), "192.168.1.50");
            Assert.Equal(42, req.Length);
            Assert.Equal(0x08, req[12]);
            Assert.Equal(0x06, req[13]);
            Assert.Equal(0x01, req[21]);
            Assert.Equal(192, req[38]);
            Assert.Equal(50, req[41]);

            var reply = (byte[])req.Clone();
            reply[20] = 0x00; reply[21] = 0x02;
            Array.Copy(new byte[] { 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF }, 0, reply, 22, 6);
            reply[28] = 192; reply[29] = 168; reply[30] = 1; reply[31] = 50;
            Assert.True(RawArpScanner.TryParseArpReply(reply, out string ip, out string mac));
            Assert.Equal("192.168.1.50", ip);
            Assert.Equal("AA:BB:CC:DD:EE:FF", mac);
        }

        [Fact]
        public void CsvExporter_WritesUtf8BomAndConflictFields()
        {
            var rows = new List<DeviceRow>
            {
                new DeviceRow
                {
                    Ip = "10.0.0.5", StatusText = "冲突", IsConflict = true, ConflictText = "AA\nBB",
                    Mac = "AA:BB:CC:DD:EE:FF / 11:22:33:44:55:66", Vendor = "Siemens", DeviceRole = "PLC / 控制器",
                    HostName = "plc-5", OpenPorts = "102(S7)", EipProduct = "S7-1200", LatencyText = "-", SourceText = "主动ARP",
                    FirstSeenText = "10:00:00", LastSeenText = "10:00:01"
                }
            };
            string path = Path.Combine(Path.GetTempPath(), "ipscannerpro-" + Guid.NewGuid().ToString("N") + ".csv");
            try
            {
                CsvExporter.Export(path, rows);
                var bytes = File.ReadAllBytes(path);
                Assert.True(bytes.Length > 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
                string text = File.ReadAllText(path);
                Assert.Contains("IP,状态,冲突", text);
                Assert.Contains("\"plc-5\"", text);
                Assert.Contains("\"PLC / 控制器\"", text);
            }
            finally
            {
                try { File.Delete(path); } catch { }
            }
        }
    }
}
