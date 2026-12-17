using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Soon502.Plugin.AirDrop.Protocol;

namespace Soon502.Plugin.AirDrop.Engine
{
    public sealed class TransferPlan
    {
        public List<OfferFileEntry> Files { get; } = new List<OfferFileEntry>();
        public long TotalBytes { get; set; }
        public int FileCount => Files.Count;
    }

    internal sealed class StripeTask
    {
        public OfferFileEntry File;
        public long Offset;
        public int Length;
    }

    internal sealed class SendCounters
    {
        public long BytesSent;
        public double PeakSpeed;
    }

    public sealed class WarpTransferClient
    {
        private readonly FixedBufferPool _pool = new FixedBufferPool(24);
        private readonly string _instanceId;
        private readonly string _deviceId;
        private string _deviceName;

        public WarpTransferClient(string instanceId, string deviceName, string deviceId = null)
        {
            _instanceId = instanceId;
            _deviceId = string.IsNullOrWhiteSpace(deviceId) ? instanceId : deviceId.Trim();
            _deviceName = deviceName ?? Environment.MachineName;
        }

        public void UpdateDeviceName(string deviceName)
        {
            if (!string.IsNullOrWhiteSpace(deviceName)) _deviceName = deviceName.Trim();
        }

        public static int ComputeAutoStreams(IEnumerable<OfferFileEntry> files)
        {
            if (files == null) return 1;
            long largeBytes = 0;
            bool hasLarge = false;
            foreach (var f in files)
            {
                if (f != null && f.Size >= WarpConstants.StripeThreshold)
                {
                    hasLarge = true;
                    largeBytes += f.Size;
                }
            }
            if (!hasLarge) return 1;
            if (largeBytes < 32L * 1024 * 1024) return 2;
            if (largeBytes < 512L * 1024 * 1024) return 4;
            return 6;
        }

        public static TransferPlan CollectItems(IEnumerable<string> paths)
        {
            var plan = new TransferPlan();
            if (paths == null) return plan;
            int nextId = 0;
            foreach (var rawPath in paths)
            {
                if (string.IsNullOrWhiteSpace(rawPath)) continue;
                string fullPath;
                try { fullPath = Path.GetFullPath(rawPath); } catch { continue; }
                if (Directory.Exists(fullPath))
                {
                    string rootName = Path.GetFileName(fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    if (string.IsNullOrEmpty(rootName)) rootName = "folder";
                    CollectDirectory(fullPath, rootName, plan, ref nextId);
                }
                else if (File.Exists(fullPath))
                {
                    try
                    {
                        var fi = new FileInfo(fullPath);
                        plan.Files.Add(new OfferFileEntry
                        {
                            FileId = nextId++,
                            RelativePath = Path.GetFileName(fullPath),
                            Size = fi.Length,
                            LastWriteUtcTicks = fi.LastWriteTimeUtc.Ticks,
                            SourcePath = fullPath
                        });
                    }
                    catch { }
                }
            }
            plan.TotalBytes = plan.Files.Sum(f => f.Size);
            return plan;
        }

        private static void CollectDirectory(string rootDir, string rootName, TransferPlan plan, ref int nextId)
        {
            var stack = new Stack<string>();
            stack.Push(rootDir);
            while (stack.Count > 0)
            {
                string dir = stack.Pop();
                string[] files = null;
                try { files = Directory.GetFiles(dir); } catch { }
                if (files != null)
                {
                    for (int i = 0; i < files.Length; i++)
                    {
                        try
                        {
                            var fi = new FileInfo(files[i]);
                            if (!fi.Exists) continue;
                            string rel = files[i].Substring(rootDir.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                                .Replace('\\', '/');
                            plan.Files.Add(new OfferFileEntry
                            {
                                FileId = nextId++,
                                RelativePath = rootName + "/" + rel,
                                Size = fi.Length,
                                LastWriteUtcTicks = fi.LastWriteTimeUtc.Ticks,
                                SourcePath = files[i]
                            });
                        }
                        catch { }
                    }
                }
                string[] dirs = null;
                try { dirs = Directory.GetDirectories(dir); } catch { }
                if (dirs != null)
                {
                    for (int i = 0; i < dirs.Length; i++)
                    {
                        try
                        {
                            var attr = File.GetAttributes(dirs[i]);
                            if ((attr & FileAttributes.ReparsePoint) != 0) continue;
                            stack.Push(dirs[i]);
                        }
                        catch { }
                    }
                }
            }
        }

        private async Task<Socket> ConnectAsync(string host, int port, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(host)) throw new ArgumentException("目标地址为空");
            if (!IPAddress.TryParse(host, out var addr))
            {
                var resolved = await Dns.GetHostAddressesAsync(host).ConfigureAwait(false);
                addr = resolved.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
                if (addr == null) throw new InvalidOperationException("无法解析目标地址");
            }
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            WarpFraming.ConfigureHighThroughputSocket(socket);
            try
            {
                using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                using (WarpFraming.BindSocketCancellation(socket, timeoutCts.Token))
                {
                    timeoutCts.CancelAfter(3000);
                    var connectTask = Task.Run(() => socket.Connect(new IPEndPoint(addr, port)), timeoutCts.Token);
                    var delayTask = Task.Delay(3200, timeoutCts.Token);
                    var winner = await Task.WhenAny(connectTask, delayTask).ConfigureAwait(false);
                    if (winner != connectTask)
                    {
                        try { socket.Close(); } catch { }
                        ct.ThrowIfCancellationRequested();
                        throw new TimeoutException("连接对方超时");
                    }
                    await connectTask.ConfigureAwait(false);
                }
                return socket;
            }
            catch (OperationCanceledException)
            {
                try { socket.Close(); } catch { }
                ct.ThrowIfCancellationRequested();
                throw new TimeoutException("连接对方超时");
            }
            catch
            {
                try { socket.Close(); } catch { }
                throw;
            }
        }

        private static TransferSessionResult FailResult(string sessionId, PeerNode target, string error, bool rejected)
        {
            return new TransferSessionResult
            {
                SessionId = sessionId,
                PeerInstanceId = target?.InstanceId,
                PeerName = target?.DeviceName,
                IsSending = true,
                Success = false,
                Rejected = rejected,
                Reason = rejected ? error : null,
                Error = error
            };
        }

        public async Task<TransferSessionResult> SendPathsAsync(PeerNode target, IEnumerable<string> paths, int maxStreams, Action<TransferProgressSnapshot> onProgress, CancellationToken ct)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            var plan = CollectItems(paths);
            if (plan.Files.Count == 0) return FailResult(null, target, "没有可发送的文件", false);
            return await SendPlanAsync(target, plan, maxStreams, onProgress, ct).ConfigureAwait(false);
        }

        private async Task<TransferSessionResult> SendPlanAsync(PeerNode target, TransferPlan plan, int maxStreams, Action<TransferProgressSnapshot> onProgress, CancellationToken ct)
        {
            string sessionId = Guid.NewGuid().ToString("N");
            int recommended = maxStreams > 0 ? maxStreams : ComputeAutoStreams(plan.Files);
            recommended = Math.Max(1, Math.Min(8, recommended));
            var offer = new TransferOffer
            {
                SessionId = sessionId,
                SenderInstanceId = _instanceId,
                SenderDeviceId = _deviceId,
                SenderName = _deviceName,
                TotalBytes = plan.TotalBytes,
                FileCount = plan.Files.Count,
                RecommendedStreams = recommended,
                IsClipboard = false,
                Files = plan.Files
            };

            var stopwatch = Stopwatch.StartNew();
            var counters = new SendCounters();
            double peak = 0;
            Socket controlSocket = null;
            NetworkStream controlStream = null;
            try
            {
                controlSocket = await ConnectAsync(target.BestIp, target.TcpPort, ct).ConfigureAwait(false);
                controlStream = new NetworkStream(controlSocket, true);

                ReportProgress(onProgress, new TransferProgressSnapshot
                {
                    SessionId = sessionId,
                    PeerInstanceId = target.InstanceId,
                    PeerName = target.DeviceName,
                    IsSending = true,
                    BytesTransferred = 0,
                    TotalBytes = plan.TotalBytes,
                    FilesTotal = plan.FileCount,
                    State = TransferState.WaitingForAccept,
                    Message = "等待对方允许..."
                });

                TransferAccept accept;
                using (WarpFraming.BindSocketCancellation(controlSocket, ct))
                {
                    await WarpFraming.WriteJsonFrameAsync(controlStream, WarpCommand.Offer, offer, ct).ConfigureAwait(false);

                    var header = new byte[WarpConstants.HeaderSize];
                    if (!await WarpFraming.ReadFrameHeaderAsync(controlStream, header, ct).ConfigureAwait(false))
                    {
                        return FailResult(sessionId, target, "对方已断开连接", false);
                    }
                    var replyCmd = WarpFraming.GetCommand(header);
                    int replyLen = WarpFraming.GetPayloadLength(header);
                    if (replyCmd == WarpCommand.Reject)
                    {
                        var reject = await WarpFraming.ReadJsonPayloadAsync<TransferReject>(controlStream, replyLen, ct).ConfigureAwait(false);
                        string reason = string.IsNullOrWhiteSpace(reject?.Reason) ? "对方已拒绝" : reject.Reason;
                        ReportProgress(onProgress, new TransferProgressSnapshot
                        {
                            SessionId = sessionId,
                            PeerInstanceId = target.InstanceId,
                            PeerName = target.DeviceName,
                            IsSending = true,
                            TotalBytes = plan.TotalBytes,
                            FilesTotal = plan.FileCount,
                            State = TransferState.Rejected,
                            Message = reason
                        });
                        var rejectedResult = FailResult(sessionId, target, reason, true);
                        rejectedResult.FileCount = plan.FileCount;
                        rejectedResult.TotalBytes = plan.TotalBytes;
                        return rejectedResult;
                    }
                    if (replyCmd != WarpCommand.Accept)
                    {
                        return FailResult(sessionId, target, "对方响应异常", false);
                    }
                    accept = await WarpFraming.ReadJsonPayloadAsync<TransferAccept>(controlStream, replyLen, ct).ConfigureAwait(false);
                    if (accept == null || string.IsNullOrEmpty(accept.Token) ||
                        !string.Equals(accept.SessionId, sessionId, StringComparison.OrdinalIgnoreCase))
                    {
                        return FailResult(sessionId, target, "对方授权信息无效", false);
                    }
                }

                int chunkSize = accept.ChunkSize > 0 ? Math.Min(accept.ChunkSize, FixedBufferPool.BlockSize) : WarpConstants.ChunkSize;
                if (chunkSize < 64 * 1024) chunkSize = WarpConstants.ChunkSize;

                var bigFiles = plan.Files.Where(f => f.Size >= WarpConstants.StripeThreshold).ToList();
                var smallFiles = plan.Files.Where(f => f.Size < WarpConstants.StripeThreshold).ToList();

                var stripeQueue = new ConcurrentQueue<StripeTask>();
                foreach (var file in bigFiles)
                {
                    for (long offset = 0; offset < file.Size; offset += chunkSize)
                    {
                        int length = (int)Math.Min(chunkSize, file.Size - offset);
                        stripeQueue.Enqueue(new StripeTask { File = file, Offset = offset, Length = length });
                    }
                }

                int agreed = accept.AgreedStreams > 0 ? Math.Min(recommended, accept.AgreedStreams) : recommended;
                int stripeWorkers = bigFiles.Count > 0 ? Math.Max(1, Math.Min(8, agreed)) : 0;

                using (var workerCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    var workerToken = workerCts.Token;
                    var workers = new List<Task>();
                    for (int w = 0; w < stripeWorkers; w++)
                    {
                        int workerIndex = w;
                        workers.Add(Task.Run(async () =>
                        {
                            try
                            {
                                await StripeWorkerAsync(target, accept, workerIndex, stripeQueue, counters, workerToken).ConfigureAwait(false);
                            }
                            catch
                            {
                                try { workerCts.Cancel(); } catch { }
                                throw;
                            }
                        }, workerToken));
                    }
                    if (smallFiles.Count > 0)
                    {
                        workers.Add(Task.Run(async () =>
                        {
                            try
                            {
                                await SmallWorkerAsync(target, accept, smallFiles, counters, workerToken).ConfigureAwait(false);
                            }
                            catch
                            {
                                try { workerCts.Cancel(); } catch { }
                                throw;
                            }
                        }, workerToken));
                    }

                    bool workersFinished = false;
                    var progressTask = Task.Run(async () =>
                    {
                        long lastTick = Stopwatch.GetTimestamp();
                        long lastBytes = 0;
                        while (!Volatile.Read(ref workersFinished))
                        {
                            try { await Task.Delay(250, workerToken).ConfigureAwait(false); }
                            catch (OperationCanceledException) { break; }
                            long nowTick = Stopwatch.GetTimestamp();
                            long bytes = Interlocked.Read(ref counters.BytesSent);
                            double dt = (nowTick - lastTick) / (double)Stopwatch.Frequency;
                            double inst = dt > 0.0001 ? (bytes - lastBytes) / dt : 0;
                            if (inst < 0) inst = 0;
                            if (inst > peak)
                            {
                                peak = inst;
                                Volatile.Write(ref counters.PeakSpeed, peak);
                            }
                            lastTick = nowTick;
                            lastBytes = bytes;
                            double elapsed = stopwatch.Elapsed.TotalSeconds;
                            double avg = elapsed > 0.0001 ? bytes / elapsed : 0;
                            double speed = inst > 0 ? inst : avg;
                            double eta = speed > 1 ? Math.Max(0, (plan.TotalBytes - bytes) / speed) : 0;
                            ReportProgress(onProgress, new TransferProgressSnapshot
                            {
                                SessionId = sessionId,
                                PeerInstanceId = target.InstanceId,
                                PeerName = target.DeviceName,
                                IsSending = true,
                                BytesTransferred = bytes,
                                TotalBytes = plan.TotalBytes,
                                SpeedBytesPerSec = speed,
                                PeakBytesPerSec = Volatile.Read(ref counters.PeakSpeed),
                                ElapsedMs = stopwatch.ElapsedMilliseconds,
                                EtaSeconds = eta,
                                FilesTotal = plan.FileCount,
                                State = TransferState.Transferring
                            });
                        }
                    });

                    try
                    {
                        await Task.WhenAll(workers).ConfigureAwait(false);
                        Volatile.Write(ref workersFinished, true);
                        try { workerCts.Cancel(); } catch { }
                        try { await progressTask.ConfigureAwait(false); } catch { }
                    }
                    catch (Exception ex)
                    {
                        Volatile.Write(ref workersFinished, true);
                        try { workerCts.Cancel(); } catch { }
                        try { await progressTask.ConfigureAwait(false); } catch { }
                        if (ct.IsCancellationRequested)
                        {
                            await TrySendCancelAsync(controlStream, sessionId, "用户已取消").ConfigureAwait(false);
                            return new TransferSessionResult
                            {
                                SessionId = sessionId,
                                PeerInstanceId = target.InstanceId,
                                PeerName = target.DeviceName,
                                IsSending = true,
                                Success = false,
                                Canceled = true,
                                Error = "发送已取消",
                                FileCount = plan.FileCount,
                                TotalBytes = plan.TotalBytes,
                                ElapsedMs = stopwatch.ElapsedMilliseconds,
                                PeakSpeed = peak
                            };
                        }
                        if (ex is OperationCanceledException)
                        {
                            await TrySendCancelAsync(controlStream, sessionId, "发送失败").ConfigureAwait(false);
                            return FailResult(sessionId, target, "发送已中断", false);
                        }
                        await TrySendCancelAsync(controlStream, sessionId, ex.Message).ConfigureAwait(false);
                        var failed = FailResult(sessionId, target, ex.Message, false);
                        failed.FileCount = plan.FileCount;
                        failed.TotalBytes = plan.TotalBytes;
                        failed.ElapsedMs = stopwatch.ElapsedMilliseconds;
                        failed.PeakSpeed = peak;
                        return failed;
                    }
                }

                var doneHeader = new byte[WarpConstants.HeaderSize];
                using (var doneCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                using (WarpFraming.BindSocketCancellation(controlSocket, doneCts.Token))
                {
                    doneCts.CancelAfter(180000);
                    var doneToken = doneCts.Token;
                    TransferDone done = null;
                    try
                    {
                        if (await WarpFraming.ReadFrameHeaderAsync(controlStream, doneHeader, doneToken).ConfigureAwait(false))
                        {
                            var doneCmd = WarpFraming.GetCommand(doneHeader);
                            int doneLen = WarpFraming.GetPayloadLength(doneHeader);
                            if (doneCmd == WarpCommand.Done)
                            {
                                done = await WarpFraming.ReadJsonPayloadAsync<TransferDone>(controlStream, doneLen, doneToken).ConfigureAwait(false);
                            }
                            else if (doneCmd == WarpCommand.Cancel)
                            {
                                var cancel = await WarpFraming.ReadJsonPayloadAsync<CancelPayload>(controlStream, doneLen, doneToken).ConfigureAwait(false);
                                return FailResult(sessionId, target, cancel?.Reason ?? "对方已取消", false);
                            }
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        ct.ThrowIfCancellationRequested();
                        throw new TimeoutException("等待对方确认完成超时");
                    }
                    stopwatch.Stop();
                    long elapsedMs = done != null && done.ElapsedMs > 0 ? done.ElapsedMs : stopwatch.ElapsedMilliseconds;
                    double elapsedSec = Math.Max(0.001, elapsedMs / 1000.0);
                    bool success = done != null && done.Success;
                    string error = done?.Error;
                    if (done == null && string.IsNullOrEmpty(error)) error = "未收到接收端完成确认";
                    ReportProgress(onProgress, new TransferProgressSnapshot
                    {
                        SessionId = sessionId,
                        PeerInstanceId = target.InstanceId,
                        PeerName = target.DeviceName,
                        IsSending = true,
                        BytesTransferred = success ? plan.TotalBytes : Volatile.Read(ref counters.BytesSent),
                        TotalBytes = plan.TotalBytes,
                        SpeedBytesPerSec = plan.TotalBytes / elapsedSec,
                        PeakBytesPerSec = peak,
                        ElapsedMs = elapsedMs,
                        FilesTotal = plan.FileCount,
                        State = success ? TransferState.Completed : TransferState.Failed,
                        Message = error
                    });
                    return new TransferSessionResult
                    {
                        SessionId = sessionId,
                        PeerInstanceId = target.InstanceId,
                        PeerName = target.DeviceName,
                        IsSending = true,
                        Success = success,
                        Error = error,
                        FileCount = plan.FileCount,
                        TotalBytes = plan.TotalBytes,
                        ElapsedMs = elapsedMs,
                        AverageSpeed = plan.TotalBytes / elapsedSec,
                        PeakSpeed = peak >= counters.PeakSpeed ? peak : counters.PeakSpeed,
                        IsClipboard = false
                    };
                }
            }
            catch (OperationCanceledException)
            {
                await TrySendCancelAsync(controlStream, sessionId, "用户已取消").ConfigureAwait(false);
                ReportProgress(onProgress, new TransferProgressSnapshot
                {
                    SessionId = sessionId,
                    PeerInstanceId = target.InstanceId,
                    PeerName = target.DeviceName,
                    IsSending = true,
                    BytesTransferred = Interlocked.Read(ref counters.BytesSent),
                    TotalBytes = plan.TotalBytes,
                    FilesTotal = plan.FileCount,
                    ElapsedMs = stopwatch.ElapsedMilliseconds,
                    State = TransferState.Canceled,
                    Message = "发送已取消"
                });
                return new TransferSessionResult
                {
                    SessionId = sessionId,
                    PeerInstanceId = target.InstanceId,
                    PeerName = target.DeviceName,
                    IsSending = true,
                    Success = false,
                    Canceled = true,
                    Error = "发送已取消",
                    FileCount = plan.FileCount,
                    TotalBytes = plan.TotalBytes,
                    ElapsedMs = stopwatch.ElapsedMilliseconds,
                    PeakSpeed = peak
                };
            }
            catch (Exception ex)
            {
                await TrySendCancelAsync(controlStream, sessionId, ex.Message).ConfigureAwait(false);
                ReportProgress(onProgress, new TransferProgressSnapshot
                {
                    SessionId = sessionId,
                    PeerInstanceId = target.InstanceId,
                    PeerName = target.DeviceName,
                    IsSending = true,
                    BytesTransferred = Interlocked.Read(ref counters.BytesSent),
                    TotalBytes = plan.TotalBytes,
                    FilesTotal = plan.FileCount,
                    ElapsedMs = stopwatch.ElapsedMilliseconds,
                    State = TransferState.Failed,
                    Message = ex.Message
                });
                var failed = FailResult(sessionId, target, ex.Message, false);
                failed.FileCount = plan.FileCount;
                failed.TotalBytes = plan.TotalBytes;
                failed.ElapsedMs = stopwatch.ElapsedMilliseconds;
                failed.PeakSpeed = peak;
                return failed;
            }
            finally
            {
                if (controlStream != null)
                {
                    try { controlStream.Dispose(); } catch { }
                }
                if (controlSocket != null)
                {
                    try { controlSocket.Dispose(); } catch { }
                }
            }
        }

        private static void ReportProgress(Action<TransferProgressSnapshot> callback, TransferProgressSnapshot snapshot)
        {
            if (callback == null) return;
            try { callback(snapshot); } catch { }
        }

        private static async Task TrySendCancelAsync(NetworkStream stream, string sessionId, string reason)
        {
            if (stream == null) return;
            try
            {
                using (var cts = new CancellationTokenSource(500))
                {
                    await WarpFraming.WriteJsonFrameAsync(stream, WarpCommand.Cancel, new CancelPayload
                    {
                        SessionId = sessionId,
                        Reason = reason
                    }, cts.Token).ConfigureAwait(false);
                }
            }
            catch { }
        }

        private async Task StripeWorkerAsync(PeerNode target, TransferAccept accept, int workerIndex, ConcurrentQueue<StripeTask> queue, SendCounters counters, CancellationToken ct)
        {
            var socket = await ConnectAsync(target.BestIp, target.TcpPort, ct).ConfigureAwait(false);
            try
            {
                using (WarpFraming.BindSocketCancellation(socket, ct))
                using (var stream = new NetworkStream(socket, true))
                {
                    await WarpFraming.WriteJsonFrameAsync(stream, WarpCommand.StripeOpen, new StripeOpenAuth
                    {
                        SessionId = accept.SessionId,
                        Token = accept.Token,
                        WorkerIndex = workerIndex
                    }, ct).ConfigureAwait(false);

                    var handles = new Dictionary<int, FileStream>();
                    try
                    {
                        while (queue.TryDequeue(out var task))
                        {
                            ct.ThrowIfCancellationRequested();
                            int fileId = task.File.FileId;
                            if (!handles.TryGetValue(fileId, out var fs))
                            {
                                fs = new FileStream(task.File.SourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, FileOptions.SequentialScan);
                                handles[fileId] = fs;
                            }
                            byte[] buffer = _pool.Rent();
                            try
                            {
                                fs.Seek(task.Offset, SeekOrigin.Begin);
                                ReadFileExact(fs, buffer, task.Length);
                                ulong hash = XxHash64.Compute(buffer, 0, task.Length);
                                var stripeHeader = new byte[WarpConstants.StripeHeaderSize];
                                WarpFraming.WriteInt32(stripeHeader, 0, fileId);
                                WarpFraming.WriteInt64(stripeHeader, 4, task.Offset);
                                WarpFraming.WriteInt32(stripeHeader, 12, task.Length);
                                WarpFraming.WriteUInt64(stripeHeader, 16, hash);
                                WarpFraming.WriteInt32(stripeHeader, 24, 0);
                                var frameHeader = WarpFraming.BuildHeader(WarpCommand.StripeChunk, WarpConstants.StripeHeaderSize + task.Length);
                                await stream.WriteAsync(frameHeader, 0, WarpConstants.HeaderSize, ct).ConfigureAwait(false);
                                await stream.WriteAsync(stripeHeader, 0, WarpConstants.StripeHeaderSize, ct).ConfigureAwait(false);
                                await stream.WriteAsync(buffer, 0, task.Length, ct).ConfigureAwait(false);
                                Interlocked.Add(ref counters.BytesSent, task.Length);
                            }
                            finally
                            {
                                _pool.Return(buffer);
                            }
                        }
                    }
                    finally
                    {
                        foreach (var kv in handles)
                        {
                            try { kv.Value.Dispose(); } catch { }
                        }
                    }
                }
            }
            finally
            {
                try { socket.Dispose(); } catch { }
            }
        }

        private async Task SmallWorkerAsync(PeerNode target, TransferAccept accept, List<OfferFileEntry> smallFiles, SendCounters counters, CancellationToken ct)
        {
            var socket = await ConnectAsync(target.BestIp, target.TcpPort, ct).ConfigureAwait(false);
            try
            {
                using (WarpFraming.BindSocketCancellation(socket, ct))
                using (var stream = new NetworkStream(socket, true))
                {
                    await WarpFraming.WriteJsonFrameAsync(stream, WarpCommand.SmallStreamOpen, new SmallStreamOpenAuth
                    {
                        SessionId = accept.SessionId,
                        Token = accept.Token
                    }, ct).ConfigureAwait(false);

                    byte[] buffer = _pool.Rent();
                    try
                    {
                        foreach (var file in smallFiles)
                        {
                            ct.ThrowIfCancellationRequested();
                            int size = checked((int)file.Size);
                            ulong hash;
                            if (size == 0)
                            {
                                hash = XxHash64.Compute(buffer, 0, 0);
                                var smallHeader = new byte[WarpConstants.SmallHeaderSize];
                                WarpFraming.WriteInt32(smallHeader, 0, file.FileId);
                                WarpFraming.WriteInt64(smallHeader, 4, 0);
                                WarpFraming.WriteUInt64(smallHeader, 12, hash);
                                var frameHeader = WarpFraming.BuildHeader(WarpCommand.SmallFileFrame, WarpConstants.SmallHeaderSize);
                                await stream.WriteAsync(frameHeader, 0, WarpConstants.HeaderSize, ct).ConfigureAwait(false);
                                await stream.WriteAsync(smallHeader, 0, WarpConstants.SmallHeaderSize, ct).ConfigureAwait(false);
                            }
                            else if (size <= FixedBufferPool.BlockSize)
                            {
                                using (var fs = new FileStream(file.SourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, FileOptions.SequentialScan))
                                {
                                    ReadFileExact(fs, buffer, size);
                                }
                                hash = XxHash64.Compute(buffer, 0, size);
                                var smallHeader = new byte[WarpConstants.SmallHeaderSize];
                                WarpFraming.WriteInt32(smallHeader, 0, file.FileId);
                                WarpFraming.WriteInt64(smallHeader, 4, size);
                                WarpFraming.WriteUInt64(smallHeader, 12, hash);
                                var frameHeader = WarpFraming.BuildHeader(WarpCommand.SmallFileFrame, WarpConstants.SmallHeaderSize + size);
                                await stream.WriteAsync(frameHeader, 0, WarpConstants.HeaderSize, ct).ConfigureAwait(false);
                                await stream.WriteAsync(smallHeader, 0, WarpConstants.SmallHeaderSize, ct).ConfigureAwait(false);
                                await stream.WriteAsync(buffer, 0, size, ct).ConfigureAwait(false);
                                Interlocked.Add(ref counters.BytesSent, size);
                            }
                            else
                            {
                                using (var fs = new FileStream(file.SourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, FileOptions.SequentialScan))
                                {
                                    var state = new XxHash64State();
                                    int remaining = size;
                                    while (remaining > 0)
                                    {
                                        int take = Math.Min(remaining, FixedBufferPool.BlockSize);
                                        ReadFileExact(fs, buffer, take);
                                        state.Update(buffer, 0, take);
                                        remaining -= take;
                                    }
                                    hash = state.FinalizeHash();
                                    fs.Seek(0, SeekOrigin.Begin);
                                    var smallHeader = new byte[WarpConstants.SmallHeaderSize];
                                    WarpFraming.WriteInt32(smallHeader, 0, file.FileId);
                                    WarpFraming.WriteInt64(smallHeader, 4, size);
                                    WarpFraming.WriteUInt64(smallHeader, 12, hash);
                                    var frameHeader = WarpFraming.BuildHeader(WarpCommand.SmallFileFrame, WarpConstants.SmallHeaderSize + size);
                                    await stream.WriteAsync(frameHeader, 0, WarpConstants.HeaderSize, ct).ConfigureAwait(false);
                                    await stream.WriteAsync(smallHeader, 0, WarpConstants.SmallHeaderSize, ct).ConfigureAwait(false);
                                    remaining = size;
                                    while (remaining > 0)
                                    {
                                        ct.ThrowIfCancellationRequested();
                                        int take = Math.Min(remaining, FixedBufferPool.BlockSize);
                                        ReadFileExact(fs, buffer, take);
                                        await stream.WriteAsync(buffer, 0, take, ct).ConfigureAwait(false);
                                        Interlocked.Add(ref counters.BytesSent, take);
                                        remaining -= take;
                                    }
                                }
                            }
                        }
                    }
                    finally
                    {
                        _pool.Return(buffer);
                    }
                }
            }
            finally
            {
                try { socket.Dispose(); } catch { }
            }
        }

        private static void ReadFileExact(FileStream fs, byte[] buffer, int count)
        {
            int read = 0;
            while (read < count)
            {
                int n = fs.Read(buffer, read, count - read);
                if (n <= 0) throw new EndOfStreamException("源文件读取不完整");
                read += n;
            }
        }

        public Task<TransferSessionResult> SendClipboardTextAsync(PeerNode target, string text, CancellationToken ct)
        {
            return SendClipboardTextAsync(target, text, null, ct);
        }

        public async Task<TransferSessionResult> SendClipboardTextAsync(PeerNode target, string text, Action<TransferProgressSnapshot> onProgress, CancellationToken ct)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            string sessionId = Guid.NewGuid().ToString("N");
            var offer = new TransferOffer
            {
                SessionId = sessionId,
                SenderInstanceId = _instanceId,
                SenderDeviceId = _deviceId,
                SenderName = _deviceName,
                TotalBytes = 0,
                FileCount = 0,
                RecommendedStreams = 1,
                IsClipboard = true,
                ClipboardText = text ?? string.Empty,
                Files = new List<OfferFileEntry>()
            };
            Socket controlSocket = null;
            NetworkStream controlStream = null;
            var stopwatch = Stopwatch.StartNew();
            try
            {
                controlSocket = await ConnectAsync(target.BestIp, target.TcpPort, ct).ConfigureAwait(false);
                controlStream = new NetworkStream(controlSocket, true);
                using (WarpFraming.BindSocketCancellation(controlSocket, ct))
                {
                    ReportProgress(onProgress, new TransferProgressSnapshot
                    {
                        SessionId = sessionId,
                        PeerInstanceId = target.InstanceId,
                        PeerName = target.DeviceName,
                        IsSending = true,
                        State = TransferState.WaitingForAccept,
                        Message = "等待对方允许..."
                    });
                    await WarpFraming.WriteJsonFrameAsync(controlStream, WarpCommand.Offer, offer, ct).ConfigureAwait(false);
                    var header = new byte[WarpConstants.HeaderSize];
                    if (!await WarpFraming.ReadFrameHeaderAsync(controlStream, header, ct).ConfigureAwait(false))
                        return FailResult(sessionId, target, "对方已断开连接", false);
                    var replyCmd = WarpFraming.GetCommand(header);
                    int replyLen = WarpFraming.GetPayloadLength(header);
                    if (replyCmd == WarpCommand.Reject)
                    {
                        var reject = await WarpFraming.ReadJsonPayloadAsync<TransferReject>(controlStream, replyLen, ct).ConfigureAwait(false);
                        return FailResult(sessionId, target, string.IsNullOrWhiteSpace(reject?.Reason) ? "对方已拒绝" : reject.Reason, true);
                    }
                    if (replyCmd != WarpCommand.Accept)
                        return FailResult(sessionId, target, "对方响应异常", false);
                    var accept = await WarpFraming.ReadJsonPayloadAsync<TransferAccept>(controlStream, replyLen, ct).ConfigureAwait(false);
                    if (accept == null || !string.Equals(accept.SessionId, sessionId, StringComparison.OrdinalIgnoreCase))
                        return FailResult(sessionId, target, "对方授权信息无效", false);

                    var doneHeader = new byte[WarpConstants.HeaderSize];
                    if (!await WarpFraming.ReadFrameHeaderAsync(controlStream, doneHeader, ct).ConfigureAwait(false))
                        return FailResult(sessionId, target, "对方已断开连接", false);
                    var doneCmd = WarpFraming.GetCommand(doneHeader);
                    int doneLen = WarpFraming.GetPayloadLength(doneHeader);
                    TransferDone done = null;
                    if (doneCmd == WarpCommand.Done)
                        done = await WarpFraming.ReadJsonPayloadAsync<TransferDone>(controlStream, doneLen, ct).ConfigureAwait(false);
                    stopwatch.Stop();
                    long elapsedMs = done != null && done.ElapsedMs > 0 ? done.ElapsedMs : stopwatch.ElapsedMilliseconds;
                    bool success = done != null && done.Success;
                    string error = done?.Error;
                    ReportProgress(onProgress, new TransferProgressSnapshot
                    {
                        SessionId = sessionId,
                        PeerInstanceId = target.InstanceId,
                        PeerName = target.DeviceName,
                        IsSending = true,
                        TotalBytes = 0,
                        FilesTotal = 0,
                        ElapsedMs = elapsedMs,
                        State = success ? TransferState.Completed : TransferState.Failed,
                        Message = error
                    });
                    return new TransferSessionResult
                    {
                        SessionId = sessionId,
                        PeerInstanceId = target.InstanceId,
                        PeerName = target.DeviceName,
                        IsSending = true,
                        Success = success,
                        Error = error,
                        ElapsedMs = elapsedMs,
                        IsClipboard = true
                    };
                }
            }
            catch (OperationCanceledException)
            {
                await TrySendCancelAsync(controlStream, sessionId, "用户已取消").ConfigureAwait(false);
                return new TransferSessionResult
                {
                    SessionId = sessionId,
                    PeerInstanceId = target.InstanceId,
                    PeerName = target.DeviceName,
                    IsSending = true,
                    Success = false,
                    Canceled = true,
                    Error = "发送已取消",
                    IsClipboard = true
                };
            }
            catch (Exception ex)
            {
                await TrySendCancelAsync(controlStream, sessionId, ex.Message).ConfigureAwait(false);
                return FailResult(sessionId, target, ex.Message, false);
            }
            finally
            {
                if (controlStream != null) { try { controlStream.Dispose(); } catch { } }
                if (controlSocket != null) { try { controlSocket.Dispose(); } catch { } }
            }
        }
    }
}
