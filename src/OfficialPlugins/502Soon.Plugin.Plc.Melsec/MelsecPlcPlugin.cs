using System;
using System.Collections.Generic;
using System.Net;
using Sy.Communication.Core.Device;
using Sy.Communication.Profinet.Melsec;
using Soon502.Harness.Abstractions;
using Soon502.Plugin.PlcCore;

namespace Soon502.Plugin.Plc.Melsec
{
    public sealed class MelsecPlcDriver : IPlcBrandDriver
    {
        public string BrandId => "melsec";
        public string BrandName => "三菱";
        public string IconGlyph => "MC";
        public int Order => 20;
        public int DefaultPort => 6000;
        public IReadOnlyList<string> Models { get; } = new[] { "MC Binary (Q/L/FX5U)", "MC ASCII (Q/L/FX5U)", "MC iQ-R Binary", "A1E Binary" };
        public IReadOnlyList<string> AddressHints { get; } = new[] { "D100", "M100", "X0", "Y0", "W100", "R100" };
        public bool ShowRackSlot => false;
        public bool ShowStation => false;
        public string ExtraParamLabel => null;
        public string ExtraParamDefault => null;

        public PlcSessionHandle Connect(PlcConnectionConfig cfg)
        {
            DeviceTcpNet plc;
            if (cfg.Model != null && cfg.Model.Contains("ASCII"))
                plc = new MelsecMcAsciiNet(cfg.IpAddress, cfg.Port);
            else if (cfg.Model != null && cfg.Model.Contains("iQ-R"))
                plc = new MelsecMcRNet(cfg.IpAddress, cfg.Port);
            else if (cfg.Model != null && cfg.Model.Contains("A1E"))
                plc = new MelsecA1ENet(cfg.IpAddress, cfg.Port);
            else
                plc = new MelsecMcNet(cfg.IpAddress, cfg.Port);

            plc.ConnectTimeOut = 3500;
            plc.ReceiveTimeOut = 3000;
            if (IPAddress.TryParse(cfg.LocalBindIp, out var bindIp) && !IPAddress.Any.Equals(bindIp))
                plc.LocalBinding = new IPEndPoint(bindIp, 0);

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
                Summary = $"Melsec {cfg.Model} @ {cfg.IpAddress}:{cfg.Port}"
            };
        }
    }

    public sealed class MelsecPlcPlugin : IHarnessPlugin
    {
        public PluginMetadata Metadata { get; } = new PluginMetadata
        {
            Id = "502soon.plugin.plc.melsec",
            Name = "三菱",
            Version = "1.0.0",
            ContractApiVersion = "1.0",
            Category = "plc",
            IconGlyph = "MC",
            Description = "三菱 MC Binary / ASCII / iQ-R / A1E 上位机通讯插件"
        };

        public IReadOnlyList<string> Inject => new[] { ServiceKeys.PlcWorkbench };

        public void Apply(IHarnessContext ctx)
        {
            var plcWb = ctx.Get<IPlcWorkbenchService>(ServiceKeys.PlcWorkbench);
            var reg = plcWb.RegisterBrand(new MelsecPlcDriver());
            ctx.Effect(() => reg.Dispose(), "UnregisterMelsecPlc");
        }
    }
}
