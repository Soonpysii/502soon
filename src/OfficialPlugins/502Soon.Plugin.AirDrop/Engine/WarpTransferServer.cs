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
    internal sealed class IncomingFilePlan
    {
        public int FileId;
        public string RelativePath;
        public string FinalPath;
        public string PartPath;
        public long Size;
        public long ReceivedBytes;
        public int DoneFlag;
        public int TotalChunks;
        public int CompletedChunks;
        public int[] ChunkFlags;
    }

    internal sealed class IncomingSessionState
    {
        private readonly FixedBufferPool _pool;
        private readonly WarpTransferServer _server;
        private readonly ConcurrentDictionary<FileStream, byte> _openStreams = new ConcurrentDictionary<FileStream, byte>();
        private readonly ConcurrentDictionary<Socket, byte> _workerSockets = new ConcurrentDictionary<Socket, byte>();
        private readonly Dictionary<int, IncomingFilePlan> _plans = new Dictionary<int, IncomingFilePlan>();
        private readonly TaskCompletionSource<bool> _completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly CancellationTokenSource _ioCts = new CancellationTokenSource();
        private readonly Stopwatch _stopwatch = new Stopwatch();
        private readonly object _progressLock = new object();
        private readonly object _workerLock = new object();
        private TaskCompletionSource<bool> _workersDrained;
        private int _activeWorkers;
        private long _receivedBytes;
        private int _completedFiles;
        private long _lastEmitTick;
        private long _lastSampleTick;
        private long _lastSampleBytes;
        private double _peakSpeed;
        private int _aborted;
        private int _finalizing;

        public IncomingSessionState(WarpTransferServer server, FixedBufferPool pool, TransferOffer offer, string token, string saveDirectory)
        {
            _server = server;
            _pool = pool;
            Offer = offer;
            Token = token;
            SaveDirectory = saveDirectory;
            _lastSampleTick = Stopwatch.GetTimestamp();
        }

        public TransferOffer Offer { get; }
        public string Token { get; }
        public string SaveDirectory { get; }
        public string Fault { get; private set; }
        public bool Canceled { get; private set; }
        public Task<bool> Completion => _completion.Task;
        public CancellationToken TokenIo => _ioCts.Token;
        public bool IsAborted => Volatile.Read(ref _aborted) != 0;
        public bool IsFinalizing => Volatile.Read(ref _finalizing) != 0;
        public bool IsActiveSession => !_completion.Task.IsCompleted;
        public int FileCount => _plans.Count;
        public long ExpectedBytes { get; private set; }

        public void BeginTransfer()
        {
            _stopwatch.Start();
            _lastSampleTick = Stopwatch.GetTimestamp();
        }

        public void AddPlan(IncomingFilePlan plan)
        {
            _plans[plan.FileId] = plan;
            ExpectedBytes += plan.Size;
        }

        public bool TryGetPlan(int fileId, out IncomingFilePlan plan)
        {
            return _plans.TryGetValue(fileId, out plan);
        }

        public IEnumerable<IncomingFilePlan> Plans => _plans.Values;

        public void RegisterStream(FileStream fs)
        {
            _openStreams[fs] = 1;
        }

        public void UnregisterStream(FileStream fs)
        {
            _openStreams.TryRemove(fs, out _);
        }

        public bool TryEnterWorker(Socket socket)
        {
            lock (_workerLock)
            {
                if (IsAborted || IsFinalizing) return false;
                _activeWorkers++;
            }
            if (socket != null) _workerSockets[socket] = 1;
            return true;
        }

        public void ExitWorker(Socket socket)
        {
            if (socket != null) _workerSockets.TryRemove(socket, out _);
            TaskCompletionSource<bool> toComplete = null;
            lock (_workerLock)
            {
                _activeWorkers--;
                if (_activeWorkers <= 0)
                {
                    _activeWorkers = 0;
                    toComplete = _workersDrained;
                }
            }
            toComplete?.TrySetResult(true);
        }

        public void CloseWorkerSockets()
        {
            foreach (var kv in _workerSockets)
            {
                var sock = kv.Key;
                try { sock.Close(); } catch { }
                _workerSockets.TryRemove(sock, out _);
            }
        }

        public async Task DrainWorkersAsync(int timeoutMs)
        {
            Interlocked.Exchange(ref _finalizing, 1);
            CancelWorkerIo();
            CloseWorkerSockets();
            Task waitTask = null;
            lock (_workerLock)
            {
                if (_activeWorkers > 0)
                {
                    if (_workersDrained == null)
                        _workersDrained = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    waitTask = _workersDrained.Task;
                }
            }
            if (waitTask != null)
            {
                await Task.WhenAny(waitTask, Task.Delay(timeoutMs)).ConfigureAwait(false);
            }
        }

        public void WriteStripeChunk(int fileId, long offset, byte[] buffer, int length, Dictionary<int, FileStream> localHandles)
        {
            if (IsAborted || IsFinalizing) throw new OperationCanceledException();
            if (!_plans.TryGetValue(fileId, out var plan)) throw new InvalidDataException("未知文件编号");
            if (plan.ChunkFlags == null || plan.TotalChunks <= 0) throw new InvalidDataException("文件不支持分片写入");
            if (offset < 0 || length <= 0 || offset + length > plan.Size) throw new InvalidDataException("分片偏移越界");
            if (offset % WarpConstants.ChunkSize != 0) throw new InvalidDataException("分片偏移未对齐");
            int expectedLength = (int)Math.Min(WarpConstants.ChunkSize, plan.Size - offset);
            if (length != expectedLength) throw new InvalidDataException("分片长度与边界不符");
            long chunkIndexLong = offset / WarpConstants.ChunkSize;
            if (chunkIndexLong < 0 || chunkIndexLong >= plan.ChunkFlags.Length) throw new InvalidDataException("分片索引越界");
            int chunkIndex = (int)chunkIndexLong;
            if (Interlocked.CompareExchange(ref plan.ChunkFlags[chunkIndex], 1, 0) != 0)
                throw new InvalidDataException("分片重复发送");
            if (!localHandles.TryGetValue(fileId, out var fs))
            {
                fs = new FileStream(plan.PartPath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite, 65536, FileOptions.None);
                localHandles[fileId] = fs;
                RegisterStream(fs);
            }
            fs.Seek(offset, SeekOrigin.Begin);
            fs.Write(buffer, 0, length);
        }

        public void OnStripeBytesWritten(IncomingFilePlan plan, int length)
        {
            long now = Interlocked.Add(ref plan.ReceivedBytes, length);
            if (now > plan.Size) throw new InvalidDataException("文件接收字节溢出");
            int doneChunks = Interlocked.Increment(ref plan.CompletedChunks);
            Interlocked.Add(ref _receivedBytes, length);
            if (doneChunks == plan.TotalChunks && now == plan.Size && Interlocked.Exchange(ref plan.DoneFlag, 1) == 0)
            {
                Interlocked.Increment(ref _completedFiles);
            }
            TryComplete();
            UpdateProgress(false);
        }

        public bool MarkSmallFileCompleted(IncomingFilePlan plan, long size)
        {
            if (plan == null) return false;
            if (Interlocked.Exchange(ref plan.DoneFlag, 1) != 0) return false;
            Interlocked.Exchange(ref plan.ReceivedBytes, size);
            Interlocked.Add(ref _receivedBytes, size);
            Interlocked.Increment(ref _completedFiles);
            TryComplete();
            UpdateProgress(false);
            return true;
        }

        public void RaiseProgressForce(TransferState state, string message)
        {
            UpdateProgressInternal(true, state, message);
        }

        private void TryComplete()
        {
            if (IsAborted) return;
            if (_completedFiles >= _plans.Count && Interlocked.Read(ref _receivedBytes) >= ExpectedBytes)
            {
                _completion.TrySetResult(true);
            }
        }

        public void MarkCompletedImmediately()
        {
            _completion.TrySetResult(true);
        }

        public void Fail(string error)
        {
            if (Fault == null) Fault = string.IsNullOrWhiteSpace(error) ? "传输失败" : error;
            _completion.TrySetResult(false);
        }

        public void MarkCanceled(string reason)
        {
            Canceled = true;
            if (Fault == null) Fault = string.IsNullOrWhiteSpace(reason) ? "传输已取消" : reason;
            _completion.TrySetResult(false);
        }

        public void CancelWorkerIo()
        {
            try { _ioCts.Cancel(); } catch { }
        }

        public void CloseAllStreams()
        {
            foreach (var kv in _openStreams)
            {
                var fs = kv.Key;
                try { fs.Flush(); } catch { }
                try { fs.Dispose(); } catch { }
                _openStreams.TryRemove(fs, out _);
            }
        }

        public void AbortAndCleanup(string reason, bool canceled)
        {
            if (Interlocked.Exchange(ref _aborted, 1) != 0) return;
            if (canceled) Canceled = true;
            if (Fault == null) Fault = reason;
            CancelWorkerIo();
            CloseWorkerSockets();
            CloseAllStreams();
            CleanupParts();
            _completion.TrySetResult(false);
        }

        public async Task AbortAndCleanupAsync(string reason, bool canceled)
        {
            if (Interlocked.Exchange(ref _aborted, 1) != 0) return;
            if (canceled) Canceled = true;
            if (Fault == null) Fault = reason;
            await DrainWorkersAsync(2000).ConfigureAwait(false);
            CloseAllStreams();
            CleanupParts();
            _completion.TrySetResult(false);
        }

        public void CleanupParts()
        {
            foreach (var plan in _plans.Values)
            {
                if (string.IsNullOrEmpty(plan.PartPath)) continue;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    try
                    {
                        if (!File.Exists(plan.PartPath)) break;
                        File.Delete(plan.PartPath);
                        break;
                    }
                    catch
                    {
                        if (attempt < 2) Thread.Sleep(30);
                    }
                }
            }
        }

        public bool FinalizeFiles(out string error)
        {
            error = null;
            Interlocked.Exchange(ref _finalizing, 1);
            CloseAllStreams();
            try
            {
                foreach (var plan in _plans.Values)
                {
                    if (!File.Exists(plan.PartPath))
                    {
                        if (plan.Size == 0) File.WriteAllBytes(plan.PartPath, Array.Empty<byte>());
                        else throw new FileNotFoundException("临时分片文件缺失");
                    }
                    lock (WarpTransferServer.FinalizeSync)
                    {
                        string target = plan.FinalPath;
                        if (File.Exists(target) || Directory.Exists(target))
                            target = SafePathSanitizer.EnsureUniquePath(target);
                        File.Move(plan.PartPath, target);
                        plan.FinalPath = target;
                    }
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                CleanupParts();
                return false;
            }
            _stopwatch.Stop();
            return true;
        }

        private void UpdateProgress(bool force)
        {
            UpdateProgressInternal(force, TransferState.Transferring, null);
        }

        private void UpdateProgressInternal(bool force, TransferState state, string message)
        {
            long nowTick = Stopwatch.GetTimestamp();
            long prevEmit = Interlocked.Read(ref _lastEmitTick);
            if (!force)
            {
                double sinceEmit = (nowTick - prevEmit) / (double)Stopwatch.Frequency;
                if (sinceEmit < 0.4) return;
            }
            if (Interlocked.CompareExchange(ref _lastEmitTick, nowTick, prevEmit) != prevEmit) return;

            TransferProgressSnapshot snapshot;
            lock (_progressLock)
            {
                long bytes = Interlocked.Read(ref _receivedBytes);
                double dt = (nowTick - _lastSampleTick) / (double)Stopwatch.Frequency;
                double inst = dt > 0.0001 ? (bytes - _lastSampleBytes) / dt : 0;
                if (inst < 0) inst = 0;
                if (inst > _peakSpeed) _peakSpeed = inst;
                _lastSampleTick = nowTick;
                _lastSampleBytes = bytes;
                double elapsed = _stopwatch.Elapsed.TotalSeconds;
                double avg = elapsed > 0.0001 ? bytes / elapsed : 0;
                double speed = state == TransferState.Completed ? avg : (inst > 0 ? inst : avg);
                double eta = speed > 1 ? Math.Max(0, (ExpectedBytes - bytes) / speed) : 0;
                snapshot = new TransferProgressSnapshot
                {
                    SessionId = Offer.SessionId,
                    PeerInstanceId = Offer.SenderInstanceId,
                    PeerName = Offer.SenderName,
                    IsSending = false,
                    BytesTransferred = bytes,
                    TotalBytes = ExpectedBytes,
                    SpeedBytesPerSec = speed,
                    PeakBytesPerSec = _peakSpeed,
                    ElapsedMs = (long)_stopwatch.ElapsedMilliseconds,
                    EtaSeconds = eta,
                    FilesTotal = _plans.Count,
                    State = state,
                    Message = message
                };
            }
            _server.RaiseProgress(snapshot);
        }

        public double PeakSpeed
        {
            get { lock (_progressLock) { return _peakSpeed; } }
        }

        public long ElapsedMs => _stopwatch.ElapsedMilliseconds;

        public List<string> GetFinalPaths()
        {
            return _plans.Values.OrderBy(p => p.FileId).Select(p => p.FinalPath).Where(p => !string.IsNullOrEmpty(p)).ToList();
        }
    }

    public sealed class WarpTransferServer : IDisposable
    {
        internal static readonly object FinalizeSync = new object();
        private readonly FixedBufferPool _pool = new FixedBufferPool(24);
        private readonly ConcurrentDictionary<string, IncomingSessionState> _sessions =
            new ConcurrentDictionary<string, IncomingSessionState>(StringComparer.OrdinalIgnoreCase);
        private readonly string _instanceId;
        private readonly string _deviceName;
        private Socket _listener;
        private Thread _acceptThread;
        private CancellationTokenSource _cts;
        private int _listeningPort;
        private int _pendingOffers;
        private bool _disposed;

        public event Action<IncomingOfferEventArgs> OfferReceived;
        public event Action<TransferProgressSnapshot> ProgressChanged;
        public event Action<TransferSessionResult> SessionCompleted;

        public Func<PeerBeacon> BeaconProvider { get; set; }
        public int ListeningPort => _listeningPort;
        public bool IsRunning => _cts != null;
        public bool HasActiveTransfers
        {
            get
            {
                return Volatile.Read(ref _pendingOffers) > 0 || _sessions.Values.Any(s => s.IsActiveSession);
            }
        }

        public WarpTransferServer(string instanceId, string deviceName)
        {
            _instanceId = instanceId;
            _deviceName = deviceName ?? Environment.MachineName;
        }

        public int Start()
        {
            if (_cts != null) return _listeningPort;
            _disposed = false;
            _cts = new CancellationTokenSource();
            Socket bound = null;
            int chosenPort = 0;
            for (int port = WarpConstants.DefaultTransferPort; port <= WarpConstants.MaxTransferPort; port++)
            {
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    socket.ExclusiveAddressUse = true;
                    socket.Bind(new IPEndPoint(IPAddress.Any, port));
                    socket.Listen(64);
                    bound = socket;
                    chosenPort = port;
                    break;
                }
                catch (SocketException)
                {
                    try { socket.Close(); } catch { }
                }
            }
            if (bound == null)
            {
                _cts.Dispose();
                _cts = null;
                throw new InvalidOperationException("无法分配监听端口（" + WarpConstants.DefaultTransferPort + "-" + WarpConstants.MaxTransferPort + " 均被占用）");
            }
            _listener = bound;
            _listeningPort = chosenPort;
            _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "AirDropTcpAccept" };
            _acceptThread.Start();
            return chosenPort;
        }

        public void Stop()
        {
            var cts = _cts;
            _cts = null;
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
            }
            var listener = _listener;
            _listener = null;
            if (listener != null)
            {
                try { listener.Close(); } catch { }
                try { listener.Dispose(); } catch { }
            }
            foreach (var kv in _sessions)
            {
                try { kv.Value.AbortAndCleanup("窗口已关闭，传输已取消", true); } catch { }
            }
            _sessions.Clear();
            cts?.Dispose();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
        }

        private void AcceptLoop()
        {
            while (_cts != null && !_cts.IsCancellationRequested)
            {
                Socket client = null;
                try
                {
                    client = _listener.Accept();
                }
                catch (SocketException)
                {
                    if (_cts == null || _cts.IsCancellationRequested) break;
                    continue;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch
                {
                    break;
                }
                if (client == null) continue;
                var captured = client;
                Task.Run(() => HandleClientAsync(captured));
            }
        }

        internal void RaiseProgress(TransferProgressSnapshot snapshot)
        {
            try { ProgressChanged?.Invoke(snapshot); } catch { }
        }

        internal void RaiseCompleted(TransferSessionResult result)
        {
            try { SessionCompleted?.Invoke(result); } catch { }
        }

        private async Task HandleClientAsync(Socket socket)
        {
            try
            {
                WarpFraming.ConfigureHighThroughputSocket(socket);
                string remoteIp = "0.0.0.0";
                try
                {
                    if (socket.RemoteEndPoint is IPEndPoint rep) remoteIp = rep.Address.ToString();
                }
                catch { }

                using (socket)
                using (var stream = new NetworkStream(socket, true))
                {
                    var header = new byte[WarpConstants.HeaderSize];
                    var ct = _cts != null ? _cts.Token : CancellationToken.None;
                    using (WarpFraming.BindSocketCancellation(socket, ct))
                    {
                        if (!await WarpFraming.ReadFrameHeaderAsync(stream, header, ct).ConfigureAwait(false)) return;
                        var command = WarpFraming.GetCommand(header);
                        int length = WarpFraming.GetPayloadLength(header);

                        if (command == WarpCommand.PingProbe)
                        {
                            if (length > 0) await WarpFraming.ReadPayloadAsync(stream, length, ct).ConfigureAwait(false);
                            var beacon = BuildBeaconSafe();
                            await WarpFraming.WriteJsonFrameAsync(stream, WarpCommand.PongProbe, beacon, ct).ConfigureAwait(false);
                            return;
                        }

                        if (command == WarpCommand.Offer)
                        {
                            var offer = await WarpFraming.ReadJsonPayloadAsync<TransferOffer>(stream, length, ct).ConfigureAwait(false);
                            await HandleOfferAsync(stream, offer, remoteIp, ct).ConfigureAwait(false);
                            return;
                        }

                        if (command == WarpCommand.StripeOpen)
                        {
                            var auth = await WarpFraming.ReadJsonPayloadAsync<StripeOpenAuth>(stream, length, ct).ConfigureAwait(false);
                            await HandleStripeAsync(socket, stream, auth, ct).ConfigureAwait(false);
                            return;
                        }

                        if (command == WarpCommand.SmallStreamOpen)
                        {
                            var auth = await WarpFraming.ReadJsonPayloadAsync<SmallStreamOpenAuth>(stream, length, ct).ConfigureAwait(false);
                            await HandleSmallStreamAsync(socket, stream, auth, ct).ConfigureAwait(false);
                        }
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
            catch (IOException) { }
            catch (SocketException) { }
            catch { }
        }

        private PeerBeacon BuildBeaconSafe()
        {
            try
            {
                var provider = BeaconProvider;
                if (provider != null)
                {
                    var beacon = provider();
                    if (beacon != null) return beacon;
                }
            }
            catch { }
            return new PeerBeacon
            {
                InstanceId = _instanceId,
                DeviceName = _deviceName,
                OsLabel = "Windows",
                TcpPort = _listeningPort,
                IsLeave = false,
                Endpoints = new List<PeerEndpointInfo>()
            };
        }

        private async Task HandleOfferAsync(NetworkStream stream, TransferOffer offer, string remoteIp, CancellationToken ct)
        {
            if (offer == null || string.IsNullOrWhiteSpace(offer.SessionId))
            {
                await SafeWriteRejectAsync(stream, offer?.SessionId, "请求格式无效", ct).ConfigureAwait(false);
                return;
            }

            var args = new IncomingOfferEventArgs(offer, remoteIp);
            Interlocked.Increment(ref _pendingOffers);
            OfferDecision decision;
            try
            {
                bool hasHandler = OfferReceived != null;
                if (!hasHandler)
                {
                    await SafeWriteRejectAsync(stream, offer.SessionId, "接收端未就绪", ct).ConfigureAwait(false);
                    return;
                }
                OfferReceived.Invoke(args);
                using (var delayCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    var delayTask = Task.Delay(60000, delayCts.Token);
                    var acceptWinner = await Task.WhenAny(args.Decision, delayTask).ConfigureAwait(false);
                    if (acceptWinner != args.Decision)
                    {
                        decision = OfferDecision.Reject("等待确认超时");
                    }
                    else
                    {
                        decision = await args.Decision.ConfigureAwait(false);
                        try { delayCts.Cancel(); } catch { }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                decision = OfferDecision.Reject("服务已停止");
            }
            finally
            {
                Interlocked.Decrement(ref _pendingOffers);
            }

            if (decision == null || !decision.Allow)
            {
                await SafeWriteRejectAsync(stream, offer.SessionId, decision?.Reason ?? "对方已拒绝", ct).ConfigureAwait(false);
                return;
            }

            string saveDir = decision.SaveDirectory;
            if (string.IsNullOrWhiteSpace(saveDir))
            {
                await SafeWriteRejectAsync(stream, offer.SessionId, "接收目录无效", ct).ConfigureAwait(false);
                return;
            }

            string token = Guid.NewGuid().ToString("N");
            var session = new IncomingSessionState(this, _pool, offer, token, saveDir);
            try
            {
                Directory.CreateDirectory(Path.GetFullPath(saveDir));
                var usedTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!offer.IsClipboard)
                {
                    if (offer.Files == null || offer.Files.Count == 0)
                    {
                        await SafeWriteRejectAsync(stream, offer.SessionId, "文件列表为空", ct).ConfigureAwait(false);
                        return;
                    }
                    foreach (var entry in offer.Files)
                    {
                        if (entry == null) continue;
                        if (entry.Size < 0) throw new InvalidDataException("文件大小非法");
                        if (session.TryGetPlan(entry.FileId, out _)) throw new InvalidDataException("文件编号重复");
                        string target = SafePathSanitizer.ResolveSafePath(saveDir, entry.RelativePath);
                        target = MakeUniqueTarget(target, usedTargets);
                        string parent = Path.GetDirectoryName(target);
                        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                        var plan = new IncomingFilePlan
                        {
                            FileId = entry.FileId,
                            RelativePath = entry.RelativePath,
                            FinalPath = target,
                            PartPath = target + "." + offer.SessionId + ".502soonpart",
                            Size = entry.Size
                        };
                        if (plan.Size >= WarpConstants.StripeThreshold)
                        {
                            int totalChunks = checked((int)((plan.Size + WarpConstants.ChunkSize - 1) / WarpConstants.ChunkSize));
                            plan.TotalChunks = totalChunks;
                            plan.ChunkFlags = new int[totalChunks];
                            using (var pre = new FileStream(plan.PartPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite, 65536, FileOptions.None))
                            {
                                pre.SetLength(plan.Size);
                            }
                        }
                        session.AddPlan(plan);
                    }
                    if (session.FileCount == 0)
                    {
                        await SafeWriteRejectAsync(stream, offer.SessionId, "文件列表为空", ct).ConfigureAwait(false);
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                session.CleanupParts();
                await SafeWriteRejectAsync(stream, offer.SessionId, "无法准备目标文件: " + ex.Message, ct).ConfigureAwait(false);
                return;
            }

            if (!_sessions.TryAdd(offer.SessionId, session))
            {
                session.CleanupParts();
                await SafeWriteRejectAsync(stream, offer.SessionId, "会话标识冲突", ct).ConfigureAwait(false);
                return;
            }

            int agreedStreams = offer.RecommendedStreams > 0 ? offer.RecommendedStreams : 2;
            if (agreedStreams < 2) agreedStreams = 2;
            if (agreedStreams > 8) agreedStreams = 8;
            if (offer.IsClipboard || !session.Plans.Any(p => p.Size >= WarpConstants.StripeThreshold))
                agreedStreams = Math.Min(agreedStreams, 1);

            var accept = new TransferAccept
            {
                SessionId = offer.SessionId,
                Token = token,
                AgreedStreams = Math.Max(1, agreedStreams),
                ChunkSize = WarpConstants.ChunkSize
            };

            try
            {
                await WarpFraming.WriteJsonFrameAsync(stream, WarpCommand.Accept, accept, ct).ConfigureAwait(false);
            }
            catch
            {
                _sessions.TryRemove(offer.SessionId, out _);
                session.AbortAndCleanup("发送 ACCEPT 失败", false);
                return;
            }

            session.BeginTransfer();

            if (offer.IsClipboard)
            {
                session.RaiseProgressForce(TransferState.Completed, null);
                var doneClip = new TransferDone
                {
                    SessionId = offer.SessionId,
                    Success = true,
                    VerifiedFiles = 0,
                    ElapsedMs = session.ElapsedMs,
                    Error = null
                };
                try { await WarpFraming.WriteJsonFrameAsync(stream, WarpCommand.Done, doneClip, ct).ConfigureAwait(false); } catch { }
                _sessions.TryRemove(offer.SessionId, out _);
                RaiseCompleted(new TransferSessionResult
                {
                    SessionId = offer.SessionId,
                    PeerInstanceId = offer.SenderInstanceId,
                    PeerName = offer.SenderName,
                    IsSending = false,
                    Success = true,
                    SaveDirectory = saveDir,
                    FileCount = 0,
                    TotalBytes = 0,
                    ElapsedMs = session.ElapsedMs,
                    IsClipboard = true,
                    ClipboardText = offer.ClipboardText
                });
                return;
            }

            session.RaiseProgressForce(TransferState.Transferring, null);

            var controlReadTask = ReadControlFrameAsync(stream, ct);
            var completedTask = session.Completion;
            var winner = await Task.WhenAny(completedTask, controlReadTask).ConfigureAwait(false);

            if (winner == completedTask)
            {
                bool ok = await completedTask.ConfigureAwait(false);
                if (ok)
                {
                    await session.DrainWorkersAsync(5000).ConfigureAwait(false);
                    string finalError;
                    bool finalized = session.FinalizeFiles(out finalError);
                    var done = new TransferDone
                    {
                        SessionId = offer.SessionId,
                        Success = finalized,
                        VerifiedFiles = finalized ? session.FileCount : 0,
                        ElapsedMs = session.ElapsedMs,
                        Error = finalError
                    };
                    try { await WarpFraming.WriteJsonFrameAsync(stream, WarpCommand.Done, done, ct).ConfigureAwait(false); } catch { }
                    session.RaiseProgressForce(finalized ? TransferState.Completed : TransferState.Failed, finalError);
                    _sessions.TryRemove(offer.SessionId, out _);
                    double elapsedSec = Math.Max(0.001, session.ElapsedMs / 1000.0);
                    RaiseCompleted(new TransferSessionResult
                    {
                        SessionId = offer.SessionId,
                        PeerInstanceId = offer.SenderInstanceId,
                        PeerName = offer.SenderName,
                        IsSending = false,
                        Success = finalized,
                        Error = finalError,
                        SaveDirectory = saveDir,
                        FileCount = session.FileCount,
                        TotalBytes = session.ExpectedBytes,
                        ElapsedMs = session.ElapsedMs,
                        AverageSpeed = session.ExpectedBytes / elapsedSec,
                        PeakSpeed = session.PeakSpeed,
                        IsClipboard = false,
                        FilePaths = finalized ? session.GetFinalPaths() : new List<string>()
                    });
                    return;
                }

                bool canceled = session.Canceled;
                string error = session.Fault ?? "接收失败";
                await session.AbortAndCleanupAsync(error, canceled).ConfigureAwait(false);
                var doneFail = new TransferDone
                {
                    SessionId = offer.SessionId,
                    Success = false,
                    VerifiedFiles = 0,
                    ElapsedMs = session.ElapsedMs,
                    Error = error
                };
                try { await WarpFraming.WriteJsonFrameAsync(stream, WarpCommand.Done, doneFail, ct).ConfigureAwait(false); } catch { }
                session.RaiseProgressForce(canceled ? TransferState.Canceled : TransferState.Failed, error);
                _sessions.TryRemove(offer.SessionId, out _);
                RaiseCompleted(new TransferSessionResult
                {
                    SessionId = offer.SessionId,
                    PeerInstanceId = offer.SenderInstanceId,
                    PeerName = offer.SenderName,
                    IsSending = false,
                    Success = false,
                    Canceled = canceled,
                    Error = error,
                    SaveDirectory = saveDir,
                    FileCount = session.FileCount,
                    TotalBytes = session.ExpectedBytes,
                    ElapsedMs = session.ElapsedMs,
                    PeakSpeed = session.PeakSpeed
                });
                return;
            }

            string controlResult = await controlReadTask.ConfigureAwait(false);
            if (!string.IsNullOrEmpty(controlResult) && controlResult.StartsWith("CANCEL:", StringComparison.Ordinal))
            {
                string reason = controlResult.Substring(7);
                session.MarkCanceled(string.IsNullOrWhiteSpace(reason) ? "发送方已取消" : reason);
                await session.AbortAndCleanupAsync(session.Fault, true).ConfigureAwait(false);
                var doneCancel = new TransferDone
                {
                    SessionId = offer.SessionId,
                    Success = false,
                    ElapsedMs = session.ElapsedMs,
                    Error = session.Fault
                };
                try { await WarpFraming.WriteJsonFrameAsync(stream, WarpCommand.Done, doneCancel, ct).ConfigureAwait(false); } catch { }
                session.RaiseProgressForce(TransferState.Canceled, session.Fault);
                _sessions.TryRemove(offer.SessionId, out _);
                RaiseCompleted(new TransferSessionResult
                {
                    SessionId = offer.SessionId,
                    PeerInstanceId = offer.SenderInstanceId,
                    PeerName = offer.SenderName,
                    IsSending = false,
                    Success = false,
                    Canceled = true,
                    Error = session.Fault,
                    SaveDirectory = saveDir,
                    FileCount = session.FileCount,
                    TotalBytes = session.ExpectedBytes,
                    ElapsedMs = session.ElapsedMs
                });
                return;
            }

            await session.AbortAndCleanupAsync("连接已中断", false).ConfigureAwait(false);
            session.RaiseProgressForce(TransferState.Failed, "连接已中断");
            _sessions.TryRemove(offer.SessionId, out _);
            RaiseCompleted(new TransferSessionResult
            {
                SessionId = offer.SessionId,
                PeerInstanceId = offer.SenderInstanceId,
                PeerName = offer.SenderName,
                IsSending = false,
                Success = false,
                Error = session.Fault ?? "连接已中断",
                SaveDirectory = saveDir,
                FileCount = session.FileCount,
                TotalBytes = session.ExpectedBytes,
                ElapsedMs = session.ElapsedMs
            });
        }

        private static string MakeUniqueTarget(string fullPath, HashSet<string> used)
        {
            string dir = Path.GetDirectoryName(fullPath) ?? string.Empty;
            string name = Path.GetFileNameWithoutExtension(fullPath);
            string ext = Path.GetExtension(fullPath);
            string candidate = fullPath;
            int counter = 1;
            while (used.Contains(candidate) || File.Exists(candidate) || Directory.Exists(candidate))
            {
                candidate = Path.Combine(dir, name + " (" + counter + ")" + ext);
                counter++;
            }
            used.Add(candidate);
            return candidate;
        }

        private static async Task SafeWriteRejectAsync(Stream stream, string sessionId, string reason, CancellationToken ct)
        {
            try
            {
                var reject = new TransferReject { SessionId = sessionId, Reason = reason };
                await WarpFraming.WriteJsonFrameAsync(stream, WarpCommand.Reject, reject, ct).ConfigureAwait(false);
            }
            catch { }
        }

        private static async Task<string> ReadControlFrameAsync(Stream stream, CancellationToken ct)
        {
            try
            {
                var header = new byte[WarpConstants.HeaderSize];
                if (!await WarpFraming.ReadFrameHeaderAsync(stream, header, ct).ConfigureAwait(false)) return null;
                var cmd = WarpFraming.GetCommand(header);
                int len = WarpFraming.GetPayloadLength(header);
                if (cmd == WarpCommand.Cancel)
                {
                    var payload = await WarpFraming.ReadJsonPayloadAsync<CancelPayload>(stream, len, ct).ConfigureAwait(false);
                    return "CANCEL:" + (payload?.Reason ?? "发送方已取消");
                }
                if (len > 0) await WarpFraming.ReadPayloadAsync(stream, len, ct).ConfigureAwait(false);
                return "FRAME:" + (byte)cmd;
            }
            catch
            {
                return null;
            }
        }

        private async Task HandleStripeAsync(Socket socket, NetworkStream stream, StripeOpenAuth auth, CancellationToken ct)
        {
            if (auth == null || string.IsNullOrWhiteSpace(auth.SessionId)) return;
            if (!_sessions.TryGetValue(auth.SessionId, out var session)) return;
            if (!string.Equals(session.Token, auth.Token, StringComparison.Ordinal)) return;
            if (!session.TryEnterWorker(socket)) return;

            var handles = new Dictionary<int, FileStream>();
            try
            {
                using (var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, session.TokenIo))
                using (WarpFraming.BindSocketCancellation(socket, linked.Token))
                {
                    var token = linked.Token;
                    var header = new byte[WarpConstants.HeaderSize];
                    try
                    {
                        while (!session.IsAborted && !session.IsFinalizing)
                        {
                            if (!await WarpFraming.ReadFrameHeaderAsync(stream, header, token).ConfigureAwait(false)) break;
                            var cmd = WarpFraming.GetCommand(header);
                            int payloadLen = WarpFraming.GetPayloadLength(header);
                            if (cmd != WarpCommand.StripeChunk)
                            {
                                if (payloadLen > 0) await WarpFraming.ReadPayloadAsync(stream, payloadLen, token).ConfigureAwait(false);
                                continue;
                            }
                            if (payloadLen < WarpConstants.StripeHeaderSize)
                            {
                                session.Fail("分片帧长度非法");
                                return;
                            }
                            var stripeHeader = new byte[WarpConstants.StripeHeaderSize];
                            await WarpFraming.ReadExactAsync(stream, stripeHeader, 0, WarpConstants.StripeHeaderSize, token).ConfigureAwait(false);
                            int fileId = WarpFraming.ReadInt32(stripeHeader, 0);
                            long offset = WarpFraming.ReadInt64(stripeHeader, 4);
                            int length = WarpFraming.ReadInt32(stripeHeader, 12);
                            ulong expectedHash = WarpFraming.ReadUInt64(stripeHeader, 16);
                            if (length <= 0 || length > WarpConstants.ChunkSize || payloadLen - WarpConstants.StripeHeaderSize != length)
                            {
                                session.Fail("分片载荷长度非法");
                                return;
                            }
                            if (!session.TryGetPlan(fileId, out var plan))
                            {
                                session.Fail("未知文件编号");
                                return;
                            }
                            var buffer = _pool.Rent();
                            try
                            {
                                await WarpFraming.ReadExactAsync(stream, buffer, 0, length, token).ConfigureAwait(false);
                                ulong actualHash = XxHash64.Compute(buffer, 0, length);
                                if (actualHash != expectedHash)
                                {
                                    session.Fail("分片校验失败");
                                    return;
                                }
                                session.WriteStripeChunk(fileId, offset, buffer, length, handles);
                                session.OnStripeBytesWritten(plan, length);
                            }
                            finally
                            {
                                _pool.Return(buffer);
                            }
                        }
                    }
                    catch (OperationCanceledException) { }
                    catch (ObjectDisposedException) { }
                    catch (IOException) { }
                    catch (SocketException) { }
                    catch (InvalidDataException ex)
                    {
                        session.Fail(ex.Message);
                    }
                    catch (Exception ex)
                    {
                        if (!session.IsAborted) session.Fail(ex.Message);
                    }
                }
            }
            finally
            {
                foreach (var kv in handles)
                {
                    try { kv.Value.Flush(); } catch { }
                    try { kv.Value.Dispose(); } catch { }
                    session.UnregisterStream(kv.Value);
                }
                session.ExitWorker(socket);
            }
        }

        private async Task HandleSmallStreamAsync(Socket socket, NetworkStream stream, SmallStreamOpenAuth auth, CancellationToken ct)
        {
            if (auth == null || string.IsNullOrWhiteSpace(auth.SessionId)) return;
            if (!_sessions.TryGetValue(auth.SessionId, out var session)) return;
            if (!string.Equals(session.Token, auth.Token, StringComparison.Ordinal)) return;
            if (!session.TryEnterWorker(socket)) return;

            try
            {
                using (var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, session.TokenIo))
                using (WarpFraming.BindSocketCancellation(socket, linked.Token))
                {
                    var token = linked.Token;
                    var header = new byte[WarpConstants.HeaderSize];
                    var smallHeader = new byte[WarpConstants.SmallHeaderSize];
                    try
                    {
                        while (!session.IsAborted && !session.IsFinalizing)
                        {
                            if (!await WarpFraming.ReadFrameHeaderAsync(stream, header, token).ConfigureAwait(false)) break;
                            var cmd = WarpFraming.GetCommand(header);
                            int payloadLen = WarpFraming.GetPayloadLength(header);
                            if (cmd != WarpCommand.SmallFileFrame)
                            {
                                if (payloadLen > 0) await WarpFraming.ReadPayloadAsync(stream, payloadLen, token).ConfigureAwait(false);
                                continue;
                            }
                            if (payloadLen < WarpConstants.SmallHeaderSize)
                            {
                                session.Fail("小文件帧长度非法");
                                return;
                            }
                            await WarpFraming.ReadExactAsync(stream, smallHeader, 0, WarpConstants.SmallHeaderSize, token).ConfigureAwait(false);
                            int fileId = WarpFraming.ReadInt32(smallHeader, 0);
                            long size = WarpFraming.ReadInt64(smallHeader, 4);
                            ulong expectedHash = WarpFraming.ReadUInt64(smallHeader, 12);
                            if (!session.TryGetPlan(fileId, out var plan))
                            {
                                session.Fail("未知文件编号");
                                return;
                            }
                            if (plan.ChunkFlags != null)
                            {
                                session.Fail("大文件不能走小文件通道");
                                return;
                            }
                            if (size < 0 || size != plan.Size || (long)payloadLen - WarpConstants.SmallHeaderSize != size)
                            {
                                session.Fail("小文件大小与请求不一致");
                                return;
                            }
                            if (Volatile.Read(ref plan.DoneFlag) != 0)
                            {
                                session.Fail("文件重复发送");
                                return;
                            }
                            var hash = new XxHash64State();
                            FileStream fs = null;
                            try
                            {
                                fs = new FileStream(plan.PartPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite, 65536, FileOptions.None);
                                session.RegisterStream(fs);
                                long remaining = size;
                                if (remaining > 0)
                                {
                                    var buffer = _pool.Rent();
                                    try
                                    {
                                        while (remaining > 0)
                                        {
                                            int take = (int)Math.Min(remaining, FixedBufferPool.BlockSize);
                                            await WarpFraming.ReadExactAsync(stream, buffer, 0, take, token).ConfigureAwait(false);
                                            hash.Update(buffer, 0, take);
                                            fs.Write(buffer, 0, take);
                                            remaining -= take;
                                        }
                                    }
                                    finally
                                    {
                                        _pool.Return(buffer);
                                    }
                                }
                                ulong actualHash = hash.FinalizeHash();
                                if (actualHash != expectedHash)
                                {
                                    session.Fail("文件校验失败");
                                    return;
                                }
                                fs.Flush();
                                fs.Dispose();
                                session.UnregisterStream(fs);
                                fs = null;
                                if (!session.MarkSmallFileCompleted(plan, size))
                                {
                                    session.Fail("文件重复发送");
                                    return;
                                }
                            }
                            finally
                            {
                                if (fs != null)
                                {
                                    try { fs.Dispose(); } catch { }
                                    session.UnregisterStream(fs);
                                }
                            }
                        }
                    }
                    catch (OperationCanceledException) { }
                    catch (ObjectDisposedException) { }
                    catch (IOException) { }
                    catch (SocketException) { }
                    catch (InvalidDataException ex)
                    {
                        session.Fail(ex.Message);
                    }
                    catch (Exception ex)
                    {
                        if (!session.IsAborted) session.Fail(ex.Message);
                    }
                }
            }
            finally
            {
                session.ExitWorker(socket);
            }
        }

        public void CancelAllActiveSessions()
        {
            foreach (var kv in _sessions)
            {
                try
                {
                    kv.Value.MarkCanceled("已取消");
                    kv.Value.CancelWorkerIo();
                    kv.Value.CloseWorkerSockets();
                }
                catch { }
            }
        }
    }
}
