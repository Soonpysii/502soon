using System;
using System.Collections.Generic;
using Sy.Communication.Core;

namespace Soon502.Plugin.PlcCore
{
    public sealed class PlcConnectionConfig
    {
        public string ProfileName { get; set; } = "默认设备";
        public string Model { get; set; }
        public string IpAddress { get; set; } = "127.0.0.1";
        public int Port { get; set; } = 102;
        public string LocalBindIp { get; set; } = "0.0.0.0";
        public byte Rack { get; set; } = 0;
        public byte Slot { get; set; } = 0;
        public byte Station { get; set; } = 1;
        public string ExtraParam { get; set; } = string.Empty;
    }

    public sealed class PlcSessionHandle : IDisposable
    {
        public IReadWriteNet Client { get; set; }
        public Action DisconnectAction { get; set; }
        public string Summary { get; set; }

        public void Dispose()
        {
            try { DisconnectAction?.Invoke(); } catch { }
            try { (Client as IDisposable)?.Dispose(); } catch { }
        }
    }

    public interface IPlcBrandDriver
    {
        string BrandId { get; }
        string BrandName { get; }
        string IconGlyph { get; }
        int Order { get; }
        int DefaultPort { get; }
        IReadOnlyList<string> Models { get; }
        IReadOnlyList<string> AddressHints { get; }
        bool ShowRackSlot { get; }
        bool ShowStation { get; }
        string ExtraParamLabel { get; }
        string ExtraParamDefault { get; }

        PlcSessionHandle Connect(PlcConnectionConfig config);
    }

    public interface IPlcWorkbenchService
    {
        IDisposable RegisterBrand(IPlcBrandDriver driver);
    }
}
