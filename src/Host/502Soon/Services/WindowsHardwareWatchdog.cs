using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using Soon502.Harness.Abstractions;

namespace Soon502.Host.Services
{
    public sealed class WindowsHardwareWatchdog : IHardwareWatchdogService, IDisposable
    {
        private const int WM_DEVICECHANGE = 0x0219;
        private const int DBT_DEVICEARRIVAL = 0x8000;
        private const int DBT_DEVICEREMOVECOMPLETE = 0x8004;
        private const int DBT_DEVNODES_CHANGED = 0x0007;

        private readonly ILogService _logger;
        private readonly Action<HardwareChangedEvent> _emitEvent;
        private HwndSource _hwndSource;
        private HashSet<string> _lastPorts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private bool _disposed;

        public event Action<HardwareChangedEvent> HardwareChanged;

        public WindowsHardwareWatchdog(ILogService logger, INetworkInterfaceService nicService, Action<HardwareChangedEvent> emitEvent)
        {
            _logger = logger;
            _emitEvent = emitEvent;
            _lastPorts = SafeGetPortSet();

            if (nicService != null)
            {
                nicService.InterfacesChanged += () =>
                {
                    var evt = new HardwareChangedEvent
                    {
                        Kind = HardwareChangeKind.NetworkChanged,
                        DeviceName = "NIC",
                        Detail = "检测到本机网络接口状态或 IP 变更"
                    };
                    Raise(evt);
                };
            }
        }

        public void AttachToWindow(Window window)
        {
            if (window == null) return;
            var helper = new WindowInteropHelper(window);
            if (helper.Handle == IntPtr.Zero)
            {
                window.SourceInitialized += (s, e) => HookHandle(new WindowInteropHelper(window).Handle);
            }
            else
            {
                HookHandle(helper.Handle);
            }
        }

        private void HookHandle(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || _hwndSource != null) return;
            _hwndSource = HwndSource.FromHwnd(hwnd);
            _hwndSource?.AddHook(WndProc);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_DEVICECHANGE)
            {
                int code = wParam.ToInt32();
                if (code == DBT_DEVICEARRIVAL || code == DBT_DEVICEREMOVECOMPLETE || code == DBT_DEVNODES_CHANGED)
                {
                    InspectSerialPortDelta();
                }
            }
            return IntPtr.Zero;
        }

        private void InspectSerialPortDelta()
        {
            var current = SafeGetPortSet();
            var removed = _lastPorts.Except(current, StringComparer.OrdinalIgnoreCase).ToList();
            var added = current.Except(_lastPorts, StringComparer.OrdinalIgnoreCase).ToList();
            _lastPorts = current;

            foreach (var p in removed)
            {
                Raise(new HardwareChangedEvent
                {
                    Kind = HardwareChangeKind.SerialPortRemoved,
                    DeviceName = p,
                    Detail = $"检测到串口设备移除: {p}"
                });
            }

            foreach (var p in added)
            {
                Raise(new HardwareChangedEvent
                {
                    Kind = HardwareChangeKind.SerialPortArrived,
                    DeviceName = p,
                    Detail = $"检测到串口设备接入: {p}"
                });
            }
        }

        private void Raise(HardwareChangedEvent evt)
        {
            _logger?.Log(
                evt.Kind == HardwareChangeKind.SerialPortRemoved ? LogLevel.Warn : LogLevel.Info,
                "HardwareWatchdog",
                evt.Detail);
            try { HardwareChanged?.Invoke(evt); } catch { }
            try { _emitEvent?.Invoke(evt); } catch { }
        }

        public IReadOnlyList<SerialPortDescriptor> GetSerialPorts()
        {
            var portNames = SafeGetPortSet();
            var friendlyMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_PnPEntity WHERE Name LIKE '%(COM%'"))
                {
                    foreach (var obj in searcher.Get())
                    {
                        var caption = obj["Name"]?.ToString();
                        if (string.IsNullOrEmpty(caption)) continue;
                        var m = Regex.Match(caption, @"\((COM\d+)\)", RegexOptions.IgnoreCase);
                        if (m.Success)
                        {
                            var com = m.Groups[1].Value.ToUpperInvariant();
                            friendlyMap[com] = caption;
                            portNames.Add(com);
                        }
                    }
                }
            }
            catch
            {
            }

            return portNames
                .OrderBy(ParseComNumber)
                .Select(p => new SerialPortDescriptor
                {
                    PortName = p,
                    FriendlyName = friendlyMap.TryGetValue(p, out var f) ? f : string.Empty
                })
                .ToList();
        }

        private static int ParseComNumber(string port)
        {
            var m = Regex.Match(port ?? string.Empty, @"\d+");
            return m.Success && int.TryParse(m.Value, out int n) ? n : int.MaxValue;
        }

        private static HashSet<string> SafeGetPortSet()
        {
            try { return new HashSet<string>(SerialPort.GetPortNames(), StringComparer.OrdinalIgnoreCase); }
            catch { return new HashSet<string>(StringComparer.OrdinalIgnoreCase); }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_hwndSource != null)
            {
                _hwndSource.RemoveHook(WndProc);
                _hwndSource = null;
            }
        }
    }
}
