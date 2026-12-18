using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Soon502.Plugin.IpScannerPro.Engine
{
    public sealed class PassiveDiscovery : IDisposable
    {
        private CancellationTokenSource _cts;
        private readonly List<UdpClient> _clients = new List<UdpClient>();
        private readonly object _sync = new object();
        private volatile bool _disposed;

        public event Action<DeviceObservation> Observed;
        public event Action<string> Warning;

        public void Start()
        {
            if (_cts != null) return;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            TryStartEip(ct);
            TryStartMdns(ct);
        }

        private void TryStartEip(CancellationToken ct)
        {
            try
            {
                var client = new UdpClient(AddressFamily.InterNetwork);
                client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                client.EnableBroadcast = true;
                client.Client.Bind(new IPEndPoint(IPAddress.Any, 44818));
                lock (_sync) _clients.Add(client);
                var request = EipParser.BuildListIdentityRequest();
                Task.Run(async () =>
                {
                    while (!ct.IsCancellationRequested)
                    {
                        try
                        {
                            client.Send(request, request.Length, new IPEndPoint(IPAddress.Broadcast, 44818));
                            var local = GetBroadcastAddresses();
                            foreach (var ip in local)
                                try { client.Send(request, request.Length, new IPEndPoint(ip, 44818)); } catch { }
                        }
                        catch { }
                        try { await Task.Delay(2000, ct).ConfigureAwait(false); } catch { break; }
                    }
                }, ct);
                Task.Run(async () =>
                {
                    while (!ct.IsCancellationRequested)
                    {
                        try
                        {
                            var remote = new IPEndPoint(IPAddress.Any, 0);
                            var data = await client.ReceiveAsync().ConfigureAwait(false);
                            if (data.Buffer == null || data.Buffer.Length == 0) continue;
                            var id = EipParser.ParseListIdentity(data.Buffer, data.RemoteEndPoint.Address);
                            if (id == null) continue;
                            var remoteIp = data.RemoteEndPoint.Address;
                            string ip = !string.IsNullOrEmpty(id.IpAddress) && id.IpAddress != "0.0.0.0" ? id.IpAddress : (remoteIp != null ? remoteIp.ToString() : null);
                            if (string.IsNullOrEmpty(ip)) continue;
                            Observed?.Invoke(new DeviceObservation
                            {
                                Ip = ip,
                                Source = DiscoverySource.Eip,
                                EipProductName = id.ProductName,
                                EipVendor = id.VendorName,
                                EipSerial = "0x" + id.SerialNumber.ToString("X8"),
                                Note = "EIP " + id.RevisionText,
                                OpenPorts = new List<string> { "44818(EIP)" }
                            });
                        }
                        catch (ObjectDisposedException) { break; }
                        catch (SocketException) { if (ct.IsCancellationRequested) break; try { await Task.Delay(100, ct).ConfigureAwait(false); } catch { break; } }
                        catch { if (ct.IsCancellationRequested) break; }
                    }
                }, ct);
            }
            catch (Exception ex)
            {
                Warning?.Invoke("EtherNet/IP 44818 被动监听启动失败: " + ex.Message);
            }
        }

        private void TryStartMdns(CancellationToken ct)
        {
            try
            {
                var client = new UdpClient(AddressFamily.InterNetwork);
                client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                client.Client.Bind(new IPEndPoint(IPAddress.Any, 5353));
                try { client.JoinMulticastGroup(IPAddress.Parse("224.0.0.251")); } catch { }
                lock (_sync) _clients.Add(client);
                Task.Run(async () =>
                {
                    while (!ct.IsCancellationRequested)
                    {
                        try
                        {
                            var data = await client.ReceiveAsync().ConfigureAwait(false);
                            if (data.Buffer == null || data.Buffer.Length < 12) continue;
                            if (MdnsParser.TryParseARecord(data.Buffer, data.Buffer.Length, out string name, out string ip))
                            {
                                Observed?.Invoke(new DeviceObservation
                                {
                                    Ip = ip,
                                    Source = DiscoverySource.Mdns,
                                    HostName = name
                                });
                            }
                        }
                        catch (ObjectDisposedException) { break; }
                        catch (SocketException) { if (ct.IsCancellationRequested) break; try { await Task.Delay(100, ct).ConfigureAwait(false); } catch { break; } }
                        catch { if (ct.IsCancellationRequested) break; }
                    }
                }, ct);
            }
            catch (Exception ex)
            {
                Warning?.Invoke("mDNS 5353 被动监听启动失败: " + ex.Message);
            }
        }

        private static List<IPAddress> GetBroadcastAddresses()
        {
            var result = new List<IPAddress>();
            try
            {
                foreach (var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                    foreach (var ua in nic.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask == null) continue;
                        var ipb = ua.Address.GetAddressBytes();
                        var mb = ua.IPv4Mask.GetAddressBytes();
                        var bc = new byte[4];
                        for (int i = 0; i < 4; i++) bc[i] = (byte)((ipb[i] & mb[i]) | (~mb[i] & 0xFF));
                        result.Add(new IPAddress(bc));
                    }
                }
            }
            catch { }
            return result;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _cts?.Cancel(); } catch { }
            lock (_sync)
            {
                foreach (var c in _clients)
                {
                    try { c.Close(); } catch { }
                    try { c.Dispose(); } catch { }
                }
                _clients.Clear();
            }
            try { _cts?.Dispose(); } catch { }
            _cts = null;
        }
    }
}
