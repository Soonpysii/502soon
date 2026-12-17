using System;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using Soon502.Harness.Core.Resilience;

namespace Soon502.UI.Kit.Controls
{
    public enum PacketDirection
    {
        Rx = 0,
        Tx = 1,
        Sys = 2,
        Err = 3
    }

    public sealed class PacketRecord
    {
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public PacketDirection Direction { get; set; }
        public string Endpoint { get; set; }
        public byte[] RawBytes { get; set; }
        public string TextFallback { get; set; }
    }

    public sealed class PacketDisplayItem
    {
        public PacketRecord Source { get; set; }
        public string TimeText { get; set; }
        public Visibility TimeVisibility { get; set; }
        public string DirectionTag { get; set; }
        public string EndpointTag { get; set; }
        public string PayloadText { get; set; }
        public Brush TagBackground { get; set; }
        public Brush PayloadBrush { get; set; }
    }

    public partial class PacketConsoleControl : UserControl, IDisposable
    {
        private const int MaxUiRows = 2000;
        private readonly BoundedRingBuffer<PacketRecord> _history = new BoundedRingBuffer<PacketRecord>(5000);
        private readonly ConcurrentQueue<PacketRecord> _pending = new ConcurrentQueue<PacketRecord>();
        private readonly ObservableCollection<PacketDisplayItem> _items = new ObservableCollection<PacketDisplayItem>();
        private readonly DispatcherTimer _flushTimer;

        private long _rxBytes;
        private long _txBytes;
        private long _frameCount;
        private long _lastRxSeen;
        private long _lastTxSeen;
        private StreamWriter _fileStream;
        private readonly object _fileLock = new object();

        public bool IsHexDisplay
        {
            get => ChkHex.IsChecked == true;
            set => ChkHex.IsChecked = value;
        }

        public PacketConsoleControl()
        {
            InitializeComponent();
            PacketList.ItemsSource = _items;

            _flushTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(60)
            };
            _flushTimer.Tick += OnFlushTick;
            _flushTimer.Start();

            Unloaded += (s, e) => _flushTimer.Stop();
            Loaded += (s, e) => { if (!_flushTimer.IsEnabled) _flushTimer.Start(); };
        }

        public void AppendFrame(PacketDirection dir, byte[] bytes, string endpoint = null)
        {
            if (bytes == null) return;
            if (dir == PacketDirection.Rx) Interlocked.Add(ref _rxBytes, bytes.Length);
            else if (dir == PacketDirection.Tx) Interlocked.Add(ref _txBytes, bytes.Length);
            Interlocked.Increment(ref _frameCount);

            var rec = new PacketRecord
            {
                Timestamp = DateTime.Now,
                Direction = dir,
                Endpoint = endpoint,
                RawBytes = bytes
            };

            EnqueueRecord(rec);
        }

        public void AppendSystem(string message, bool isError = false, string endpoint = null)
        {
            var rec = new PacketRecord
            {
                Timestamp = DateTime.Now,
                Direction = isError ? PacketDirection.Err : PacketDirection.Sys,
                Endpoint = endpoint,
                TextFallback = message
            };
            EnqueueRecord(rec);
        }

        private void EnqueueRecord(PacketRecord rec)
        {
            _history.Add(rec);
            WriteToFileIfEnabled(rec);

            if (_pending.Count < 4000)
            {
                _pending.Enqueue(rec);
            }
        }

        private void WriteToFileIfEnabled(PacketRecord rec)
        {
            lock (_fileLock)
            {
                if (_fileStream == null) return;
                try
                {
                    var body = rec.RawBytes != null ? HexUtility.ToHexString(rec.RawBytes) : rec.TextFallback;
                    _fileStream.WriteLine($"[{rec.Timestamp:HH:mm:ss.fff}] [{rec.Direction}] {rec.Endpoint} {body}");
                    _fileStream.Flush();
                }
                catch { }
            }
        }

        private void OnFlushTick(object sender, EventArgs e)
        {
            bool paused = ChkPause.IsChecked == true;
            bool addedAny = false;

            if (!paused)
            {
                int batch = 0;
                while (batch < 120 && _pending.TryDequeue(out var rec))
                {
                    _items.Add(BuildDisplayItem(rec));
                    batch++;
                    addedAny = true;
                }

                while (_items.Count > MaxUiRows)
                {
                    _items.RemoveAt(0);
                }

                if (addedAny && ChkAutoScroll.IsChecked == true && _items.Count > 0)
                {
                    PacketList.ScrollIntoView(_items[_items.Count - 1]);
                }
            }
            else
            {
                while (_pending.Count > 500 && _pending.TryDequeue(out _)) { }
            }

            long curRx = Interlocked.Read(ref _rxBytes);
            long curTx = Interlocked.Read(ref _txBytes);
            if (curRx != _lastRxSeen)
            {
                _lastRxSeen = curRx;
                FlashLed(LedRx);
            }
            if (curTx != _lastTxSeen)
            {
                _lastTxSeen = curTx;
                FlashLed(LedTx);
            }

            if (TxtEmptyHint != null)
                TxtEmptyHint.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            TxtStats.Text = $"RX: {curRx:N0} B  |  TX: {curTx:N0} B  |  帧数: {Interlocked.Read(ref _frameCount):N0}";
        }

        private static void FlashLed(UIElement led)
        {
            if (led == null) return;
            var anim = new DoubleAnimation(1.0, 0.22, TimeSpan.FromMilliseconds(360))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            led.BeginAnimation(UIElement.OpacityProperty, anim);
        }

        private PacketDisplayItem BuildDisplayItem(PacketRecord rec)
        {
            bool hex = ChkHex.IsChecked == true;
            bool showTime = ChkTimestamp.IsChecked == true;

            string payload;
            if (rec.RawBytes != null)
            {
                payload = hex
                    ? HexUtility.ToHexString(rec.RawBytes)
                    : FormatPrintableAscii(rec.RawBytes);
            }
            else
            {
                payload = rec.TextFallback ?? string.Empty;
            }

            string tag;
            Brush tagBg;
            Brush textBrush;
            switch (rec.Direction)
            {
                case PacketDirection.Rx:
                    tag = "RX";
                    tagBg = ResolveBrush("Soon502.Brush.Info", Brushes.DeepSkyBlue);
                    textBrush = ResolveBrush("Soon502.Brush.Info", Brushes.DeepSkyBlue);
                    break;
                case PacketDirection.Tx:
                    tag = "TX";
                    tagBg = ResolveBrush("Soon502.Brush.Success", Brushes.MediumSeaGreen);
                    textBrush = ResolveBrush("Soon502.Brush.Success", Brushes.MediumSeaGreen);
                    break;
                case PacketDirection.Err:
                    tag = "ERR";
                    tagBg = ResolveBrush("Soon502.Brush.Danger", Brushes.Crimson);
                    textBrush = ResolveBrush("Soon502.Brush.Danger", Brushes.Crimson);
                    break;
                default:
                    tag = "SYS";
                    tagBg = ResolveBrush("Soon502.Brush.Warning", Brushes.Goldenrod);
                    textBrush = ResolveBrush("Soon502.Brush.TextSecondary", Brushes.Gray);
                    break;
            }

            return new PacketDisplayItem
            {
                Source = rec,
                TimeText = rec.Timestamp.ToString("HH:mm:ss.fff"),
                TimeVisibility = showTime ? Visibility.Visible : Visibility.Collapsed,
                DirectionTag = tag,
                EndpointTag = string.IsNullOrEmpty(rec.Endpoint) ? string.Empty : $"[{rec.Endpoint}]",
                PayloadText = payload,
                TagBackground = tagBg,
                PayloadBrush = textBrush
            };
        }

        private Brush ResolveBrush(string key, Brush fallback)
        {
            return TryFindResource(key) as Brush ?? fallback;
        }

        private static string FormatPrintableAscii(byte[] data)
        {
            var text = Encoding.UTF8.GetString(data);
            return text.Replace("\r", "\\r").Replace("\n", "\\n");
        }

        private void OnDisplayOptionChanged(object sender, RoutedEventArgs e)
        {
            if (_items == null || PacketList == null) return;
            var snapshot = _history.Snapshot();
            _items.Clear();
            int start = Math.Max(0, snapshot.Count - MaxUiRows);
            for (int i = start; i < snapshot.Count; i++)
            {
                _items.Add(BuildDisplayItem(snapshot[i]));
            }
        }

        private void OnClearClick(object sender, RoutedEventArgs e)
        {
            _items.Clear();
            _history.Clear();
            while (_pending.TryDequeue(out _)) { }
        }

        private void OnResetStatsClick(object sender, RoutedEventArgs e)
        {
            Interlocked.Exchange(ref _rxBytes, 0);
            Interlocked.Exchange(ref _txBytes, 0);
            Interlocked.Exchange(ref _frameCount, 0);
            TxtStats.Text = "RX: 0 B  |  TX: 0 B  |  帧数: 0";
        }

        private void OnSaveClick(object sender, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog
            {
                Filter = "文本日志 (*.log)|*.log|所有文件 (*.*)|*.*",
                FileName = $"502soon-packets-{DateTime.Now:yyyyMMdd-HHmmss}.log"
            };
            if (dlg.ShowDialog() != true) return;

            var sb = new StringBuilder();
            foreach (var rec in _history.Snapshot())
            {
                var body = rec.RawBytes != null
                    ? (ChkHex.IsChecked == true ? HexUtility.ToHexString(rec.RawBytes) : FormatPrintableAscii(rec.RawBytes))
                    : rec.TextFallback;
                sb.AppendLine($"[{rec.Timestamp:yyyy-MM-dd HH:mm:ss.fff}] [{rec.Direction}] {rec.Endpoint} {body}");
            }
            File.WriteAllText(dlg.FileName, sb.ToString(), Encoding.UTF8);
        }

        private void OnLogToFileChecked(object sender, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog
            {
                Filter = "实时日志文件 (*.log)|*.log",
                FileName = $"capture-{DateTime.Now:yyyyMMdd-HHmmss}.log"
            };
            if (dlg.ShowDialog() != true)
            {
                ChkLogToFile.IsChecked = false;
                return;
            }

            lock (_fileLock)
            {
                _fileStream?.Dispose();
                _fileStream = new StreamWriter(dlg.FileName, append: true, Encoding.UTF8);
            }
            TxtFileHint.Text = $"● 正在记录: {Path.GetFileName(dlg.FileName)}";
        }

        private void OnLogToFileUnchecked(object sender, RoutedEventArgs e)
        {
            lock (_fileLock)
            {
                _fileStream?.Dispose();
                _fileStream = null;
            }
            TxtFileHint.Text = string.Empty;
        }

        public void Dispose()
        {
            _flushTimer.Stop();
            lock (_fileLock)
            {
                _fileStream?.Dispose();
                _fileStream = null;
            }
        }
    }
}
