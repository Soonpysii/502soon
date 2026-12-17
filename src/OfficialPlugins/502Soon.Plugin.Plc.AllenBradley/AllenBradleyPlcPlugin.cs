using System;
using System.Collections.Generic;
using System.Net;
using Sy.Communication.Profinet.AllenBradley;
using Soon502.Harness.Abstractions;
using Soon502.Plugin.PlcCore;

namespace Soon502.Plugin.Plc.AllenBradley
{
    public sealed class AllenBradleyPlcDriver : IPlcBrandDriver
    {
        public string BrandId => "allenbradley";
        public string BrandName => "罗克韦尔";
        public string IconGlyph => "AB";
        public int Order => 50;
        public int DefaultPort => 44818;
        public IReadOnlyList<string> Models { get; } = new[] { "ControlLogix / CompactLogix (CIP)", "Micro800 (MicroCip)" };
        public IReadOnlyList<string> AddressHints { get; } = new[] { "Tag1", "Program:MainProgram.Speed", "MotorRun", "DINT_Arr[0]" };
        public bool ShowRackSlot => true;
        public bool ShowStation => false;
        public string ExtraParamLabel => null;
        public string ExtraParamDefault => null;

        public PlcSessionHandle Connect(PlcConnectionConfig cfg)
        {
            AllenBradleyNet plc = (cfg.Model != null && cfg.Model.Contains("Micro800"))
                ? new AllenBradleyMicroCip(cfg.IpAddress, cfg.Port)
                : new AllenBradleyNet(cfg.IpAddress, cfg.Port);

            plc.Slot = cfg.Slot;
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
                Summary = $"Allen-Bradley {cfg.Model} @ {cfg.IpAddress}:{cfg.Port} (Slot={cfg.Slot})"
            };
        }
    }

    public sealed class AllenBradleyPlcPlugin : IHarnessPlugin
    {
        public PluginMetadata Metadata { get; } = new PluginMetadata
        {
            Id = "502soon.plugin.plc.allenbradley",
            Name = "罗克韦尔",
            Version = "1.0.0",
            ContractApiVersion = "1.0",
            Category = "plc",
            IconGlyph = "AB",
            Description = "罗克韦尔 ControlLogix / CompactLogix / Micro800 标签通信插件"
        };

        public IReadOnlyList<string> Inject => new[] { ServiceKeys.PlcWorkbench };

        public void Apply(IHarnessContext ctx)
        {
            var plcWb = ctx.Get<IPlcWorkbenchService>(ServiceKeys.PlcWorkbench);
            var reg = plcWb.RegisterBrand(new AllenBradleyPlcDriver());
            ctx.Effect(() => reg.Dispose(), "UnregisterAllenBradleyPlc");
        }
    }
}
