using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Soon502.Plugin.AirDrop.Protocol;

namespace Soon502.Plugin.AirDrop.Engine
{
    public sealed class PeerNode
    {
        public string InstanceId { get; set; }
        public string DeviceId { get; set; }
        public string DeviceName { get; set; }
        public string BestIp { get; set; }
        public int TcpPort { get; set; }
        public int LinkSpeedMbps { get; set; }
        public bool IsWifi { get; set; }
        public bool IsManual { get; set; }
        public bool IsLoopbackSameMachine { get; set; }
        public DateTime LastSeenUtc { get; set; }
        public string OsLabel { get; set; }

        public string LinkLabel
        {
            get
            {
                if (IsLoopbackSameMachine) return "本机回环";
                if (IsManual && LinkSpeedMbps <= 0) return "手动直连";
                string speedText = FormatSpeed(LinkSpeedMbps);
                string media = IsWifi ? "Wi-Fi" : "有线";
                string core = string.IsNullOrEmpty(speedText) ? media : speedText + " " + media;
                return IsManual ? "手动 · " + core : core;
            }
        }

        public string IpLabel
        {
            get
            {
                if (string.IsNullOrEmpty(BestIp)) return string.Empty;
                if (BestIp.StartsWith("127.", StringComparison.Ordinal)) return ":" + TcpPort;
                int idx = BestIp.LastIndexOf('.');
                return idx >= 0 ? "." + BestIp.Substring(idx + 1) : BestIp;
            }
        }

        public static string FormatSpeed(int mbps)
        {
            if (mbps <= 0) return string.Empty;
            if (mbps >= 1000)
            {
                double g = mbps / 1000.0;
                if (Math.Abs(g - Math.Round(g)) < 0.05) return Math.Round(g).ToString("0") + "G";
                return g.ToString("0.0") + "G";
            }
            return mbps.ToString() + "M";
        }
    }

    public sealed class PeerDiscoveryService : IDisposable
    {
        private sealed class PeerRecord
        {
            public PeerNode Node;
            public PeerBeacon Beacon;
            public PeerEndpointInfo SelectedEndpoint;
        }

        private readonly object _stateLock = new object();
        private readonly ConcurrentDictionary<string, PeerRecord> _peers = new ConcurrentDictionary<string, PeerRecord>(StringComparer.OrdinalIgnoreCase);
        private readonly string _instanceId;
        private readonly string _deviceId;
        private string _deviceName;
        private readonly int _tcpPort;
        private readonly int _discoveryPort;
        private volatile string _nicFilterIp = string.Empty;
        private Socket _udpSocket;
        private CancellationTokenSource _cts;
        private Thread _receiveThread;
        private Task _beaconTask;
        private bool _disposed;

        public event Action PeersChanged;

        public string InstanceId => _instanceId;
        public string DeviceId => _deviceId;
        public string DeviceName => _deviceName;
        public int TcpPort => _tcpPort;

        public PeerDiscoveryService(string instanceId, string deviceName, int tcpPort, int discoveryPort = WarpConstants.DiscoveryPort, string deviceId = null)
        {
            _instanceId = instanceId;
            _deviceId = string.IsNullOrWhiteSpace(deviceId) ? instanceId : deviceId.Trim();
            _deviceName = deviceName ?? Environment.MachineName;
            _tcpPort = tcpPort;
            _discoveryPort = discoveryPort;
        }

        public void UpdateDeviceInfo(string deviceName, string nicFilterIp)
        {
            bool nameChanged = false;
            if (!string.IsNullOrWhiteSpace(deviceName))
            {
                string trimmed = deviceName.Trim();
                if (!string.Equals(_deviceName, trimmed, StringComparison.Ordinal))
                {
                    _deviceName = trimmed;
                    nameChanged = true;
                }
            }
            string nextFilter = nicFilterIp ?? string.Empty;
            bool nicChanged = !string.Equals(_nicFilterIp, nextFilter, StringComparison.OrdinalIgnoreCase);
            _nicFilterIp = nextFilter;

            if (nicChanged)
            {
                var sock = _udpSocket;
                if (sock != null)
                {
                    JoinMulticastGroups(sock);
                }
                ReevaluatePeersForLocalEndpoints();
            }

            if ((nicChanged || nameChanged) && _udpSocket != null)
            {
                try { SendBeacon(false); } catch { }
            }
        }

        public void Start()
        {
            if (_cts != null) return;
            _disposed = false;
            _cts = new CancellationTokenSource();
            BindSocket();
            _receiveThread = new Thread(ReceiveLoop) { IsBackground = true, Name = "AirDropDiscoveryRx" };
            _receiveThread.Start();
            SendBeacon(false);
            _beaconTask = Task.Run(() => BeaconLoopAsync(_cts.Token));
        }

        public void Stop()
        {
            if (_cts == null && _udpSocket == null) return;
            try { SendBeacon(true); } catch { }
            var cts = _cts;
            _cts = null;
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
            }
            CloseSocket();
            cts?.Dispose();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
        }

        private void CloseSocket()
        {
            var sock = _udpSocket;
            _udpSocket = null;
            if (sock != null)
            {
                try { sock.Close(); } catch { }
                try { sock.Dispose(); } catch { }
            }
        }

        private void BindSocket()
        {
            var sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            sock.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            sock.ExclusiveAddressUse = false;
            sock.EnableBroadcast = true;
            sock.MulticastLoopback = true;
            try { sock.IOControl(-1744830452, new byte[] { 0 }, null); } catch { }
            sock.Bind(new IPEndPoint(IPAddress.Any, _discoveryPort));
            JoinMulticastGroups(sock);
            _udpSocket = sock;
        }

        private void JoinMulticastGroups(Socket sock)
        {
            if (sock == null) return;
            try
            {
                var group = IPAddress.Parse(WarpConstants.MulticastGroup);
                var endpoints = GetLocalEndpoints();
                bool joinedAny = false;
                foreach (var ep in endpoints)
                {
                    try
                    {
                        sock.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(group, IPAddress.Parse(ep.Ip)));
                        joinedAny = true;
                    }
                    catch { }
                }
                if (!joinedAny)
                {
                    try { sock.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(group, IPAddress.Any)); } catch { }
                }
            }
            catch { }
        }

        private void ReevaluatePeersForLocalEndpoints()
        {
            var localEndpoints = GetLocalEndpoints();
            bool changed = false;
            foreach (var kv in _peers.ToArray())
            {
                var rec = kv.Value;
                if (rec == null || rec.Node == null || rec.Beacon == null) continue;
                if (rec.Node.IsManual) continue;
                bool loopback;
                int speed;
                var endpoint = SelectBestEndpoint(rec.Beacon, localEndpoints, _tcpPort, out loopback, out speed);
                if (endpoint == null)
                {
                    if (_peers.TryRemove(kv.Key, out _)) changed = true;
                    continue;
                }
                if (!string.Equals(rec.Node.BestIp, endpoint.Ip, StringComparison.OrdinalIgnoreCase) ||
                    rec.Node.LinkSpeedMbps != speed ||
                    rec.Node.IsLoopbackSameMachine != loopback ||
                    rec.Node.IsWifi != (endpoint.IsWifi && !loopback))
                {
                    rec.Node.BestIp = endpoint.Ip;
                    rec.Node.LinkSpeedMbps = speed;
                    rec.Node.IsLoopbackSameMachine = loopback;
                    rec.Node.IsWifi = endpoint.IsWifi && !loopback;
                    rec.SelectedEndpoint = endpoint;
                    changed = true;
                }
            }
            if (changed) RaisePeersChanged();
        }

        private void ReceiveLoop()
        {
            var buffer = new byte[4096];
            var sock = _udpSocket;
            if (sock == null) return;
            while (_cts != null && !_cts.IsCancellationRequested)
            {
                try
                {
                    sock.ReceiveTimeout = 500;
                    EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                    int count = sock.ReceiveFrom(buffer, ref remote);
                    if (count > 0)
                    {
                        ProcessDatagram(buffer, count);
                    }
                }
                catch (SocketException sex)
                {
                    if (sex.SocketErrorCode == SocketError.TimedOut ||
                        sex.SocketErrorCode == SocketError.ConnectionReset ||
                        sex.SocketErrorCode == SocketError.Interrupted)
                    {
                        continue;
                    }
                    if (_cts == null || _cts.IsCancellationRequested || _udpSocket == null) break;
                    Thread.Sleep(50);
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch
                {
                    if (_cts == null || _cts.IsCancellationRequested) break;
                }
            }
        }

        private async Task BeaconLoopAsync(CancellationToken ct)
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    await Task.Delay(1500, ct).ConfigureAwait(false);
                    try { SendBeacon(false); } catch { }
                    PruneStalePeers();
                }
            }
            catch (OperationCanceledException) { }
            catch { }
        }

        public List<PeerNode> GetPeers()
        {
            return _peers.Values.Select(r => r.Node).OrderBy(n => n.DeviceName, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public PeerBeacon BuildBeacon()
        {
            var beacon = new PeerBeacon
            {
                InstanceId = _instanceId,
                DeviceId = _deviceId,
                DeviceName = _deviceName,
                OsLabel = "Windows",
                TcpPort = _tcpPort,
                IsLeave = false,
                Endpoints = GetLocalEndpoints()
            };
            if (beacon.Endpoints.Count > 10)
                beacon.Endpoints = beacon.Endpoints.Take(10).ToList();
            return beacon;
        }

        public List<PeerEndpointInfo> GetLocalEndpoints()
        {
            var result = new List<PeerEndpointInfo>();
            string filter = _nicFilterIp;
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var props = nic.GetIPProperties();
                    bool isWifi = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ||
                                  ContainsAny(nic.Name, "wi-fi", "wifi", "wlan", "wireless", "802.11") ||
                                  ContainsAny(nic.Description, "wi-fi", "wifi", "wlan", "wireless", "802.11");
                    int speedMbps = 0;
                    try
                    {
                        long bps = nic.Speed;
                        if (bps > 0 && bps < long.MaxValue / 2)
                            speedMbps = (int)Math.Max(1, bps / 1000000);
                    }
                    catch { }
                    foreach (var ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        if (ua.IPv4Mask == null) continue;
                        string ip = ua.Address.ToString();
                        if (!string.IsNullOrEmpty(filter) && filter != "0.0.0.0" && !string.Equals(filter, ip, StringComparison.OrdinalIgnoreCase))
                            continue;
                        result.Add(new PeerEndpointInfo
                        {
                            Ip = ip,
                            Mask = ua.IPv4Mask.ToString(),
                            SpeedMbps = speedMbps,
                            IsWifi = isWifi
                        });
                    }
                }
            }
            catch { }
            return result;
        }

        private static bool ContainsAny(string text, params string[] keywords)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < keywords.Length; i++)
            {
                if (text.IndexOf(keywords[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        private void SendBeacon(bool leave)
        {
            var sock = _udpSocket;
            if (sock == null) return;
            var beacon = BuildBeacon();
            beacon.IsLeave = leave;
            string json = JsonConvert.SerializeObject(beacon);
            byte[] jsonBytes = WarpConstants.Utf8NoBom.GetBytes(json);
            if (jsonBytes.Length + 4 > WarpConstants.MaxDatagramSize)
            {
                beacon.Endpoints = beacon.Endpoints.Take(4).ToList();
                json = JsonConvert.SerializeObject(beacon);
                jsonBytes = WarpConstants.Utf8NoBom.GetBytes(json);
            }
            var datagram = new byte[4 + jsonBytes.Length];
            Buffer.BlockCopy(WarpConstants.DiscoveryMagic, 0, datagram, 0, 4);
            Buffer.BlockCopy(jsonBytes, 0, datagram, 4, jsonBytes.Length);

            var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            targets.Add("127.0.0.1:" + _discoveryPort);
            targets.Add("127.255.255.255:" + _discoveryPort);
            targets.Add("255.255.255.255:" + _discoveryPort);
            targets.Add(WarpConstants.MulticastGroup + ":" + _discoveryPort);

            foreach (var ep in GetLocalEndpoints())
            {
                if (IPAddress.TryParse(ep.Ip, out var ip) && IPAddress.TryParse(ep.Mask, out var mask))
                {
                    uint ipv = ToUInt32(ip);
                    uint maskv = ToUInt32(mask);
                    uint bcast = (ipv & maskv) | ~maskv;
                    targets.Add(FromUInt32(bcast).ToString() + ":" + _discoveryPort);
                }
            }

            foreach (var target in targets)
            {
                try
                {
                    int colon = target.LastIndexOf(':');
                    string host = target.Substring(0, colon);
                    int port = int.Parse(target.Substring(colon + 1));
                    if (!IPAddress.TryParse(host, out var addr)) continue;
                    sock.SendTo(datagram, new IPEndPoint(addr, port));
                }
                catch { }
            }
        }

        public void ProcessDatagram(byte[] buffer, int count)
        {
            if (buffer == null || count <= 4) return;
            if (buffer[0] != WarpConstants.DiscoveryMagic[0] || buffer[1] != WarpConstants.DiscoveryMagic[1] ||
                buffer[2] != WarpConstants.DiscoveryMagic[2] || buffer[3] != WarpConstants.DiscoveryMagic[3])
                return;
            PeerBeacon beacon;
            try
            {
                string json = WarpConstants.Utf8NoBom.GetString(buffer, 4, count - 4);
                beacon = JsonConvert.DeserializeObject<PeerBeacon>(json);
            }
            catch { return; }
            if (beacon == null || string.IsNullOrWhiteSpace(beacon.InstanceId)) return;
            if (IsSameDeviceBeacon(beacon))
            {
                if (_peers.TryRemove(beacon.InstanceId, out _)) RaisePeersChanged();
                return;
            }
            IngestBeacon(beacon, false, null, 0);
        }

        private bool IsSameDeviceBeacon(PeerBeacon beacon)
        {
            if (beacon == null) return true;
            if (string.Equals(beacon.InstanceId, _instanceId, StringComparison.OrdinalIgnoreCase)) return true;
            return !string.IsNullOrWhiteSpace(beacon.DeviceId) &&
                   !string.IsNullOrWhiteSpace(_deviceId) &&
                   string.Equals(beacon.DeviceId, _deviceId, StringComparison.OrdinalIgnoreCase);
        }

        private void IngestBeacon(PeerBeacon beacon, bool manual, string manualIp, int manualPort)
        {
            if (IsSameDeviceBeacon(beacon))
            {
                if (_peers.TryRemove(beacon.InstanceId, out _)) RaisePeersChanged();
                return;
            }
            if (beacon.IsLeave)
            {
                if (_peers.TryRemove(beacon.InstanceId, out _))
                    RaisePeersChanged();
                return;
            }

            var localEndpoints = GetLocalEndpoints();
            bool loopback;
            int speed;
            PeerEndpointInfo endpoint = SelectBestEndpoint(beacon, localEndpoints, _tcpPort, out loopback, out speed);
            if (endpoint == null && !manual) return;

            var node = new PeerNode
            {
                InstanceId = beacon.InstanceId,
                DeviceId = string.IsNullOrWhiteSpace(beacon.DeviceId) ? beacon.InstanceId : beacon.DeviceId,
                DeviceName = string.IsNullOrWhiteSpace(beacon.DeviceName) ? beacon.InstanceId : beacon.DeviceName,
                TcpPort = beacon.TcpPort > 0 ? beacon.TcpPort : WarpConstants.DefaultTransferPort,
                BestIp = manual ? manualIp : endpoint.Ip,
                LinkSpeedMbps = manual ? (endpoint != null ? endpoint.SpeedMbps : 1000) : speed,
                IsWifi = manual ? (endpoint != null && endpoint.IsWifi) : (endpoint != null && endpoint.IsWifi && !loopback),
                IsManual = manual,
                IsLoopbackSameMachine = loopback && !manual,
                LastSeenUtc = DateTime.UtcNow,
                OsLabel = beacon.OsLabel
            };
            if (manual)
            {
                node.TcpPort = manualPort > 0 ? manualPort : node.TcpPort;
                if (endpoint == null) node.LinkSpeedMbps = 0;
            }

            bool changed = false;
            var record = new PeerRecord { Node = node, Beacon = beacon, SelectedEndpoint = endpoint };
            if (_peers.TryGetValue(beacon.InstanceId, out var existing))
            {
                bool manualKeep = existing.Node.IsManual || manual;
                if (manualKeep)
                {
                    record.Node.IsManual = true;
                    if (!manual)
                    {
                        record.Node.BestIp = existing.Node.BestIp;
                        record.Node.TcpPort = existing.Node.TcpPort;
                        record.Node.LinkSpeedMbps = existing.Node.LinkSpeedMbps;
                        record.Node.IsLoopbackSameMachine = existing.Node.IsLoopbackSameMachine;
                    }
                }
                changed = existing.Node.DeviceName != record.Node.DeviceName ||
                          existing.Node.BestIp != record.Node.BestIp ||
                          existing.Node.TcpPort != record.Node.TcpPort ||
                          existing.Node.LinkSpeedMbps != record.Node.LinkSpeedMbps ||
                          existing.Node.IsWifi != record.Node.IsWifi ||
                          existing.Node.IsManual != record.Node.IsManual;
            }
            else
            {
                changed = true;
            }

            _peers[beacon.InstanceId] = record;
            if (changed) RaisePeersChanged();
        }

        private void PruneStalePeers()
        {
            var now = DateTime.UtcNow;
            bool removed = false;
            foreach (var kv in _peers)
            {
                var node = kv.Value.Node;
                double ageSec = (now - node.LastSeenUtc).TotalSeconds;
                double limit = node.IsManual ? 300 : 8;
                if (ageSec > limit)
                {
                    if (_peers.TryRemove(kv.Key, out _)) removed = true;
                }
            }
            if (removed) RaisePeersChanged();
        }

        private void RaisePeersChanged()
        {
            try { PeersChanged?.Invoke(); } catch { }
        }

        public static PeerEndpointInfo SelectBestEndpoint(PeerBeacon beacon, IList<PeerEndpointInfo> localEndpoints, int selfTcpPort, out bool isLoopbackSameMachine, out int linkSpeedMbps)
        {
            isLoopbackSameMachine = false;
            linkSpeedMbps = 0;
            if (beacon == null || beacon.Endpoints == null || beacon.Endpoints.Count == 0) return null;

            var locals = localEndpoints ?? Array.Empty<PeerEndpointInfo>();
            bool sameMachine = false;
            foreach (var ep in beacon.Endpoints)
            {
                if (ep == null || string.IsNullOrEmpty(ep.Ip)) continue;
                if (ep.Ip.StartsWith("127.", StringComparison.Ordinal)) { sameMachine = true; break; }
                for (int i = 0; i < locals.Count; i++)
                {
                    if (string.Equals(locals[i].Ip, ep.Ip, StringComparison.OrdinalIgnoreCase))
                    {
                        sameMachine = true;
                        break;
                    }
                }
                if (sameMachine) break;
            }

            if (sameMachine && beacon.TcpPort != selfTcpPort)
            {
                isLoopbackSameMachine = true;
                linkSpeedMbps = 10000;
                return new PeerEndpointInfo { Ip = "127.0.0.1", Mask = "255.0.0.0", SpeedMbps = 10000, IsWifi = false };
            }

            PeerEndpointInfo best = null;
            int bestScore = int.MinValue;
            foreach (var ep in beacon.Endpoints)
            {
                if (ep == null || string.IsNullOrEmpty(ep.Ip)) continue;
                if (!IPAddress.TryParse(ep.Ip, out var addr)) continue;
                if (IPAddress.IsLoopback(addr)) continue;
                bool sameSubnet = false;
                if (IPAddress.TryParse(ep.Mask, out var mask))
                {
                    uint epNet = ToUInt32(addr) & ToUInt32(mask);
                    for (int i = 0; i < locals.Count; i++)
                    {
                        if (string.Equals(locals[i].Ip, ep.Ip, StringComparison.OrdinalIgnoreCase)) { sameSubnet = true; break; }
                        if (!IPAddress.TryParse(locals[i].Ip, out var lip)) continue;
                        if (!IPAddress.TryParse(locals[i].Mask, out var lmask)) continue;
                        if ((ToUInt32(lip) & ToUInt32(lmask)) == epNet) { sameSubnet = true; break; }
                    }
                }
                int speed = ep.SpeedMbps;
                int score = (sameSubnet ? 100000000 : 0) + (ep.IsWifi ? 0 : 10000000) + Math.Min(speed, 10000000);
                if (speed <= 0) score += 1;
                if (best == null || score > bestScore)
                {
                    best = ep;
                    bestScore = score;
                }
            }
            if (best == null) best = beacon.Endpoints[0];
            if (best != null) linkSpeedMbps = best.SpeedMbps;
            return best;
        }

        public async Task<PeerNode> ProbePeerAsync(string host, int port, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(host)) throw new ArgumentException("请输入对方 IP 地址");
            if (port <= 0 || port > 65535) port = WarpConstants.DefaultTransferPort;
            if (!IPAddress.TryParse(host.Trim(), out var addr))
            {
                var resolved = await Dns.GetHostAddressesAsync(host.Trim()).ConfigureAwait(false);
                addr = resolved.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
                if (addr == null) throw new InvalidOperationException("无法解析主机地址");
            }

            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                linked.CancelAfter(3500);
                var token = linked.Token;
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                WarpFraming.ConfigureHighThroughputSocket(socket);
                try
                {
                    using (WarpFraming.BindSocketCancellation(socket, token))
                    {
                        var connectTask = Task.Run(() => socket.Connect(new IPEndPoint(addr, port)), token);
                        var delayTask = Task.Delay(2500, token);
                        var winner = await Task.WhenAny(connectTask, delayTask).ConfigureAwait(false);
                        if (winner != connectTask)
                        {
                            try { socket.Close(); } catch { }
                            ct.ThrowIfCancellationRequested();
                            throw new TimeoutException("连接超时");
                        }
                        await connectTask.ConfigureAwait(false);

                        using (var stream = new NetworkStream(socket, true))
                        {
                            await WarpFraming.WriteJsonFrameAsync(stream, WarpCommand.PingProbe, new { instanceId = _instanceId }, token).ConfigureAwait(false);
                            var header = new byte[WarpConstants.HeaderSize];
                            if (!await WarpFraming.ReadFrameHeaderAsync(stream, header, token).ConfigureAwait(false))
                                throw new InvalidOperationException("对方未响应探测请求");
                            var cmd = WarpFraming.GetCommand(header);
                            int len = WarpFraming.GetPayloadLength(header);
                            if (cmd != WarpCommand.PongProbe)
                                throw new InvalidOperationException("对方不是隔空快传服务");
                            var beacon = await WarpFraming.ReadJsonPayloadAsync<PeerBeacon>(stream, len, token).ConfigureAwait(false);
                            if (beacon == null || string.IsNullOrWhiteSpace(beacon.InstanceId))
                                throw new InvalidOperationException("探测响应无效");
                            if (string.Equals(beacon.InstanceId, _instanceId, StringComparison.OrdinalIgnoreCase))
                                throw new InvalidOperationException("不能添加本机自身");
                            IngestBeacon(beacon, true, addr.ToString(), beacon.TcpPort > 0 ? beacon.TcpPort : port);
                            _peers.TryGetValue(beacon.InstanceId, out var rec);
                            return rec?.Node ?? _peers.Values.Select(r => r.Node).FirstOrDefault(n => n.BestIp == addr.ToString());
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    ct.ThrowIfCancellationRequested();
                    throw new TimeoutException("探测超时");
                }
                finally
                {
                    try { socket.Dispose(); } catch { }
                }
            }
        }

        public bool RemovePeer(string instanceId)
        {
            if (string.IsNullOrEmpty(instanceId)) return false;
            bool removed = _peers.TryRemove(instanceId, out _);
            if (removed) RaisePeersChanged();
            return removed;
        }

        private static uint ToUInt32(IPAddress ip)
        {
            var b = ip.GetAddressBytes();
            return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
        }

        private static IPAddress FromUInt32(uint value)
        {
            return new IPAddress(new[]
            {
                (byte)((value >> 24) & 0xFF),
                (byte)((value >> 16) & 0xFF),
                (byte)((value >> 8) & 0xFF),
                (byte)(value & 0xFF)
            });
        }
    }
}
