using System;
using System.Collections.Generic;
using System.Net;
using Sy.Communication.Core.Device;
using Sy.Communication.Profinet.Keyence;
using Soon502.Harness.Abstractions;
using Soon502.Plugin.PlcCore;

namespace Soon502.Plugin.Plc.Keyence
{
    public sealed class KeyencePlcDriver : IPlcBrandDriver
    {
        public string BrandId => "keyence";
        public string BrandName => "基恩士";
        public string IconGlyph => "KV";
        public int Order => 60;
        public int DefaultPort => 8501;
        public IReadOnlyList<string> Models { get; } = new[] { "KV MC Binary", "KV MC ASCII", "KV Nano Over TCP" };
        public IReadOnlyList<string> AddressHints { get; } = new[] { "DM100", "MR100", "R100", "B100", "W100" };
        public bool ShowRackSlot => false;
        public bool ShowStation => false;
        public string ExtraParamLabel => null;
        public string ExtraParamDefault => null;

        public PlcSessionHandle Connect(PlcConnectionConfig cfg)
        {
            DeviceTcpNet plc;
            if (cfg.Model != null && cfg.Model.Contains("ASCII"))
                plc = new KeyenceMcAsciiNet(cfg.IpAddress, cfg.Port);
            else if (cfg.Model != null && cfg.Model.Contains("Nano"))
                plc = new KeyenceNanoSerialOverTcp(cfg.IpAddress, cfg.Port);
            else
                plc = new KeyenceMcNet(cfg.IpAddress, cfg.Port);

            plc.ConnectTimeOut = 3500;
            plc.ReceiveTimeOut = 3000;
            if (IPAddress.TryParse(cfg.LocalBindIp, out var bindIp) && !IPAddress.Any.Equals(bindIp))
                plc.LocalBinding = new IPEndPoint(bindIp, 0);

            var res = plc.ConnectServer();
            if (!res.IsSuccess) { plc.Dispose(); throw new InvalidOperationException(res.Message); }

            return new PlcSessionHandle
            {
                Client = plc,
                DisconnectAction = () => plc.ConnectClose(),
                Summary = $"Keyence {cfg.Model} @ {cfg.IpAddress}:{cfg.Port}"
            };
        }
    }

    public sealed class KeyencePlcPlugin : IHarnessPlugin
    {
        public PluginMetadata Metadata { get; } = new PluginMetadata
        {
            Id = "502soon.plugin.plc.keyence",
            Name = "基恩士",
            Version = "1.0.0",
            ContractApiVersion = "1.0",
            Category = "plc",
            IconGlyph = "KV",
            Description = "基恩士 KV MC Binary / ASCII / Nano 上位机调试插件"
        };

        public IReadOnlyList<string> Inject => new[] { ServiceKeys.PlcWorkbench };

        public void Apply(IHarnessContext ctx)
        {
            var plcWb = ctx.Get<IPlcWorkbenchService>(ServiceKeys.PlcWorkbench);
            var reg = plcWb.RegisterBrand(new KeyencePlcDriver());
            ctx.Effect(() => reg.Dispose(), "UnregisterKeyencePlc");
        }
    }
}
