using System;
using System.Collections.Generic;
using System.Net;
using Sy.Communication.Profinet.Siemens;
using Soon502.Harness.Abstractions;
using Soon502.Plugin.PlcCore;

namespace Soon502.Plugin.Plc.Siemens
{
    public sealed class SiemensPlcDriver : IPlcBrandDriver
    {
        public string BrandId => "siemens";
        public string BrandName => "西门子";
        public string IconGlyph => "S7";
        public int Order => 10;
        public int DefaultPort => 102;
        public IReadOnlyList<string> Models { get; } = new[] { "S1200", "S1500", "S200Smart", "S300", "S400", "S200" };
        public IReadOnlyList<string> AddressHints { get; } = new[] { "M100", "DB1.0", "DB1.10", "I0.0", "Q0.0", "V100" };
        public bool ShowRackSlot => true;
        public bool ShowStation => false;
        public string ExtraParamLabel => null;
        public string ExtraParamDefault => null;

        public PlcSessionHandle Connect(PlcConnectionConfig cfg)
        {
            Enum.TryParse(cfg.Model, out SiemensPLCS series);
            var plc = new SiemensS7Net(series, cfg.IpAddress)
            {
                Port = cfg.Port,
                Rack = cfg.Rack,
                Slot = cfg.Slot,
                ConnectTimeOut = 3500,
                ReceiveTimeOut = 3000
            };

            if (IPAddress.TryParse(cfg.LocalBindIp, out var bindIp) && !IPAddress.Any.Equals(bindIp))
            {
                plc.LocalBinding = new IPEndPoint(bindIp, 0);
            }

            var res = plc.ConnectServer();
            if (!res.IsSuccess)
            {
                plc.Dispose();
                throw new InvalidOperationException(res.Message);
            }

            return new PlcSessionHandle
            {
                Client = plc,
                DisconnectAction = () => plc.ConnectClose(),
                Summary = $"Siemens {series} @ {cfg.IpAddress}:{cfg.Port} (Rack={cfg.Rack}, Slot={cfg.Slot})"
            };
        }
    }

    public sealed class SiemensPlcPlugin : IHarnessPlugin
    {
        public PluginMetadata Metadata { get; } = new PluginMetadata
        {
            Id = "502soon.plugin.plc.siemens",
            Name = "西门子",
            Version = "1.0.0",
            ContractApiVersion = "1.0",
            Category = "plc",
            IconGlyph = "S7",
            Description = "西门子全系列 S7 协议上位机调试插件"
        };

        public IReadOnlyList<string> Inject => new[] { ServiceKeys.PlcWorkbench };

        public void Apply(IHarnessContext ctx)
        {
            var plcWb = ctx.Get<IPlcWorkbenchService>(ServiceKeys.PlcWorkbench);
            var reg = plcWb.RegisterBrand(new SiemensPlcDriver());
            ctx.Effect(() => reg.Dispose(), "UnregisterSiemensPlc");
        }
    }
}
