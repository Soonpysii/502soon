using System;
using System.Collections.Generic;
using System.Net;
using Sy.Communication.Profinet.Inovance;
using Soon502.Harness.Abstractions;
using Soon502.Plugin.PlcCore;

namespace Soon502.Plugin.Plc.Inovance
{
    public sealed class InovancePlcDriver : IPlcBrandDriver
    {
        public string BrandId => "inovance";
        public string BrandName => "汇川";
        public string IconGlyph => "IN";
        public int Order => 40;
        public int DefaultPort => 502;
        public IReadOnlyList<string> Models { get; } = new[] { "AM", "H3U", "H5U" };
        public IReadOnlyList<string> AddressHints { get; } = new[] { "D100", "M100", "MW100", "QX0.0", "IX0.0" };
        public bool ShowRackSlot => false;
        public bool ShowStation => true;
        public string ExtraParamLabel => null;
        public string ExtraParamDefault => null;

        public PlcSessionHandle Connect(PlcConnectionConfig cfg)
        {
            Enum.TryParse(cfg.Model, out InovanceSeries series);
            var plc = new InovanceTcpNet(cfg.IpAddress, cfg.Port, cfg.Station)
            {
                Series = series,
                ConnectTimeOut = 3500,
                ReceiveTimeOut = 3000
            };
            if (IPAddress.TryParse(cfg.LocalBindIp, out var bindIp) && !IPAddress.Any.Equals(bindIp))
                plc.LocalBinding = new IPEndPoint(bindIp, 0);

            var res = plc.ConnectServer();
            if (!res.IsSuccess) { plc.Dispose(); throw new InvalidOperationException(res.Message); }

            return new PlcSessionHandle
            {
                Client = plc,
                DisconnectAction = () => plc.ConnectClose(),
                Summary = $"Inovance {series} @ {cfg.IpAddress}:{cfg.Port} (Station={cfg.Station})"
            };
        }
    }

    public sealed class InovancePlcPlugin : IHarnessPlugin
    {
        public PluginMetadata Metadata { get; } = new PluginMetadata
        {
            Id = "502soon.plugin.plc.inovance",
            Name = "汇川",
            Version = "1.0.0",
            ContractApiVersion = "1.0",
            Category = "plc",
            IconGlyph = "IN",
            Description = "汇川 AM / H3U / H5U 系列上位机调试插件"
        };

        public IReadOnlyList<string> Inject => new[] { ServiceKeys.PlcWorkbench };

        public void Apply(IHarnessContext ctx)
        {
            var plcWb = ctx.Get<IPlcWorkbenchService>(ServiceKeys.PlcWorkbench);
            var reg = plcWb.RegisterBrand(new InovancePlcDriver());
            ctx.Effect(() => reg.Dispose(), "UnregisterInovancePlc");
        }
    }
}
