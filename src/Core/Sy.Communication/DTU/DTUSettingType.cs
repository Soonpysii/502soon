using System;
using Sy.Communication.Core.Device;
using Sy.Communication.ModBus;
using Sy.Communication.Profinet.AllenBradley;
using Sy.Communication.Profinet.Melsec;
using Sy.Communication.Profinet.Omron;
using Sy.Communication.Profinet.Siemens;
using Newtonsoft.Json.Linq;

namespace Sy.Communication.DTU
{
	public class DTUSettingType
	{
		public string DtuId { get; set; }

		public string DtuType { get; set; } = "ModbusRtuOverTcp";

		public string JsonParameter { get; set; } = "{}";

		public override string ToString()
		{
			return DtuId + " [" + DtuType + "]";
		}

		public virtual DeviceTcpNet GetClient()
		{
			JObject jObject = JObject.Parse(JsonParameter);
			if (DtuType == "ModbusRtuOverTcp")
			{
				return new ModbusRtuOverTcp("127.0.0.1", 502, jObject["Station"].Value<byte>())
				{
					ConnectionId = DtuId
				};
			}
			if (DtuType == "ModbusTcpNet")
			{
				return new ModbusTcpNet("127.0.0.1", 502, jObject["Station"].Value<byte>())
				{
					ConnectionId = DtuId
				};
			}
			if (DtuType == "MelsecMcNet")
			{
				return new MelsecMcNet("127.0.0.1", 5000)
				{
					ConnectionId = DtuId
				};
			}
			if (DtuType == "MelsecMcAsciiNet")
			{
				return new MelsecMcAsciiNet("127.0.0.1", 5000)
				{
					ConnectionId = DtuId
				};
			}
			if (DtuType == "MelsecA1ENet")
			{
				return new MelsecA1ENet("127.0.0.1", 5000)
				{
					ConnectionId = DtuId
				};
			}
			if (DtuType == "MelsecA1EAsciiNet")
			{
				return new MelsecA1EAsciiNet("127.0.0.1", 5000)
				{
					ConnectionId = DtuId
				};
			}
			if (DtuType == "MelsecA3CNetOverTcp")
			{
				return new MelsecA3CNetOverTcp("127.0.0.1", 5000)
				{
					ConnectionId = DtuId
				};
			}
			if (DtuType == "MelsecFxLinksOverTcp")
			{
				return new MelsecFxLinksOverTcp("127.0.0.1", 5000)
				{
					ConnectionId = DtuId
				};
			}
			if (DtuType == "MelsecFxSerialOverTcp")
			{
				return new MelsecFxSerialOverTcp("127.0.0.1", 5000)
				{
					ConnectionId = DtuId
				};
			}
			if (DtuType == "SiemensS7Net")
			{
				return new SiemensS7Net((SiemensPLCS)Enum.Parse(typeof(SiemensPLCS), jObject["SiemensPLCS"].Value<string>()))
				{
					ConnectionId = DtuId
				};
			}
			if (DtuType == "SiemensFetchWriteNet")
			{
				return new SiemensFetchWriteNet("127.0.0.1", 5000)
				{
					ConnectionId = DtuId
				};
			}
			if (DtuType == "SiemensPPIOverTcp")
			{
				return new SiemensPPIOverTcp("127.0.0.1", 5000)
				{
					ConnectionId = DtuId
				};
			}
			if (DtuType == "OmronFinsNet")
			{
				return new OmronFinsNet("127.0.0.1", 5000)
				{
					ConnectionId = DtuId
				};
			}
			if (DtuType == "OmronHostLinkOverTcp")
			{
				return new OmronHostLinkOverTcp("127.0.0.1", 5000)
				{
					ConnectionId = DtuId
				};
			}
			if (DtuType == "AllenBradleyNet")
			{
				return new AllenBradleyNet("127.0.0.1", 5000)
				{
					ConnectionId = DtuId
				};
			}
			throw new NotImplementedException();
		}
	}
}
