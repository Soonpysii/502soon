using System;
using System.IO;
using System.IO.Ports;
using System.Threading;
using System.Threading.Tasks;

namespace Soon502.Harness.Core.Resilience
{
    public sealed class SerialChannelSettings
    {
        public string PortName { get; set; } = "COM1";
        public int BaudRate { get; set; } = 115200;
        public Parity Parity { get; set; } = Parity.None;
        public int DataBits { get; set; } = 8;
        public StopBits StopBits { get; set; } = StopBits.One;
        public bool DtrEnable { get; set; } = true;
        public bool RtsEnable { get; set; } = false;
        public bool AutoReconnectOnUnplug { get; set; } = true;
    }

    public sealed class ResilientSerialChannel : IDisposable
    {
        private readonly object _sync = new object();
        private readonly SemaphoreSlim _writeLock = new SemaphoreSlim(1, 1);
        private SerialPort _port;
        private CancellationTokenSource _cts;
        private Task _readLoopTask;
        private SerialChannelSettings _settings;
        private volatile bool _isOpenDesired;
        private volatile bool _disposed;

        public ChannelResilienceGuard Resilience { get; } = new ChannelResilienceGuard(1, 3, 1000, 5000);

        public bool IsOpen
        {
            get
            {
                lock (_sync)
                {
                    return _port != null && _port.IsOpen;
                }
            }
        }

        public string ActivePortName => _settings?.PortName;

        public event Action<byte[]> DataReceived;
        public event Action<string> StatusMessage;

        public void Open(SerialChannelSettings settings)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(ResilientSerialChannel));
            if (settings == null || string.IsNullOrWhiteSpace(settings.PortName))
                throw new ArgumentException("请选择有效的串口号。", nameof(settings));

            Close();
            _settings = settings;
            _isOpenDesired = true;
            _cts = new CancellationTokenSource();

            OpenPhysicalPortInternal();
            _readLoopTask = Task.Run(() => ReadLoopAsync(_cts.Token));
        }

        private void OpenPhysicalPortInternal()
        {
            Resilience.MarkConnecting($"正在打开 {_settings.PortName} ({_settings.BaudRate})...");
            var port = new SerialPort(_settings.PortName, _settings.BaudRate, _settings.Parity, _settings.DataBits, _settings.StopBits)
            {
                ReadTimeout = 500,
                WriteTimeout = 1000,
                DtrEnable = _settings.DtrEnable,
                RtsEnable = _settings.RtsEnable,
                ReadBufferSize = 65536,
                WriteBufferSize = 65536
            };

            try
            {
                port.Open();
                lock (_sync)
                {
                    _port = port;
                }
                Resilience.MarkConnected($"已连接 {_settings.PortName} @ {_settings.BaudRate}");
                StatusMessage?.Invoke($"串口 {_settings.PortName} 已打开 ({_settings.BaudRate}, {_settings.DataBits}, {_settings.Parity}, {_settings.StopBits})");
            }
            catch (Exception ex)
            {
                SafeDisposePort(port);
                Resilience.RecordFailure($"打开串口失败: {ex.Message}");
                throw;
            }
        }

        public async Task<bool> SendAsync(byte[] data, CancellationToken ct = default)
        {
            if (data == null || data.Length == 0) return false;
            await _writeLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                Stream stream;
                lock (_sync)
                {
                    if (_port == null || !_port.IsOpen)
                        return false;
                    stream = _port.BaseStream;
                }

                await stream.WriteAsync(data, 0, data.Length, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ObjectDisposedException)
            {
                HandlePhysicalFault($"串口发送异常（可能已拔线）: {ex.Message}");
                return false;
            }
            finally
            {
                _writeLock.Release();
            }
        }

        public void NotifyHardwareChange(bool arrived, string portHint)
        {
            if (!_isOpenDesired || _settings == null) return;
            if (!arrived && (string.IsNullOrEmpty(portHint) ||
                             string.Equals(portHint, _settings.PortName, StringComparison.OrdinalIgnoreCase)))
            {
                if (!PortExists(_settings.PortName))
                {
                    HandlePhysicalFault($"检测到硬件移除: {_settings.PortName} 已断开");
                }
            }
        }

        private async Task ReadLoopAsync(CancellationToken ct)
        {
            var buffer = new byte[4096];

            while (!ct.IsCancellationRequested && _isOpenDesired)
            {
                Stream stream = null;
                lock (_sync)
                {
                    if (_port != null && _port.IsOpen)
                    {
                        try { stream = _port.BaseStream; } catch { stream = null; }
                    }
                }

                if (stream == null)
                {
                    if (_settings == null || !_settings.AutoReconnectOnUnplug)
                    {
                        break;
                    }

                    var delay = Resilience.BeginReconnectAttempt($"等待设备 {_settings.PortName} 恢复...");
                    try
                    {
                        await Task.Delay(delay, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }

                    if (!PortExists(_settings.PortName))
                        continue;

                    try
                    {
                        OpenPhysicalPortInternal();
                    }
                    catch (Exception ex)
                    {
                        StatusMessage?.Invoke($"自动重连 {_settings.PortName} 未就绪: {ex.Message}");
                    }
                    continue;
                }

                try
                {
                    int read = await stream.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false);
                    if (read > 0)
                    {
                        var frame = new byte[read];
                        Buffer.BlockCopy(buffer, 0, frame, 0, read);
                        DataReceived?.Invoke(frame);
                    }
                    else
                    {
                        await Task.Delay(15, ct).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (TimeoutException)
                {
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ObjectDisposedException)
                {
                    HandlePhysicalFault($"串口链路波动（设备已拔出或供电中断）: {ex.Message}");
                }
                catch (Exception ex)
                {
                    HandlePhysicalFault($"串口读取异常已隔离: {ex.Message}");
                }
            }
        }

        private void HandlePhysicalFault(string reason)
        {
            SerialPort toClose;
            lock (_sync)
            {
                toClose = _port;
                _port = null;
            }

            if (toClose != null)
            {
                Task.Run(() => SafeDisposePort(toClose));
            }

            Resilience.RecordFailure(reason);
            StatusMessage?.Invoke(reason);
        }

        public void Close()
        {
            _isOpenDesired = false;
            var cts = _cts;
            _cts = null;
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
            }

            SerialPort toClose;
            lock (_sync)
            {
                toClose = _port;
                _port = null;
            }

            if (toClose != null)
            {
                var closeTask = Task.Run(() => SafeDisposePort(toClose));
                closeTask.Wait(800);
            }

            if (cts != null)
            {
                try { cts.Dispose(); } catch { }
            }

            Resilience.MarkDisconnected("串口已关闭");
        }

        private static bool PortExists(string portName)
        {
            try
            {
                foreach (var p in SerialPort.GetPortNames())
                {
                    if (string.Equals(p, portName, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            catch
            {
            }
            return false;
        }

        private static void SafeDisposePort(SerialPort port)
        {
            if (port == null) return;
            try
            {
                if (port.IsOpen)
                {
                    port.DiscardInBuffer();
                    port.DiscardOutBuffer();
                    port.Close();
                }
            }
            catch
            {
            }
            finally
            {
                try { port.Dispose(); } catch { }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Close();
            try { _writeLock.Dispose(); } catch { }
        }
    }
}
