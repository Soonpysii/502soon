using System;
using System.Collections.Generic;

namespace Soon502.Plugin.IpScannerPro.Engine
{
    public enum ScanMode
    {
        Quick = 0,
        Full = 1,
        Custom = 2
    }

    public enum DiscoverySource
    {
        ActiveArp = 0,
        PassiveArp = 1,
        Ping = 2,
        Mdns = 3,
        Eip = 4
    }

    public sealed class DeviceObservation
    {
        public string Ip { get; set; }
        public string Mac { get; set; }
        public DiscoverySource Source { get; set; }
        public string HostName { get; set; }
        public string EipProductName { get; set; }
        public string EipVendor { get; set; }
        public string EipSerial { get; set; }
        public int Ttl { get; set; }
        public long LatencyMs { get; set; } = -1;
        public List<string> OpenPorts { get; set; }
        public string Note { get; set; }
    }

    public sealed class MacInfo
    {
        public string Mac { get; set; }
        public string Vendor { get; set; }
        public DateTime FirstSeen { get; set; }
        public DateTime LastSeen { get; set; }
    }

    public sealed class DeviceRow
    {
        public string Ip { get; set; }
        public uint SortKey { get; set; }
        public string StatusText { get; set; }
        public string Mac { get; set; }
        public string Vendor { get; set; }
        public string DeviceRole { get; set; }
        public string HostName { get; set; }
        public string OpenPorts { get; set; }
        public string EipProduct { get; set; }
        public string LatencyText { get; set; }
        public string SourceText { get; set; }
        public string FirstSeenText { get; set; }
        public string LastSeenText { get; set; }
        public string OsGuess { get; set; }
        public bool IsConflict { get; set; }
        public string ConflictText { get; set; }
        public bool IsFavorite { get; set; }
        public string FavoriteStar => IsFavorite ? "★" : string.Empty;
    }

    public sealed class ScanHistoryEntry
    {
        public string Timestamp { get; set; }
        public string Mode { get; set; }
        public string InterfaceName { get; set; }
        public string RangeText { get; set; }
        public int OnlineCount { get; set; }
        public int ConflictCount { get; set; }
        public List<DeviceRow> Rows { get; set; } = new List<DeviceRow>();
        public string Summary => $"{Timestamp}  ·  {Mode}  ·  {InterfaceName}  ·  在线 {OnlineCount}  ·  冲突 {ConflictCount}";
    }
}
