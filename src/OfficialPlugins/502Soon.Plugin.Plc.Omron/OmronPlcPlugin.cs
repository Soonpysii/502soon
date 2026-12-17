using System;
using System.Collections.Generic;
using System.Net;
using Sy.Communication.Profinet.Omron;
using Soon502.Harness.Abstractions;
using Soon502.Plugin.PlcCore;

namespace Soon502.Plugin.Plc.Omron
{
    public sealed class OmronPlcDriver : IPlcBrandDriver
    {
        public string BrandId => "omron";
        public string BrandName => "欧姆龙";
        public string IconGlyph => "OM";
        public int Order => 30;
        public int DefaultPort => 9600;
        public IReadOnlyList<string> Models { get; } = new[] { "FINS TCP (CJ/CS/NJ)", "FINS UDP", "EtherNet/IP CIP (NJ/NX)" };
        public IReadOnlyList<string> AddressHints { get; } = new[] { "D100", "CIO100", "W100", "H100", "A100", "TagName" };
        public bool ShowRackSlot => false;
        public bool ShowStation => false;
        public string ExtraParamLabel => "SA1,DA1";
        public string ExtraParamDefault => "0,0";

        public PlcSessionHandle Connect(PlcConnectionConfig cfg)
        {
            byte sa1 = 0, da1 = 0;
            if (!string.IsNullOrWhiteSpace(cfg.ExtraParam))
            {
                var p = cfg.ExtraParam.Split(',');
                if (p.Length > 0) byte.TryParse(p[0].Trim(), out sa1);
                if (p.Length > 1) byte.TryParse(p[1].Trim(), out da1);
            }

            if (cfg.Model != null && cfg.Model.Contains("UDP"))
            {
                var udp = new OmronFinsUdp(cfg.IpAddress, cfg.Port) { SA1 = sa1, DA1 = da1, ReceiveTimeOut = 3000 };
                return new PlcSessionHandle
                {
                    Client = udp,
                    DisconnectAction = () => { },
                    Summary = $"Omron FINS UDP @ {cfg.IpAddress}:{cfg.Port}"
                };
            }

            if (cfg.Model != null && cfg.Model.Contains("CIP"))
            {
                var cip = new OmronCipNet(cfg.IpAddress, cfg.Port == 9600 ? 44818 : cfg.Port)
                {
                    ConnectTimeOut = 3500,
                    ReceiveTimeOut = 3000
                };
                if (IPAddress.TryParse(cfg.LocalBindIp, out var bIp) && !IPAddress.Any.Equals(bIp))
                    cip.LocalBinding = new IPEndPoint(bIp, 0);
                var r = cip.ConnectServer();
                if (!r.IsSuccess) { cip.Dispose(); throw new InvalidOperationException(r.Message); }
                return new PlcSessionHandle
                {
                    Client = cip,
                    DisconnectAction = () => cip.ConnectClose(),
                    Summary = $"Omron CIP @ {cfg.IpAddress}:{cip.Port}"
                };
            }

            var fins = new OmronFinsNet(cfg.IpAddress, cfg.Port)
            {
                SA1 = sa1,
                DA1 = da1,
                ConnectTimeOut = 3500,
                ReceiveTimeOut = 3000
            };
            if (IPAddress.TryParse(cfg.LocalBindIp, out var bindIp) && !IPAddress.Any.Equals(bindIp))
                fins.LocalBinding = new IPEndPoint(bindIp, 0);

            var res = fins.ConnectServer();
            if (!res.IsSuccess) { fins.Dispose(); throw new InvalidOperationException(res.Message); }

            return new PlcSessionHandle
            {
                Client = fins,
                DisconnectAction = () => fins.ConnectClose(),
                Summary = $"Omron FINS TCP @ {cfg.IpAddress}:{cfg.Port}"
            };
        }
    }

    public sealed class OmronPlcPlugin : IHarnessPlugin
    {
        public PluginMetadata Metadata { get; } = new PluginMetadata
        {
            Id = "502soon.plugin.plc.omron",
            Name = "欧姆龙",
            Version = "1.0.0",
            ContractApiVersion = "1.0",
            Category = "plc",
            IconGlyph = "OM",
            Description = "欧姆龙 FINS TCP / FINS UDP / CIP 上位机调试插件"
        };

        public IReadOnlyList<string> Inject => new[] { ServiceKeys.PlcWorkbench };

        public void Apply(IHarnessContext ctx)
        {
            var plcWb = ctx.Get<IPlcWorkbenchService>(ServiceKeys.PlcWorkbench);
            var reg = plcWb.RegisterBrand(new OmronPlcDriver());
            ctx.Effect(() => reg.Dispose(), "UnregisterOmronPlc");
        }
    }
}
