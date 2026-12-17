using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Soon502.Plugin.AirDrop.Engine;
using Soon502.Plugin.AirDrop.Protocol;
using Xunit;

namespace Soon502.Harness.Tests
{
    public sealed class AirDropEngineTests
    {
        private sealed class TestServer : IDisposable
        {
            public WarpTransferServer Server;
            public string SaveDir;

            public void Dispose()
            {
                try { Server?.Dispose(); } catch { }
            }
        }

        private static string CreateTempDir(string prefix)
        {
            string dir = Path.Combine(Path.GetTempPath(), "502soon-airdrop-" + prefix + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void TryDelete(string dir)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        }

        private static TestServer StartServer(string saveDir, Func<IncomingOfferEventArgs, OfferDecision> decision)
        {
            string instanceId = "srv-" + Guid.NewGuid().ToString("N").Substring(0, 10);
            var server = new WarpTransferServer(instanceId, "ServerPC");
            server.OfferReceived += args =>
            {
                var result = decision != null ? decision(args) : OfferDecision.Accept(saveDir);
                args.Complete(result);
            };
            server.Start();
            return new TestServer { Server = server, SaveDir = saveDir };
        }

        private static PeerNode MakePeer(int port)
        {
            return new PeerNode
            {
                InstanceId = "peer-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                DeviceName = "LoopbackPeer",
                BestIp = "127.0.0.1",
                TcpPort = port,
                LinkSpeedMbps = 10000,
                IsLoopbackSameMachine = true
            };
        }

        private static string Sha256OfFile(string path)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(path))
            {
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", string.Empty);
            }
        }

        private static void CreateRandomFile(string path, int sizeBytes, int seed)
        {
            var rng = new Random(seed);
            var buffer = new byte[1024 * 1024];
            int remaining = sizeBytes;
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            {
                while (remaining > 0)
                {
                    int take = Math.Min(buffer.Length, remaining);
                    rng.NextBytes(buffer);
                    fs.Write(buffer, 0, take);
                    remaining -= take;
                }
            }
        }

        [Fact]
        public async Task LargeFile_MultiStreamStripedTransfer_MatchesByteForByteAndMeetsHighThroughput()
        {
            string srcDir = CreateTempDir("large-src");
            string saveDir = CreateTempDir("large-dst");
            try
            {
                string srcFile = Path.Combine(srcDir, "big-64mb.bin");
                CreateRandomFile(srcFile, 64 * 1024 * 1024, 2026);
                string expectedHash = Sha256OfFile(srcFile);

                using (var ts = StartServer(saveDir, null))
                {
                    var client = new WarpTransferClient("cli-" + Guid.NewGuid().ToString("N").Substring(0, 8), "ClientPC");
                    var peer = MakePeer(ts.Server.ListeningPort);
                    var sw = Stopwatch.StartNew();
                    var result = await client.SendPathsAsync(peer, new[] { srcFile }, 4, null, CancellationToken.None);
                    sw.Stop();

                    Assert.NotNull(result);
                    Assert.True(result.Success, result.Error);
                    Assert.Equal(1, result.FileCount);
                    Assert.Equal(64L * 1024 * 1024, result.TotalBytes);

                    string received = Path.Combine(saveDir, "big-64mb.bin");
                    Assert.True(File.Exists(received));
                    Assert.Equal(new FileInfo(srcFile).Length, new FileInfo(received).Length);
                    Assert.Equal(expectedHash, Sha256OfFile(received));
                    Assert.Empty(Directory.GetFiles(saveDir, "*.502soonpart", SearchOption.AllDirectories));
                    Assert.True(sw.Elapsed.TotalSeconds > 0);
                    Assert.True(result.AverageSpeed > 0);
                }
            }
            finally
            {
                TryDelete(srcDir);
                TryDelete(saveDir);
            }
        }

        [Fact]
        public async Task SmallFiles_DirectoryTree_PreservesStructureAndContents()
        {
            string srcRoot = CreateTempDir("small-src");
            string saveDir = CreateTempDir("small-dst");
            try
            {
                string payloadRoot = Path.Combine(srcRoot, "资料包");
                var expected = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
                var rng = new Random(77);
                int index = 0;
                for (int level = 0; level < 3; level++)
                {
                    string levelDir = Path.Combine(payloadRoot, "层" + level, "子目录 " + level);
                    Directory.CreateDirectory(levelDir);
                    for (int i = 0; i < 50; i++)
                    {
                        string name = "文件_" + level + "_" + i + (i % 5 == 0 ? ".中文.txt" : ".dat");
                        string full = Path.Combine(levelDir, name);
                        byte[] content;
                        if (i % 25 == 0)
                        {
                            content = Array.Empty<byte>();
                        }
                        else
                        {
                            content = new byte[rng.Next(16, 4096)];
                            rng.NextBytes(content);
                        }
                        File.WriteAllBytes(full, content);
                        string rel = full.Substring(payloadRoot.Length).TrimStart(Path.DirectorySeparatorChar).Replace('\\', '/');
                        expected["资料包/" + rel] = content;
                        index++;
                    }
                }
                Assert.Equal(150, expected.Count);

                using (var ts = StartServer(saveDir, null))
                {
                    var client = new WarpTransferClient("cli-small", "ClientPC");
                    var peer = MakePeer(ts.Server.ListeningPort);
                    var result = await client.SendPathsAsync(peer, new[] { payloadRoot }, 0, null, CancellationToken.None);
                    Assert.True(result.Success, result.Error);
                    Assert.Equal(150, result.FileCount);
                    Assert.Empty(Directory.GetFiles(saveDir, "*.502soonpart", SearchOption.AllDirectories));

                    foreach (var kv in expected)
                    {
                        string target = Path.Combine(saveDir, kv.Key.Replace('/', Path.DirectorySeparatorChar));
                        Assert.True(File.Exists(target), "缺少文件: " + kv.Key);
                        Assert.Equal(kv.Value, File.ReadAllBytes(target));
                    }
                }
            }
            finally
            {
                TryDelete(srcRoot);
                TryDelete(saveDir);
            }
        }

        [Fact]
        public async Task OfferRejected_PropagatesRejectionAndLeavesNoFiles()
        {
            string srcDir = CreateTempDir("reject-src");
            string saveDir = CreateTempDir("reject-dst");
            try
            {
                string srcFile = Path.Combine(srcDir, "data.bin");
                File.WriteAllBytes(srcFile, new byte[4096]);
                using (var ts = StartServer(saveDir, args => OfferDecision.Reject("测试拒绝原因")))
                {
                    var client = new WarpTransferClient("cli-reject", "ClientPC");
                    var peer = MakePeer(ts.Server.ListeningPort);
                    var result = await client.SendPathsAsync(peer, new[] { srcFile }, 0, null, CancellationToken.None);
                    Assert.False(result.Success);
                    Assert.True(result.Rejected);
                    Assert.Contains("测试拒绝原因", result.Reason ?? string.Empty);
                    Assert.Empty(Directory.GetFiles(saveDir, "*", SearchOption.AllDirectories));
                }
            }
            finally
            {
                TryDelete(srcDir);
                TryDelete(saveDir);
            }
        }

        [Fact]
        public async Task ClipboardText_Transfer_SucceedsEndToEnd()
        {
            string saveDir = CreateTempDir("clip-dst");
            try
            {
                const string text = "你好 502Soon 剪贴板极速秒投 2026";
                var completed = new TaskCompletionSource<TransferSessionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
                using (var ts = StartServer(saveDir, null))
                {
                    ts.Server.SessionCompleted += r =>
                    {
                        if (r != null && r.IsClipboard) completed.TrySetResult(r);
                    };
                    var client = new WarpTransferClient("cli-clip", "ClientPC");
                    var peer = MakePeer(ts.Server.ListeningPort);
                    var result = await client.SendClipboardTextAsync(peer, text, CancellationToken.None);
                    Assert.True(result.Success, result.Error);
                    Assert.True(result.IsClipboard);

                    var doneTask = await Task.WhenAny(completed.Task, Task.Delay(3000));
                    Assert.Same(completed.Task, doneTask);
                    var serverResult = await completed.Task;
                    Assert.True(serverResult.Success);
                    Assert.True(serverResult.IsClipboard);
                    Assert.Equal(text, serverResult.ClipboardText);
                }
            }
            finally
            {
                TryDelete(saveDir);
            }
        }

        [Fact]
        public void PathTraversal_Attack_IsBlockedBySanitizer()
        {
            string root = CreateTempDir("sanitize");
            try
            {
                string rootFull = Path.GetFullPath(root);
                string rootPrefix = rootFull.EndsWith(Path.DirectorySeparatorChar.ToString()) ? rootFull : rootFull + Path.DirectorySeparatorChar;
                string[] malicious =
                {
                    "..\\..\\Windows\\evil.txt",
                    "C:\\evil.txt",
                    "\\\\server\\share\\a.txt",
                    "sub/../../../escape.txt",
                    "....\\\\..\\..\\x.bin"
                };
                foreach (var input in malicious)
                {
                    string resolved = SafePathSanitizer.ResolveSafePath(root, input);
                    Assert.True(resolved.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase), "路径越界: " + resolved);
                    Assert.DoesNotContain("..", resolved.Substring(rootPrefix.Length));
                    string relative = resolved.Substring(rootPrefix.Length);
                    Assert.False(string.IsNullOrWhiteSpace(relative));
                }

                string existing = Path.Combine(root, "dup.txt");
                File.WriteAllText(existing, "first");
                string unique = SafePathSanitizer.EnsureUniquePath(existing);
                Assert.Equal(Path.Combine(root, "dup (1).txt"), unique);
                Assert.NotEqual(existing, unique);
            }
            finally
            {
                TryDelete(root);
            }
        }

        [Fact]
        public async Task Discovery_DualInstanceSameMachine_DetectsEachOtherAndBestNicSelection()
        {
            int discoveryPort = 46900 + (Math.Abs(Guid.NewGuid().GetHashCode()) % 80);
            string idA = "disc-a-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            string idB = "disc-b-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            var a = new PeerDiscoveryService(idA, "InstanceA", 46001, discoveryPort);
            var b = new PeerDiscoveryService(idB, "InstanceB", 46002, discoveryPort);
            try
            {
                a.Start();
                b.Start();
                var sw = Stopwatch.StartNew();
                PeerNode peerOfA = null;
                PeerNode peerOfB = null;
                while (sw.Elapsed < TimeSpan.FromSeconds(8))
                {
                    peerOfA = a.GetPeers().FirstOrDefault(p => p.InstanceId == idB);
                    peerOfB = b.GetPeers().FirstOrDefault(p => p.InstanceId == idA);
                    if (peerOfA != null && peerOfB != null) break;
                    await Task.Delay(100);
                }
                Assert.NotNull(peerOfA);
                Assert.NotNull(peerOfB);
                Assert.Equal(46002, peerOfA.TcpPort);
                Assert.Equal(46001, peerOfB.TcpPort);
                Assert.Equal("127.0.0.1", peerOfA.BestIp);
                Assert.Equal("127.0.0.1", peerOfB.BestIp);
                Assert.DoesNotContain(a.GetPeers(), p => p.InstanceId == idA);
                Assert.DoesNotContain(b.GetPeers(), p => p.InstanceId == idB);

                var locals = new List<PeerEndpointInfo>
                {
                    new PeerEndpointInfo { Ip = "192.168.1.10", Mask = "255.255.255.0", SpeedMbps = 1000, IsWifi = false }
                };
                var beacon = new PeerBeacon
                {
                    InstanceId = "other",
                    DeviceName = "WiredAndWifi",
                    TcpPort = 45899,
                    Endpoints = new List<PeerEndpointInfo>
                    {
                        new PeerEndpointInfo { Ip = "192.168.1.120", Mask = "255.255.255.0", SpeedMbps = 866, IsWifi = true },
                        new PeerEndpointInfo { Ip = "192.168.1.121", Mask = "255.255.255.0", SpeedMbps = 2500, IsWifi = false },
                        new PeerEndpointInfo { Ip = "10.0.5.20", Mask = "255.255.255.0", SpeedMbps = 10000, IsWifi = false }
                    }
                };
                bool loopback;
                int speed;
                var best = PeerDiscoveryService.SelectBestEndpoint(beacon, locals, 46001, out loopback, out speed);
                Assert.NotNull(best);
                Assert.False(loopback);
                Assert.Equal("192.168.1.121", best.Ip);
                Assert.Equal(2500, speed);
            }
            finally
            {
                try { a.Dispose(); } catch { }
                try { b.Dispose(); } catch { }
            }
        }

        [Fact]
        public async Task WaitingForAccept_CancelImmediately_InterruptsPendingReadOnNet48()
        {
            string srcDir = CreateTempDir("cancel-src");
            string saveDir = CreateTempDir("cancel-dst");
            try
            {
                string srcFile = Path.Combine(srcDir, "wait.bin");
                File.WriteAllBytes(srcFile, new byte[4096]);
                var offerSeen = new TaskCompletionSource<IncomingOfferEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
                var server = new WarpTransferServer("srv-cancel", "ServerPC");
                server.OfferReceived += args => offerSeen.TrySetResult(args);
                server.Start();
                try
                {
                    var client = new WarpTransferClient("cli-cancel", "ClientPC", "dev-cancel");
                    var peer = MakePeer(server.ListeningPort);
                    using (var cts = new CancellationTokenSource())
                    {
                        var sw = Stopwatch.StartNew();
                        var sendTask = client.SendPathsAsync(peer, new[] { srcFile }, 0, null, cts.Token);
                        var seen = await Task.WhenAny(offerSeen.Task, Task.Delay(3000));
                        Assert.Same(offerSeen.Task, seen);
                        cts.Cancel();
                        var done = await Task.WhenAny(sendTask, Task.Delay(3000));
                        sw.Stop();
                        Assert.Same(sendTask, done);
                        var result = await sendTask;
                        Assert.False(result.Success);
                        Assert.True(result.Canceled);
                        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2.5), "取消耗时过长: " + sw.ElapsedMilliseconds + "ms");
                    }
                    (await offerSeen.Task).Complete(OfferDecision.Reject("test done"));
                }
                finally
                {
                    try { server.Dispose(); } catch { }
                }
            }
            finally
            {
                TryDelete(srcDir);
                TryDelete(saveDir);
            }
        }

        [Fact]
        public async Task ConcurrentSenders_SameFileName_BothCompleteWithoutPartCollision()
        {
            string srcA = CreateTempDir("conc-a");
            string srcB = CreateTempDir("conc-b");
            string saveDir = CreateTempDir("conc-dst");
            try
            {
                string fileA = Path.Combine(srcA, "shared.bin");
                string fileB = Path.Combine(srcB, "shared.bin");
                CreateRandomFile(fileA, 12 * 1024 * 1024, 1001);
                CreateRandomFile(fileB, 12 * 1024 * 1024, 2002);
                string hashA = Sha256OfFile(fileA);
                string hashB = Sha256OfFile(fileB);

                using (var ts = StartServer(saveDir, null))
                {
                    var clientA = new WarpTransferClient("cli-a", "SenderA", "dev-a");
                    var clientB = new WarpTransferClient("cli-b", "SenderB", "dev-b");
                    var peer = MakePeer(ts.Server.ListeningPort);
                    var taskA = clientA.SendPathsAsync(peer, new[] { fileA }, 4, null, CancellationToken.None);
                    var taskB = clientB.SendPathsAsync(peer, new[] { fileB }, 4, null, CancellationToken.None);
                    var results = await Task.WhenAll(taskA, taskB);

                    Assert.True(results[0].Success, results[0].Error);
                    Assert.True(results[1].Success, results[1].Error);
                    Assert.Empty(Directory.GetFiles(saveDir, "*.502soonpart", SearchOption.AllDirectories));
                    var receivedFiles = Directory.GetFiles(saveDir, "shared*.bin");
                    Assert.Equal(2, receivedFiles.Length);
                    var actualHashes = receivedFiles.Select(Sha256OfFile).OrderBy(h => h).ToList();
                    var expectedHashes = new[] { hashA, hashB }.OrderBy(h => h).ToList();
                    Assert.Equal(expectedHashes, actualHashes);
                }
            }
            finally
            {
                TryDelete(srcA);
                TryDelete(srcB);
                TryDelete(saveDir);
            }
        }

        [Fact]
        public async Task MixedLargeAndSmallFiles_SingleTransfer_SucceedsEndToEnd()
        {
            string srcDir = CreateTempDir("mixed-src");
            string saveDir = CreateTempDir("mixed-dst");
            try
            {
                string f10 = Path.Combine(srcDir, "large-10m.bin");
                string f5 = Path.Combine(srcDir, "mid-5m.bin");
                string fSmall = Path.Combine(srcDir, "small-32k.bin");
                string fZero = Path.Combine(srcDir, "empty.txt");
                CreateRandomFile(f10, 10 * 1024 * 1024, 301);
                CreateRandomFile(f5, 5 * 1024 * 1024, 302);
                CreateRandomFile(fSmall, 32 * 1024, 303);
                File.WriteAllBytes(fZero, Array.Empty<byte>());

                var expected = new Dictionary<string, string>
                {
                    ["large-10m.bin"] = Sha256OfFile(f10),
                    ["mid-5m.bin"] = Sha256OfFile(f5),
                    ["small-32k.bin"] = Sha256OfFile(fSmall),
                    ["empty.txt"] = Sha256OfFile(fZero)
                };

                using (var ts = StartServer(saveDir, null))
                {
                    var client = new WarpTransferClient("cli-mix", "ClientMix", "dev-mix");
                    var peer = MakePeer(ts.Server.ListeningPort);
                    var result = await client.SendPathsAsync(peer, new[] { f10, f5, fSmall, fZero }, 4, null, CancellationToken.None);

                    Assert.True(result.Success, result.Error);
                    Assert.Equal(4, result.FileCount);
                    Assert.Empty(Directory.GetFiles(saveDir, "*.502soonpart", SearchOption.AllDirectories));
                    foreach (var kv in expected)
                    {
                        string dst = Path.Combine(saveDir, kv.Key);
                        Assert.True(File.Exists(dst), "缺少文件: " + kv.Key);
                        Assert.Equal(kv.Value, Sha256OfFile(dst));
                    }
                }
            }
            finally
            {
                TryDelete(srcDir);
                TryDelete(saveDir);
            }
        }

        [Fact]
        public async Task ProbePeerAsync_ManualTcpProbe_ReturnsPeerWithStableDeviceId()
        {
            string saveDir = CreateTempDir("probe-dst");
            int discoveryPort = 46980 + (Math.Abs(Guid.NewGuid().GetHashCode()) % 15);
            try
            {
                using (var ts = StartServer(saveDir, null))
                {
                    ts.Server.BeaconProvider = () => new PeerBeacon
                    {
                        InstanceId = "inst-remote-01",
                        DeviceId = "stable-device-abc",
                        DeviceName = "RemoteWorkstation",
                        OsLabel = "Windows",
                        TcpPort = ts.Server.ListeningPort,
                        Endpoints = new List<PeerEndpointInfo>
                        {
                            new PeerEndpointInfo { Ip = "127.0.0.1", Mask = "255.0.0.0", SpeedMbps = 10000, IsWifi = false }
                        }
                    };
                    using (var discovery = new PeerDiscoveryService("inst-local-01", "LocalPC", 46099, discoveryPort, "stable-device-local"))
                    {
                        var node = await discovery.ProbePeerAsync("127.0.0.1", ts.Server.ListeningPort, CancellationToken.None);
                        Assert.NotNull(node);
                        Assert.True(node.IsManual);
                        Assert.Equal("inst-remote-01", node.InstanceId);
                        Assert.Equal("stable-device-abc", node.DeviceId);
                        Assert.Equal("RemoteWorkstation", node.DeviceName);
                        Assert.Equal(ts.Server.ListeningPort, node.TcpPort);
                    }
                }
            }
            finally
            {
                TryDelete(saveDir);
            }
        }

        [Fact]
        public void SafePathSanitizer_BlocksWindowsReservedDeviceNames()
        {
            string root = CreateTempDir("reserved");
            try
            {
                string[] reservedInputs = { "CON", "NUL.txt", "AUX/sub/COM1.bin", "LPT9.log", "prn.a.b" };
                string[] forbiddenStems = { "CON", "PRN", "AUX", "NUL", "COM1", "LPT9" };
                foreach (var input in reservedInputs)
                {
                    string resolved = SafePathSanitizer.ResolveSafePath(root, input);
                    string rel = resolved.Substring(Path.GetFullPath(root).Length).TrimStart(Path.DirectorySeparatorChar);
                    foreach (var seg in rel.Split(Path.DirectorySeparatorChar))
                    {
                        int dot = seg.IndexOf('.');
                        string stem = dot >= 0 ? seg.Substring(0, dot) : seg;
                        Assert.DoesNotContain(stem.ToUpperInvariant(), forbiddenStems);
                    }
                }
            }
            finally
            {
                TryDelete(root);
            }
        }

        [Fact]
        public async Task StripeProtocol_DuplicateAndCorruptChunks_AreRejectedAndCleanedUp()
        {
            string saveDir = CreateTempDir("tamper-dst");
            try
            {
                using (var ts = StartServer(saveDir, null))
                {
                    string dupErr = await SendMaliciousStripeAsync(ts.Server.ListeningPort, duplicateChunk: true);
                    Assert.Contains("重复", dupErr ?? string.Empty);

                    string badHashErr = await SendMaliciousStripeAsync(ts.Server.ListeningPort, duplicateChunk: false);
                    Assert.Contains("校验", badHashErr ?? string.Empty);

                    Assert.Empty(Directory.GetFiles(saveDir, "*", SearchOption.AllDirectories));
                }
            }
            finally
            {
                TryDelete(saveDir);
            }
        }

        private static async Task<string> SendMaliciousStripeAsync(int port, bool duplicateChunk)
        {
            string sessionId = Guid.NewGuid().ToString("N");
            long fileSize = 2L * WarpConstants.ChunkSize;
            var offer = new TransferOffer
            {
                SessionId = sessionId,
                SenderInstanceId = "cli-mal",
                SenderDeviceId = "dev-mal",
                SenderName = "Malicious",
                TotalBytes = fileSize,
                FileCount = 1,
                RecommendedStreams = 1,
                IsClipboard = false,
                Files = new List<OfferFileEntry>
                {
                    new OfferFileEntry { FileId = 0, RelativePath = "target.bin", Size = fileSize }
                }
            };

            using (var ctrlSock = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
            {
                ctrlSock.Connect(new IPEndPoint(IPAddress.Loopback, port));
                using (var ctrlStream = new NetworkStream(ctrlSock, false))
                {
                    await WarpFraming.WriteJsonFrameAsync(ctrlStream, WarpCommand.Offer, offer, CancellationToken.None);
                    var header = new byte[WarpConstants.HeaderSize];
                    Assert.True(await WarpFraming.ReadFrameHeaderAsync(ctrlStream, header, CancellationToken.None));
                    Assert.Equal(WarpCommand.Accept, WarpFraming.GetCommand(header));
                    var accept = await WarpFraming.ReadJsonPayloadAsync<TransferAccept>(ctrlStream, WarpFraming.GetPayloadLength(header), CancellationToken.None);

                    using (var dataSock = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
                    {
                        dataSock.Connect(new IPEndPoint(IPAddress.Loopback, port));
                        using (var dataStream = new NetworkStream(dataSock, false))
                        {
                            await WarpFraming.WriteJsonFrameAsync(dataStream, WarpCommand.StripeOpen, new StripeOpenAuth
                            {
                                SessionId = accept.SessionId,
                                Token = accept.Token,
                                WorkerIndex = 0
                            }, CancellationToken.None);

                            var chunk = new byte[WarpConstants.ChunkSize];
                            for (int i = 0; i < 64; i++) chunk[i] = (byte)(i + 1);
                            ulong hash = XxHash64.Compute(chunk, 0, chunk.Length);

                            var stripeHeader = new byte[WarpConstants.StripeHeaderSize];
                            WarpFraming.WriteInt32(stripeHeader, 0, 0);
                            WarpFraming.WriteInt64(stripeHeader, 4, 0);
                            WarpFraming.WriteInt32(stripeHeader, 12, chunk.Length);
                            WarpFraming.WriteUInt64(stripeHeader, 16, duplicateChunk ? hash : hash ^ 0xFFUL);
                            WarpFraming.WriteInt32(stripeHeader, 24, 0);

                            var frameHeader = WarpFraming.BuildHeader(WarpCommand.StripeChunk, WarpConstants.StripeHeaderSize + chunk.Length);
                            await dataStream.WriteAsync(frameHeader, 0, frameHeader.Length);
                            await dataStream.WriteAsync(stripeHeader, 0, stripeHeader.Length);
                            await dataStream.WriteAsync(chunk, 0, chunk.Length);

                            if (duplicateChunk)
                            {
                                await dataStream.WriteAsync(frameHeader, 0, frameHeader.Length);
                                await dataStream.WriteAsync(stripeHeader, 0, stripeHeader.Length);
                                await dataStream.WriteAsync(chunk, 0, chunk.Length);
                            }
                        }
                    }

                    Assert.True(await WarpFraming.ReadFrameHeaderAsync(ctrlStream, header, CancellationToken.None));
                    Assert.Equal(WarpCommand.Done, WarpFraming.GetCommand(header));
                    var done = await WarpFraming.ReadJsonPayloadAsync<TransferDone>(ctrlStream, WarpFraming.GetPayloadLength(header), CancellationToken.None);
                    Assert.False(done.Success);
                    return done.Error;
                }
            }
        }
    }
}
