using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Sy.Communication.ModBus;
using Soon502.Harness.Abstractions;
using Soon502.Harness.Core.Packaging;
using Soon502.Harness.Core.Resilience;
using Soon502.Harness.Core.Runtime;
using Soon502.Harness.Core.Services;
using Soon502.Plugin.EtherNetIp;
using Soon502.Plugin.IpScanner;
using Xunit;

namespace Soon502.Harness.Tests
{
    public sealed class HarnessAndProtocolTests
    {
        private sealed class FakePlugin : IHarnessPlugin
        {
            private readonly Action<IHarnessContext> _apply;
            public PluginMetadata Metadata { get; }
            public IReadOnlyList<string> Inject { get; }

            public FakePlugin(string id, string[] inject, Action<IHarnessContext> apply, string apiVersion = "1.0", string minHost = "1.0.0")
            {
                Metadata = new PluginMetadata { Id = id, Name = id, ContractApiVersion = apiVersion, MinHostVersion = minHost };
                Inject = inject ?? Array.Empty<string>();
                _apply = apply;
            }

            public void Apply(IHarnessContext ctx) => _apply?.Invoke(ctx);
        }

        [Fact]
        public void AbiFreeze_AbstractionsLockedTo1_0_0_0_WithZeroThirdPartyDeps()
        {
            var asm = typeof(IHarnessPlugin).Assembly;
            Assert.Equal(new Version(1, 0, 0, 0), asm.GetName().Version);

            var refs = asm.GetReferencedAssemblies().Select(r => r.Name).ToList();
            Assert.DoesNotContain("Newtonsoft.Json", refs);
            Assert.All(refs, r => Assert.True(
                r.Equals("mscorlib", StringComparison.OrdinalIgnoreCase) ||
                r.StartsWith("System", StringComparison.OrdinalIgnoreCase),
                $"Unexpected third-party dependency in Abstractions: {r}"));
        }

        [Fact]
        public void CordisKernel_ReactiveSpatialDependency_CascadeUnwind_AndLifoFaultIsolatedEffects()
        {
            using (var runtime = new HarnessRuntime(new Version(1, 2, 0), new Version(1, 0)))
            {
                var log = new List<string>();

                var consumer = new FakePlugin("consumer", new[] { "svc.alpha" }, ctx =>
                {
                    var val = ctx.Get<string>("svc.alpha");
                    log.Add("consumer-activated:" + val);
                    ctx.Effect(() => log.Add("consumer-cleanup-1"), "c1");
                    ctx.Effect(() => throw new InvalidOperationException("simulated hardware handle error"), "c2-fault");
                    ctx.Effect(() => log.Add("consumer-cleanup-3"), "c3");
                });
                runtime.RegisterPlugin(consumer);
                Assert.Equal(PluginLifecycleState.WaitingDependencies, runtime.GetPluginInfo("consumer").State);

                var provider = new FakePlugin("provider", Array.Empty<string>(), ctx =>
                {
                    ctx.Provide("svc.alpha", "READY");
                    ctx.Effect(() => log.Add("provider-cleanup"), "p1");
                });
                runtime.RegisterPlugin(provider);
                Assert.Equal(PluginLifecycleState.Active, runtime.GetPluginInfo("provider").State);
                Assert.Equal(PluginLifecycleState.Active, runtime.GetPluginInfo("consumer").State);
                Assert.Contains("consumer-activated:READY", log);

                runtime.SetPluginEnabled("provider", false);
                Assert.Equal(PluginLifecycleState.Disabled, runtime.GetPluginInfo("provider").State);
                Assert.Equal(PluginLifecycleState.WaitingDependencies, runtime.GetPluginInfo("consumer").State);

                int idx3 = log.IndexOf("consumer-cleanup-3");
                int idx1 = log.IndexOf("consumer-cleanup-1");
                int idxP = log.IndexOf("provider-cleanup");
                Assert.True(idx3 >= 0 && idx1 > idx3 && idxP > idx1, $"Expected LIFO cascade order, got: {string.Join(" -> ", log)}");
            }
        }

        [Fact]
        public void FaultIsolation_ThrowingPluginDoesNotAffectHostOrHealthySiblings()
        {
            using (var runtime = new HarnessRuntime())
            {
                bool healthyRan = false;
                runtime.RegisterPlugin(new FakePlugin("bad.plugin", Array.Empty<string>(), ctx =>
                {
                    ctx.Effect(() => {   });
                    throw new InvalidOperationException("hardware init crash");
                }));

                runtime.RegisterPlugin(new FakePlugin("good.plugin", Array.Empty<string>(), ctx =>
                {
                    healthyRan = true;
                }));

                Assert.Equal(PluginLifecycleState.Faulted, runtime.GetPluginInfo("bad.plugin").State);
                Assert.Equal(PluginLifecycleState.Active, runtime.GetPluginInfo("good.plugin").State);
                Assert.True(healthyRan);
            }
        }

        [Fact]
        public void AbiNegotiation_OlderMinorPluginCompatible_BreakingMajorRejectedGracefully()
        {
            using (var runtime = new HarnessRuntime(new Version(1, 5, 0), new Version(1, 0)))
            {
                runtime.RegisterPlugin(new FakePlugin("old.v1.plugin", Array.Empty<string>(), _ => { }, apiVersion: "1.0", minHost: "1.0.0"));
                runtime.RegisterPlugin(new FakePlugin("future.v2.plugin", Array.Empty<string>(), _ => { }, apiVersion: "2.0", minHost: "1.0.0"));

                Assert.Equal(PluginLifecycleState.Active, runtime.GetPluginInfo("old.v1.plugin").State);
                Assert.Equal(PluginLifecycleState.Incompatible, runtime.GetPluginInfo("future.v2.plugin").State);
            }
        }

        [Fact]
        public void ResiliencePrimitives_RingBufferBounded_AndCircuitBreakerEscalates()
        {
            var ring = new BoundedRingBuffer<int>(100);
            for (int i = 0; i < 50000; i++) ring.Add(i);
            Assert.Equal(100, ring.Count);
            Assert.Equal(49900, ring.DroppedCount);
            Assert.Equal(49999, ring.Snapshot().Last());

            var guard = new ChannelResilienceGuard(degradeThreshold: 2, circuitBreakThreshold: 4, baseDelayMs: 500, maxDelayMs: 4000);
            guard.MarkConnected();
            Assert.False(guard.RecordFailure("timeout 1"));
            Assert.False(guard.RecordFailure("timeout 2"));
            Assert.Equal(ResilienceState.Degraded, guard.State);
            Assert.False(guard.RecordFailure("timeout 3"));
            Assert.True(guard.RecordFailure("timeout 4"));
            Assert.Equal(ResilienceState.CircuitOpen, guard.State);

            var d1 = guard.BeginReconnectAttempt();
            var d2 = guard.BeginReconnectAttempt();
            Assert.True(d2 >= d1 || d2.TotalMilliseconds >= 800);
            guard.MarkConnected();
            Assert.Equal(0, guard.ConsecutiveFailures);
        }

        [Fact]
        public void RegistryDependencyResolver_CascadesPlcCoreBeforeSiemens()
        {
            var index = new RegistryIndex
            {
                Plugins = new List<RegistryPluginEntry>
                {
                    new RegistryPluginEntry { Id = "502soon.plugin.plc-core", Version = "1.0.0" },
                    new RegistryPluginEntry
                    {
                        Id = "502soon.plugin.plc.siemens",
                        Version = "1.0.0",
                        Dependencies = new List<string> { "502soon.plugin.plc-core" }
                    }
                }
            };

            var order = PluginManagerService.ResolveDependencyOrder(index, "502soon.plugin.plc.siemens");
            Assert.Equal(2, order.Count);
            Assert.Equal("502soon.plugin.plc-core", order[0].Id);
            Assert.Equal("502soon.plugin.plc.siemens", order[1].Id);
        }

        [Fact]
        public void IpScanner_ParsesRangesCidr_AndRecognizesIndustrialOui()
        {
            var range = IpRangeParser.Parse("192.168.10.1-10");
            Assert.Equal(10, range.Count);
            Assert.Equal("192.168.10.1", range.First().ToString());
            Assert.Equal("192.168.10.10", range.Last().ToString());

            var cidr = IpRangeParser.Parse("10.0.0.0/29");
            Assert.Equal(6, cidr.Count);

            Assert.Contains("Siemens", IndustrialOuiDatabase.LookupVendor("00:0E:8C:11:22:33"));
            Assert.Contains("Rockwell", IndustrialOuiDatabase.LookupVendor("00:1D:9C:AA:BB:CC"));
        }

        [Fact]
        public void EtherNetIpCodec_BuildsAndParsesListIdentity_AndCipIpSetRequest()
        {
            var req = EtherNetIpCodec.BuildListIdentityRequest();
            Assert.Equal(24, req.Length);
            Assert.Equal(0x63, req[0]);
            Assert.Equal(0x00, req[1]);

            var productBytes = Encoding.ASCII.GetBytes("KV-8000 PLC");
            int itemLen = 2 + 16 + 2 + 2 + 2 + 2 + 2 + 4 + 1 + productBytes.Length + 1;
            var resp = new byte[26 + 4 + itemLen];
            resp[0] = 0x63; resp[1] = 0x00;
            resp[24] = 0x01; resp[25] = 0x00;
            resp[26] = 0x0C; resp[27] = 0x00;
            resp[28] = (byte)(itemLen & 0xFF); resp[29] = (byte)(itemLen >> 8);

            int p = 30;
            resp[p] = 1; p += 2;
            resp[p + 2] = 0xAF; resp[p + 3] = 0x12;
            resp[p + 4] = 192; resp[p + 5] = 168; resp[p + 6] = 204; resp[p + 7] = 55;
            p += 16;
            resp[p] = 0x6F; resp[p + 1] = 0x01; p += 2;
            resp[p] = 0x0E; resp[p + 1] = 0x00; p += 2;
            resp[p] = 100; resp[p + 1] = 0; p += 2;
            resp[p++] = 2; resp[p++] = 5;
            resp[p] = 0x60; resp[p + 1] = 0x00; p += 2;
            resp[p] = 0x78; resp[p + 1] = 0x56; resp[p + 2] = 0x34; resp[p + 3] = 0x12; p += 4;
            resp[p++] = (byte)productBytes.Length;
            Buffer.BlockCopy(productBytes, 0, resp, p, productBytes.Length);

            var parsed = EtherNetIpCodec.ParseListIdentityResponse(resp);
            Assert.NotNull(parsed);
            Assert.Equal("192.168.204.55", parsed.IpAddress);
            Assert.Equal(44818, parsed.Port);
            Assert.Equal((ushort)367, parsed.VendorId);
            Assert.Contains("Keyence", parsed.VendorName);
            Assert.Equal("KV-8000 PLC", parsed.ProductName);
            Assert.Equal("2.005", parsed.RevisionText);
            Assert.Equal("0x12345678", parsed.SerialHex);

            var cipSet = EtherNetIpCodec.BuildSetTcpIpConfigurationRequest(0xAABBCCDD, IPAddress.Parse("192.168.1.50"), IPAddress.Parse("255.255.255.0"), IPAddress.Parse("192.168.1.1"));
            Assert.Equal(0x6F, cipSet[0]);
            Assert.True(cipSet.Length > 50);
        }

        [Fact]
        public void ModbusLoopback_SyServerAndClientReadWrite_SucceedsOnNet48()
        {
            int testPort = 15502;
            using (var server = new ModbusTcpServer { Station = 1 })
            {
                server.ServerStart(testPort);
                server.Write("10", (short)4321);
                server.Write("20", 3.1415f);
                server.Write("5", true);

                using (var client = new ModbusTcpNet("127.0.0.1", testPort, 1))
                {
                    Assert.True(client.ConnectServer().IsSuccess);
                    var rInt = client.ReadInt16("10");
                    Assert.True(rInt.IsSuccess);
                    Assert.Equal((short)4321, rInt.Content);

                    var rFloat = client.ReadFloat("20");
                    Assert.True(rFloat.IsSuccess);
                    Assert.InRange(rFloat.Content, 3.14f, 3.15f);

                    var rCoil = client.ReadBool("5");
                    Assert.True(rCoil.IsSuccess);
                    Assert.True(rCoil.Content);

                    Assert.True(client.Write("10", (short)9876).IsSuccess);
                    Assert.Equal((short)9876, server.ReadInt16("10").Content);
                    client.ConnectClose();
                }

                server.ServerClose();
            }
        }

        private sealed class DummyWorkbench : IWorkbenchService
        {
            public List<IWindowDescriptor> Windows { get; } = new List<IWindowDescriptor>();
            public List<ContextActionContribution> Actions { get; } = new List<ContextActionContribution>();
            public WorkspaceLayoutMode LayoutMode => WorkspaceLayoutMode.Tabs;
            public event Action<WorkspaceLayoutMode> LayoutModeChanged;

            public IDisposable RegisterWindow(IWindowDescriptor d)
            {
                Windows.Add(d);
                return new ActionDisposable(() => Windows.Remove(d));
            }

            public IDisposable RegisterContextAction(ContextActionContribution a)
            {
                Actions.Add(a);
                return new ActionDisposable(() => Actions.Remove(a));
            }

            public IReadOnlyList<IWindowDescriptor> GetWindows() => Windows;
            public IReadOnlyList<ContextActionContribution> GetContextActions(string g) => Actions;
            public string OpenWindow(WindowOpenRequest r) => "dummy";
            public void CloseWindow(string id) { }
            public void SetLayoutMode(WorkspaceLayoutMode m) => LayoutModeChanged?.Invoke(m);
            public void ArrangeMdi(MdiArrangeMode m) { }
            public void Notify(string t, string m, PaneHealthStatus l = PaneHealthStatus.Idle) { }
        }

        [Fact]
        public async Task EndToEnd_WebsiteRegistry_CascadeInstallAndHotActivate_RealSpkgPackages()
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            string registryPath = null;
            for (int i = 0; i < 8 && dir != null; i++)
            {
                var candidate = Path.Combine(dir.FullName, "website", "registry.json");
                if (File.Exists(candidate)) { registryPath = candidate; break; }
                dir = dir.Parent;
            }
            Assert.False(string.IsNullOrEmpty(registryPath), "website/registry.json must exist (run scripts/pack-plugins.ps1 first).");

            var sandboxDir = Path.Combine(Path.GetTempPath(), "502soon-e2e-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(sandboxDir);
            try
            {
                var logger = new InMemoryLogService();
                var json = new NewtonsoftJsonSerializer();
                var store = new FileProfileStoreService(Path.Combine(sandboxDir, "config"), json);
                var wb = new DummyWorkbench();

                using (var runtime = new HarnessRuntime(new Version(1, 1, 0), new Version(1, 1)))
                using (var manager = new PluginManagerService(runtime, json, store, logger, sandboxDir))
                {
                    runtime.RegisterPlugin(new FakePlugin("host.stub", Array.Empty<string>(), ctx =>
                    {
                        ctx.Provide<ILogService>(ServiceKeys.Logger, logger);
                        ctx.Provide<IJsonSerializer>(ServiceKeys.Json, json);
                        ctx.Provide<IProfileStoreService>(ServiceKeys.ProfileStore, store);
                        ctx.Provide<IWorkbenchService>(ServiceKeys.Workbench, wb);
                    }));

                    manager.RegistryUrl = new Uri(registryPath).AbsoluteUri;
                    var catalog = await manager.FetchRegistryAsync();
                    Assert.True(catalog.Plugins.Count >= 11, $"Expected >=11 official plugins, got {catalog.Plugins.Count}");

                    var siemensInfo = await manager.InstallFromRegistryAsync("502soon.plugin.plc.siemens");
                    Assert.NotNull(siemensInfo);
                    Assert.Equal(PluginLifecycleState.Active, siemensInfo.State);
                    Assert.Equal(PluginLifecycleState.Active, runtime.GetPluginInfo("502soon.plugin.plc-core").State);
                    Assert.Contains(wb.Windows, w => w.TypeId == "502soon.window.plc.siemens");
                    Assert.True(File.Exists(Path.Combine(siemensInfo.InstallPath, "icon.png")), "Plugin .spkg must bundle its own icon.png");

                    manager.SetPluginEnabled("502soon.plugin.plc-core", false);
                    Assert.Equal(PluginLifecycleState.WaitingDependencies, runtime.GetPluginInfo("502soon.plugin.plc.siemens").State);
                    Assert.DoesNotContain(wb.Windows, w => w.TypeId == "502soon.window.plc.siemens");

                    manager.SetPluginEnabled("502soon.plugin.plc-core", true);
                    Assert.Equal(PluginLifecycleState.Active, runtime.GetPluginInfo("502soon.plugin.plc.siemens").State);
                    Assert.Contains(wb.Windows, w => w.TypeId == "502soon.window.plc.siemens");
                }
            }
            finally
            {
                try { Directory.Delete(sandboxDir, true); } catch { }
            }
        }

        [Fact]
        public async Task TagBus_DecoupledReadWrite_AndPerSubscriberFaultIsolation()
        {
            var logger = new InMemoryLogService();
            var bus = new InMemoryTagBusService(logger);

            object writtenVal = null;
            using (bus.RegisterWriteHandler("plc-1", (tag, val, ct) =>
            {
                writtenVal = val;
                bus.PublishTag("plc-1", tag, val);
                return Task.FromResult(TagWriteResult.Ok("written"));
            }))
            {
                int healthyCount = 0;
                using (bus.Subscribe("plc-1", snap => throw new InvalidOperationException("Simulated buggy HMI widget")))
                using (bus.Subscribe("plc-1", snap => healthyCount++))
                {
                    for (int i = 0; i < 1000; i++)
                        bus.PublishTag("plc-1", "Temp", 25.5 + i, TagQuality.Good, "°C");

                    Assert.Equal(1000, healthyCount);
                    Assert.True(bus.TryReadTag("plc-1", "Temp", out var latest));
                    Assert.Equal(1024.5, latest.Value);

                    var writeRes = await bus.WriteTagAsync("plc-1", "MotorStart", true);
                    Assert.True(writeRes.Success);
                    Assert.Equal(true, writtenVal);
                    Assert.True(bus.TryReadTag("plc-1", "MotorStart", out var motorSnap));
                    Assert.Equal(true, motorSnap.Value);
                }
            }
        }

        [Fact]
        public void HarnessRuntime_StrictSemVerAbiGate_BlocksNewerMinorAbiAndAllowsBackwardsCompat()
        {
            using (var oldHost = new HarnessRuntime(new Version(1, 0, 0), new Version(1, 0)))
            {
                Assert.True(oldHost.IsCompatible("1.0", "1.0.0", out _));
                Assert.False(oldHost.IsCompatible("1.1", "1.0.0", out var abiReason));
                Assert.Contains("ABI v1.1", abiReason);
                Assert.False(oldHost.IsCompatible("1.0", "1.1.0", out var hostReason));
                Assert.Contains("1.1.0", hostReason);
                Assert.False(oldHost.IsCompatible("2.0", "1.0.0", out _));
            }

            using (var newHost = new HarnessRuntime(new Version(1, 1, 0), new Version(1, 1)))
            {
                Assert.True(newHost.IsCompatible("1.0", "1.0.0", out _));
                Assert.True(newHost.IsCompatible("1.1", "1.1.0", out _));
                Assert.False(newHost.IsCompatible("1.2", "1.1.0", out _));
            }
        }

        [Fact]
        public void PluginManager_EvaluateHostUpdate_DetectsNewerHostCleanly()
        {
            var sandbox = Path.Combine(Path.GetTempPath(), "502soon-hostupd-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(sandbox);
            try
            {
                var logger = new InMemoryLogService();
                var json = new NewtonsoftJsonSerializer();
                var store = new FileProfileStoreService(Path.Combine(sandbox, "config"), json);
                var idx = new RegistryIndex
                {
                    HostLatestVersion = "1.1.0",
                    HostContractApiVersion = "1.1",
                    HostDownloadUrl = "releases/502SoonToolbox-1.1.0-win-net48.zip",
                    HostSha256 = "abc123"
                };

                using (var oldRt = new HarnessRuntime(new Version(1, 0, 0), new Version(1, 0)))
                using (var pmOld = new PluginManagerService(oldRt, json, store, logger, sandbox))
                {
                    var upd = pmOld.EvaluateHostUpdate(idx);
                    Assert.True(upd.HasUpdate);
                    Assert.Equal("1.1.0", upd.LatestVersion);
                }

                using (var curRt = new HarnessRuntime(new Version(1, 1, 0), new Version(1, 1)))
                using (var pmCur = new PluginManagerService(curRt, json, store, logger, sandbox))
                {
                    var upd = pmCur.EvaluateHostUpdate(idx);
                    Assert.False(upd.HasUpdate);
                }
            }
            finally
            {
                try { Directory.Delete(sandbox, true); } catch { }
            }
        }

        [Fact]
        public void PluginManager_InUseGuard_BlocksUpgradeDisableUninstallWhileWindowOpen()
        {
            var sandbox = Path.Combine(Path.GetTempPath(), "502soon-inuse-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(sandbox);
            try
            {
                var logger = new InMemoryLogService();
                var json = new NewtonsoftJsonSerializer();
                var store = new FileProfileStoreService(Path.Combine(sandbox, "config"), json);

                using (var rt = new HarnessRuntime(new Version(1, 1, 3), new Version(1, 1)))
                using (var pm = new PluginManagerService(rt, json, store, logger, sandbox))
                {
                    rt.RegisterPlugin(new FakePlugin("502soon.plugin.demo", Array.Empty<string>(), ctx => { }));
                    bool windowOpen = true;
                    pm.GetOpenWindowsForPlugins = ids => windowOpen && ids.Contains("502soon.plugin.demo")
                        ? new[] { "演示窗口 #1" }
                        : Array.Empty<string>();

                    var exUpgrade = Assert.Throws<InvalidOperationException>(() => pm.EnsurePluginNotInUse("502soon.plugin.demo", "升级"));
                    Assert.Contains("演示窗口 #1", exUpgrade.Message);

                    Assert.Throws<InvalidOperationException>(() => pm.SetPluginEnabled("502soon.plugin.demo", false));
                    Assert.Throws<InvalidOperationException>(() => pm.UninstallPlugin("502soon.plugin.demo"));

                    windowOpen = false;
                    pm.EnsurePluginNotInUse("502soon.plugin.demo", "升级");
                    pm.SetPluginEnabled("502soon.plugin.demo", false);
                    Assert.Equal(PluginLifecycleState.Disabled, rt.GetPluginInfo("502soon.plugin.demo").State);
                }
            }
            finally
            {
                try { Directory.Delete(sandbox, true); } catch { }
            }
        }

        [Fact]
        public void HexUtility_TextAndHexRoundTrip_ProtectsBinaryAndInvalidInputs()
        {
            var hex = HexUtility.Utf8TextToHex("Hello 502Soon");
            Assert.Equal("48 65 6C 6C 6F 20 35 30 32 53 6F 6F 6E", hex);
            Assert.True(HexUtility.TryHexToUtf8Text(hex, out var restored, out var err));
            Assert.Equal("Hello 502Soon", restored);
            Assert.Null(err);

            var zhHex = HexUtility.Utf8TextToHex("工控工具箱");
            Assert.True(HexUtility.TryHexToUtf8Text(zhHex, out var zhRestored, out _));
            Assert.Equal("工控工具箱", zhRestored);

            Assert.False(HexUtility.TryHexToUtf8Text("01 03 00 00 00 02", out _, out var ctrlReason));
            Assert.False(string.IsNullOrEmpty(ctrlReason));

            Assert.False(HexUtility.TryHexToUtf8Text("GG ZZ", out _, out var invalidReason));
            Assert.False(string.IsNullOrEmpty(invalidReason));
        }

        [Fact]
        public async Task PluginManager_PreinstalledSpkg_OverridesLegacyBuiltinAcrossRestarts()
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            string packagesDir = null;
            for (int i = 0; i < 8 && dir != null; i++)
            {
                var candidate = Path.Combine(dir.FullName, "website", "packages");
                if (Directory.Exists(candidate)) { packagesDir = candidate; break; }
                dir = dir.Parent;
            }
            Assert.False(string.IsNullOrEmpty(packagesDir));

            var netSpkg = Directory.GetFiles(packagesDir, "502soon.plugin.network-*.spkg")
                .OrderByDescending(f => File.GetLastWriteTimeUtc(f))
                .FirstOrDefault();
            var serSpkg = Directory.GetFiles(packagesDir, "502soon.plugin.serial-*.spkg")
                .OrderByDescending(f => File.GetLastWriteTimeUtc(f))
                .FirstOrDefault();
            Assert.NotNull(netSpkg);
            Assert.NotNull(serSpkg);

            var sandbox = Path.Combine(Path.GetTempPath(), "502soon-override-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(sandbox);
            try
            {
                var legacyDir = Path.Combine(sandbox, "builtin-plugins", "502soon.plugin.network");
                Directory.CreateDirectory(legacyDir);
                System.IO.Compression.ZipFile.ExtractToDirectory(netSpkg, legacyDir);
                var legacyManifestPath = Path.Combine(legacyDir, "manifest.json");
                var json = new NewtonsoftJsonSerializer();
                var origManifest = json.Deserialize<PluginManifest>(File.ReadAllText(legacyManifestPath, Encoding.UTF8));
                var expectedVer = origManifest.Version;
                var legacyJson = File.ReadAllText(legacyManifestPath, Encoding.UTF8).Replace($"\"{expectedVer}\"", "\"1.0.0\"");
                File.WriteAllText(legacyManifestPath, legacyJson, Encoding.UTF8);

                var logger = new InMemoryLogService();
                var store = new FileProfileStoreService(Path.Combine(sandbox, "config"), json);
                var wb = new DummyWorkbench();

                using (var rt1 = new HarnessRuntime(new Version(1, 1, 6), new Version(1, 1)))
                using (var pm1 = new PluginManagerService(rt1, json, store, logger, sandbox))
                {
                    rt1.RegisterPlugin(new FakePlugin("host.stub", Array.Empty<string>(), ctx =>
                    {
                        ctx.Provide<ILogService>(ServiceKeys.Logger, logger);
                        ctx.Provide<IJsonSerializer>(ServiceKeys.Json, json);
                        ctx.Provide<IProfileStoreService>(ServiceKeys.ProfileStore, store);
                        ctx.Provide<IWorkbenchService>(ServiceKeys.Workbench, wb);
                    }));
                    pm1.LoadAllFromDisk();
                    Assert.Equal("1.0.0", rt1.GetPluginInfo("502soon.plugin.network")?.Metadata?.Version);

                    var upgraded = await pm1.InstallFromPackageFileAsync(netSpkg);
                    Assert.Equal(expectedVer, upgraded?.Metadata?.Version);
                    Assert.True(upgraded.IsBuiltin);
                }

                using (var rt2 = new HarnessRuntime(new Version(1, 1, 6), new Version(1, 1)))
                using (var pm2 = new PluginManagerService(rt2, json, store, logger, sandbox))
                {
                    rt2.RegisterPlugin(new FakePlugin("host.stub", Array.Empty<string>(), ctx =>
                    {
                        ctx.Provide<ILogService>(ServiceKeys.Logger, logger);
                        ctx.Provide<IJsonSerializer>(ServiceKeys.Json, json);
                        ctx.Provide<IProfileStoreService>(ServiceKeys.ProfileStore, store);
                        ctx.Provide<IWorkbenchService>(ServiceKeys.Workbench, wb);
                    }));
                    pm2.LoadAllFromDisk();
                    var afterRestart = rt2.GetPluginInfo("502soon.plugin.network");
                    Assert.NotNull(afterRestart);
                    Assert.Equal(expectedVer, afterRestart.Metadata.Version);
                    Assert.True(afterRestart.IsBuiltin);
                }
            }
            finally
            {
                try { Directory.Delete(sandbox, true); } catch { }
            }
        }

        [Fact]
        public void PluginManager_CoreDefaultTools_IncludeFourProtectedDefaults()
        {
            Assert.True(PluginManagerService.IsCoreDefaultTool("502soon.plugin.serial"));
            Assert.True(PluginManagerService.IsCoreDefaultTool("502soon.plugin.network"));
            Assert.True(PluginManagerService.IsCoreDefaultTool("502soon.plugin.airdrop"));
            Assert.True(PluginManagerService.IsCoreDefaultTool("502soon.plugin.ip-scanner"));
            Assert.False(PluginManagerService.IsCoreDefaultTool("502soon.plugin.modbus-client"));
        }

        [Theory]
        [InlineData("siemens", "西门子", "S1200", 102)]
        [InlineData("melsec", "三菱", "MC Binary (Q/L/FX5U)", 6000)]
        [InlineData("omron", "欧姆龙", "FINS TCP (CJ/CS/NJ)", 9600)]
        [InlineData("inovance", "汇川", "H5U", 502)]
        [InlineData("keyence", "基恩士", "KV MC Binary", 8501)]
        [InlineData("allenbradley", "罗克韦尔", "ControlLogix / CompactLogix (CIP)", 44818)]
        public void PlcSdkExporter_CompilesRealStandaloneDll_ForEveryPlcBrand(string brandId, string brandName, string model, int port)
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            string packagesDir = null;
            for (int i = 0; i < 8 && dir != null; i++)
            {
                var candidate = Path.Combine(dir.FullName, "website", "packages");
                if (Directory.Exists(candidate)) { packagesDir = candidate; break; }
                dir = dir.Parent;
            }
            Assert.False(string.IsNullOrEmpty(packagesDir));

            var coreSpkg = Directory.GetFiles(packagesDir, "502soon.plugin.plc-core-*.spkg")
                .OrderByDescending(f => File.GetLastWriteTimeUtc(f))
                .FirstOrDefault();
            Assert.NotNull(coreSpkg);

            var sandbox = Path.Combine(Path.GetTempPath(), "502soon-sdk-" + brandId + "-" + Guid.NewGuid().ToString("N"));
            var unpackDir = Path.Combine(sandbox, "unpacked");
            var outDir = Path.Combine(sandbox, "out");
            Directory.CreateDirectory(unpackDir);
            Directory.CreateDirectory(outDir);
            try
            {
                System.IO.Compression.ZipFile.ExtractToDirectory(coreSpkg, unpackDir);
                var coreDll = Path.Combine(unpackDir, "502Soon.Plugin.PlcCore.dll");
                var contractsDll = Path.Combine(unpackDir, "deps", "502Soon.Plugin.Plc.Contracts.dll");
                var syDll = Path.Combine(unpackDir, "deps", "Sy.Communication.dll");
                Assert.True(File.Exists(coreDll));
                Assert.True(File.Exists(contractsDll));
                Assert.True(File.Exists(syDll));

                var contractsAsm = AppDomain.CurrentDomain.GetAssemblies()
                    .FirstOrDefault(a => string.Equals(a.GetName().Name, "502Soon.Plugin.Plc.Contracts", StringComparison.OrdinalIgnoreCase))
                    ?? System.Reflection.Assembly.Load(File.ReadAllBytes(contractsDll));
                ResolveEventHandler resolver = (s, e) =>
                {
                    var name = new System.Reflection.AssemblyName(e.Name).Name;
                    return string.Equals(name, "502Soon.Plugin.Plc.Contracts", StringComparison.OrdinalIgnoreCase) ? contractsAsm : null;
                };
                AppDomain.CurrentDomain.AssemblyResolve += resolver;
                try
                {
                var coreAsm = System.Reflection.Assembly.Load(File.ReadAllBytes(coreDll));
                var exporterType = coreAsm.GetType("Soon502.Plugin.PlcCore.PlcSdkExporter");
                var reqType = coreAsm.GetType("Soon502.Plugin.PlcCore.PlcSdkExportRequest");
                var cfgType = contractsAsm.GetType("Soon502.Plugin.PlcCore.PlcConnectionConfig");
                var ptType = coreAsm.GetType("Soon502.Plugin.PlcCore.PlcExportPoint");
                Assert.NotNull(exporterType);

                var suggestName = (string)exporterType.GetMethod("SuggestDefaultDllFileName").Invoke(null, new object[] { brandId, model });
                string dllFile = Path.Combine(outDir, suggestName);

                var cfg = Activator.CreateInstance(cfgType);
                cfgType.GetProperty("Model").SetValue(cfg, model);
                cfgType.GetProperty("IpAddress").SetValue(cfg, "192.166.1.70");
                cfgType.GetProperty("Port").SetValue(cfg, port);
                cfgType.GetProperty("LocalBindIp").SetValue(cfg, "192.166.1.78");
                cfgType.GetProperty("Rack").SetValue(cfg, (byte)0);
                cfgType.GetProperty("Slot").SetValue(cfg, (byte)1);
                cfgType.GetProperty("Station").SetValue(cfg, (byte)1);
                cfgType.GetProperty("ExtraParam").SetValue(cfg, "0,0");

                var ptArr = Array.CreateInstance(ptType, 3);
                var pts = new[]
                {
                    new[] { "温度设定", "DB1.10", "Float" },
                    new[] { "运行标志", "M100", "Bool" },
                    new[] { "产量计数", "D100", "Int32" }
                };
                for (int i = 0; i < pts.Length; i++)
                {
                    var p = Activator.CreateInstance(ptType);
                    ptType.GetProperty("Name").SetValue(p, pts[i][0]);
                    ptType.GetProperty("Address").SetValue(p, pts[i][1]);
                    ptType.GetProperty("DataType").SetValue(p, pts[i][2]);
                    ptArr.SetValue(p, i);
                }

                var req = Activator.CreateInstance(reqType);
                reqType.GetProperty("BrandId").SetValue(req, brandId);
                reqType.GetProperty("BrandName").SetValue(req, brandName);
                reqType.GetProperty("Config").SetValue(req, cfg);
                reqType.GetProperty("WatchPoints").SetValue(req, ptArr);
                reqType.GetProperty("OutputDllPath").SetValue(req, dllFile);
                reqType.GetProperty("SyCommunicationDllPath").SetValue(req, syDll);

                var result = exporterType.GetMethod("Export").Invoke(null, new[] { req });
                var resType = result.GetType();
                string outDll = (string)resType.GetProperty("DllPath").GetValue(result);
                string outXml = (string)resType.GetProperty("XmlDocPath").GetValue(result);
                string outSrc = (string)resType.GetProperty("SourcePath").GetValue(result);
                string outEx = (string)resType.GetProperty("ExamplePath").GetValue(result);
                string outRd = (string)resType.GetProperty("ReadmePath").GetValue(result);
                string outFolder = (string)resType.GetProperty("OutputDirectory").GetValue(result);
                string nsName = (string)resType.GetProperty("NamespaceName").GetValue(result);
                string clsName = (string)resType.GetProperty("ClassName").GetValue(result);
                int ptCount = (int)resType.GetProperty("TypedPointCount").GetValue(result);

                Assert.True(File.Exists(outDll));
                Assert.True(File.Exists(outXml));
                Assert.True(File.Exists(outSrc));
                Assert.True(File.Exists(outEx));
                Assert.True(File.Exists(outRd));
                Assert.True(File.Exists(Path.Combine(outFolder, "Sy.Communication.dll")));
                Assert.Equal(3, ptCount);

                var asm = System.Reflection.Assembly.Load(File.ReadAllBytes(outDll));
                var clientType = asm.GetType($"{nsName}.{clsName}");
                Assert.NotNull(clientType);
                Assert.Equal("192.166.1.70", clientType.GetField("DefaultIp").GetRawConstantValue());
                Assert.Equal(port, clientType.GetField("DefaultPort").GetRawConstantValue());

                var mTemp = clientType.GetMethod("Read_温度设定");
                Assert.NotNull(mTemp);
                Assert.Equal(typeof(float), mTemp.ReturnType);

                var mRun = clientType.GetMethod("Read_运行标志");
                Assert.NotNull(mRun);
                Assert.Equal(typeof(bool), mRun.ReturnType);

                var mWriteCount = clientType.GetMethod("Write_产量计数");
                Assert.NotNull(mWriteCount);
                Assert.Equal(typeof(bool), mWriteCount.ReturnType);

                using (var instance = (IDisposable)Activator.CreateInstance(clientType))
                {
                    Assert.NotNull(instance);
                }
                }
                finally
                {
                    AppDomain.CurrentDomain.AssemblyResolve -= resolver;
                }
            }
            finally
            {
                try { Directory.Delete(sandbox, true); } catch { }
            }
        }

        [Fact]
        public async Task PluginManager_HotUpgradeSharedDependencyPlugin_CascadeReloadsDependentsWithoutRestart()
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            string registryPath = null;
            string packagesDir = null;
            for (int i = 0; i < 8 && dir != null; i++)
            {
                var candidate = Path.Combine(dir.FullName, "website", "registry.json");
                if (File.Exists(candidate))
                {
                    registryPath = candidate;
                    packagesDir = Path.Combine(dir.FullName, "website", "packages");
                    break;
                }
                dir = dir.Parent;
            }
            Assert.False(string.IsNullOrEmpty(registryPath));

            var coreSpkg = Directory.GetFiles(packagesDir, "502soon.plugin.plc-core-*.spkg")
                .OrderByDescending(f => File.GetLastWriteTimeUtc(f))
                .FirstOrDefault();
            Assert.NotNull(coreSpkg);

            var sandbox = Path.Combine(Path.GetTempPath(), "502soon-cascade-hot-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(sandbox);
            try
            {
                var logger = new InMemoryLogService();
                var json = new NewtonsoftJsonSerializer();
                var store = new FileProfileStoreService(Path.Combine(sandbox, "config"), json);
                var wb = new DummyWorkbench();

                using (var rt = new HarnessRuntime(new Version(1, 1, 7), new Version(1, 1)))
                using (var pm = new PluginManagerService(rt, json, store, logger, sandbox))
                {
                    rt.RegisterPlugin(new FakePlugin("host.stub", Array.Empty<string>(), ctx =>
                    {
                        ctx.Provide<ILogService>(ServiceKeys.Logger, logger);
                        ctx.Provide<IJsonSerializer>(ServiceKeys.Json, json);
                        ctx.Provide<IProfileStoreService>(ServiceKeys.ProfileStore, store);
                        ctx.Provide<IWorkbenchService>(ServiceKeys.Workbench, wb);
                    }));

                    pm.RegistryUrl = new Uri(registryPath).AbsoluteUri;
                    var inovance = await pm.InstallFromRegistryAsync("502soon.plugin.plc.inovance");
                    Assert.Equal(PluginLifecycleState.Active, inovance.State);
                    Assert.Contains(wb.Windows, w => w.TypeId == "502soon.window.plc.inovance");

                    var bumpedSpkg = Path.Combine(sandbox, "502soon.plugin.plc-core-1.9.9.spkg");
                    var tmpDir = Path.Combine(sandbox, "bump-stage");
                    System.IO.Compression.ZipFile.ExtractToDirectory(coreSpkg, tmpDir);
                    var mPath = Path.Combine(tmpDir, "manifest.json");
                    var mObj = json.Deserialize<PluginManifest>(File.ReadAllText(mPath, Encoding.UTF8));
                    var updatedJson = File.ReadAllText(mPath, Encoding.UTF8).Replace($"\"{mObj.Version}\"", "\"1.9.9\"");
                    File.WriteAllText(mPath, updatedJson, Encoding.UTF8);
                    System.IO.Compression.ZipFile.CreateFromDirectory(tmpDir, bumpedSpkg);

                    var upgradedCore = await pm.InstallFromPackageFileAsync(bumpedSpkg);
                    Assert.Equal(PluginLifecycleState.Active, upgradedCore.State);
                    Assert.Equal("1.9.9", upgradedCore.Metadata.Version);

                    var inovanceAfter = rt.GetPluginInfo("502soon.plugin.plc.inovance");
                    Assert.NotNull(inovanceAfter);
                    Assert.Equal(PluginLifecycleState.Active, inovanceAfter.State);
                    Assert.True(string.IsNullOrEmpty(inovanceAfter.LastError));
                    Assert.Contains(wb.Windows, w => w.TypeId == "502soon.window.plc.inovance");
                }
            }
            finally
            {
                try { Directory.Delete(sandbox, true); } catch { }
            }
        }

        private sealed class DummyNicService : INetworkInterfaceService
        {
            public event Action InterfacesChanged { add { } remove { } }
            public IReadOnlyList<NicInfo> GetActiveIpv4Interfaces(bool includeLoopback = true) => Array.Empty<NicInfo>();
            public string SuggestScanRange(NicInfo nic) => "192.168.1.1-254";
            public void Refresh() { }
        }

        [Fact]
        public async Task EipIoDebugger_EdsParserClass1CodecAndSpkgInstall_Succeed()
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            string packagesDir = null;
            for (int i = 0; i < 8 && dir != null; i++)
            {
                var candidate = Path.Combine(dir.FullName, "website", "packages");
                if (Directory.Exists(candidate)) { packagesDir = candidate; break; }
                dir = dir.Parent;
            }
            Assert.False(string.IsNullOrEmpty(packagesDir));

            var spkg = Directory.GetFiles(packagesDir, "502soon.plugin.eip-io-*.spkg").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            Assert.NotNull(spkg);

            var sandbox = Path.Combine(Path.GetTempPath(), "502soon-eipio-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(sandbox);
            try
            {
                var logger = new InMemoryLogService();
                var json = new NewtonsoftJsonSerializer();
                var store = new FileProfileStoreService(Path.Combine(sandbox, "config"), json);
                var wb = new DummyWorkbench();

                using (var rt = new HarnessRuntime(new Version(1, 1, 8), new Version(1, 1)))
                using (var pm = new PluginManagerService(rt, json, store, logger, sandbox))
                {
                    rt.RegisterPlugin(new FakePlugin("host.stub", Array.Empty<string>(), ctx =>
                    {
                        ctx.Provide<ILogService>(ServiceKeys.Logger, logger);
                        ctx.Provide<IJsonSerializer>(ServiceKeys.Json, json);
                        ctx.Provide<IProfileStoreService>(ServiceKeys.ProfileStore, store);
                        ctx.Provide<IWorkbenchService>(ServiceKeys.Workbench, wb);
                        ctx.Provide<INetworkInterfaceService>(ServiceKeys.NetworkInterfaces, new DummyNicService());
                    }));

                    var info = await pm.InstallFromPackageFileAsync(spkg);
                    Assert.Equal(PluginLifecycleState.Active, info.State);
                    Assert.Contains(wb.Windows, w => w.TypeId == "502soon.window.eip-io");
                    Assert.Contains(wb.Actions, a => a.ActionId == "eip-io.open-debugger");

                    var asm = System.Reflection.Assembly.Load(File.ReadAllBytes(Path.Combine(info.InstallPath, "502Soon.Plugin.EipIoDebugger.dll")));
                    var edsType = asm.GetType("Soon502.Plugin.EipIoDebugger.EdsFileParser");
                    string sampleEds = "[Device]\nVendName = \"Festo\";\nProdName = \"CPX-FB32\";\nMajRev = 2;\nMinRev = 1;\n[Assembly]\nAssem100 = \"Output\", \"20 04 24 64 30 03\", 4, 0x0000, , , ;\nAssem101 = \"Input\", \"20 04 24 65 30 03\", 8, 0x0000, , , ;\n[Connection Manager]\nConnection1 = 0x04010002, 0x44640405, , 4, , \"20 04 24 96 2C 64 2C 65\", \"Exclusive Owner\", \"\", \"\";\n";
                    var doc = edsType.GetMethod("Parse").Invoke(null, new object[] { sampleEds });
                    Assert.Equal("Festo", (string)doc.GetType().GetProperty("VendorName").GetValue(doc));
                    Assert.Equal("CPX-FB32", (string)doc.GetType().GetProperty("ProductName").GetValue(doc));
                    var conns = (System.Collections.IList)doc.GetType().GetProperty("Connections").GetValue(doc);
                    Assert.Single(conns);
                    var c0 = conns[0];
                    Assert.Equal((ushort)150, (ushort)c0.GetType().GetProperty("ConfigInstance").GetValue(c0));
                    Assert.Equal((ushort)100, (ushort)c0.GetType().GetProperty("OutputInstance").GetValue(c0));
                    Assert.Equal((ushort)101, (ushort)c0.GetType().GetProperty("InputInstance").GetValue(c0));
                    Assert.Equal(4, (int)c0.GetType().GetProperty("OutputBytes").GetValue(c0));
                    Assert.Equal(8, (int)c0.GetType().GetProperty("InputBytes").GetValue(c0));

                    var codecType = asm.GetType("Soon502.Plugin.EipIoDebugger.EipIoCodec");
                    var udpPkt = (byte[])codecType.GetMethod("BuildClass1UdpOutputPacket")
                        .Invoke(null, new object[] { 0x11223344u, 1u, (ushort)7, true, true, new byte[] { 0xAA, 0x55, 0x01, 0x02 } });
                    object[] args = { udpPkt, 0x11223344u, 4, true, null, (ushort)0 };
                    bool parsed = (bool)codecType.GetMethod("TryParseClass1UdpInputPacket").Invoke(null, args);
                    Assert.True(parsed);
                    Assert.Equal(new byte[] { 0xAA, 0x55, 0x01, 0x02 }, (byte[])args[4]);
                    Assert.Equal((ushort)7, (ushort)args[5]);
                }
            }
            finally
            {
                try { Directory.Delete(sandbox, true); } catch { }
            }
        }

        [Fact]
        public async Task InovanceEip_NativeDllBundleCodecAndSpkgInstall_Succeed()
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            string packagesDir = null;
            for (int i = 0; i < 8 && dir != null; i++)
            {
                var candidate = Path.Combine(dir.FullName, "website", "packages");
                if (Directory.Exists(candidate)) { packagesDir = candidate; break; }
                dir = dir.Parent;
            }
            Assert.False(string.IsNullOrEmpty(packagesDir));

            var spkg = Directory.GetFiles(packagesDir, "502soon.plugin.inovance-eip-*.spkg").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            Assert.NotNull(spkg);

            var sandbox = Path.Combine(Path.GetTempPath(), "502soon-inoeip-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(sandbox);
            try
            {
                var logger = new InMemoryLogService();
                var json = new NewtonsoftJsonSerializer();
                var store = new FileProfileStoreService(Path.Combine(sandbox, "config"), json);
                var wb = new DummyWorkbench();

                using (var rt = new HarnessRuntime(new Version(1, 1, 8), new Version(1, 1)))
                using (var pm = new PluginManagerService(rt, json, store, logger, sandbox))
                {
                    rt.RegisterPlugin(new FakePlugin("host.stub", Array.Empty<string>(), ctx =>
                    {
                        ctx.Provide<ILogService>(ServiceKeys.Logger, logger);
                        ctx.Provide<IJsonSerializer>(ServiceKeys.Json, json);
                        ctx.Provide<IProfileStoreService>(ServiceKeys.ProfileStore, store);
                        ctx.Provide<IWorkbenchService>(ServiceKeys.Workbench, wb);
                        ctx.Provide<INetworkInterfaceService>(ServiceKeys.NetworkInterfaces, new DummyNicService());
                    }));

                    var info = await pm.InstallFromPackageFileAsync(spkg);
                    Assert.Equal(PluginLifecycleState.Active, info.State);
                    Assert.Contains(wb.Windows, w => w.TypeId == "502soon.window.inovance-eip");
                    Assert.Contains(wb.Actions, a => a.ActionId == "inovance-eip.open-debugger");
                    Assert.True(File.Exists(Path.Combine(info.InstallPath, "icon.png")));
                    Assert.True(File.Exists(Path.Combine(info.InstallPath, "native", "x64", "EipTagSimple.dll")));
                    Assert.True(File.Exists(Path.Combine(info.InstallPath, "native", "x86", "EipTagSimple.dll")));

                    var asm = System.Reflection.Assembly.Load(File.ReadAllBytes(Path.Combine(info.InstallPath, "502Soon.Plugin.InovanceEip.dll")));
                    var bridgeType = asm.GetType("Soon502.Plugin.InovanceEip.InovanceEipNativeBridge");
                    bridgeType.GetMethod("EnsureNativeLoaded").Invoke(null, new object[] { info.InstallPath });
                    Assert.True((bool)bridgeType.GetProperty("IsNativeReady").GetValue(null));

                    var codecType = asm.GetType("Soon502.Plugin.InovanceEip.InovanceEipValueCodec");
                    object[] encArgs = { "INT", "2000, 1000", null, 0 };
                    var encoded = (byte[])codecType.GetMethod("EncodeWriteValue").Invoke(null, encArgs);
                    Assert.Equal(new byte[] { 0xD0, 0x07, 0xE8, 0x03 }, encoded);
                    var decoded = (string)codecType.GetMethod("FormatDecodedValue").Invoke(null, new object[] { encArgs[2], encoded });
                    Assert.Equal("2000, 1000", decoded);
                }
            }
            finally
            {
                try { Directory.Delete(sandbox, true); } catch { }
            }
        }
    }
}
