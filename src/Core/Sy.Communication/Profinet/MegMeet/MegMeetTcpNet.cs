using System.Threading.Tasks;
using Sy.Communication.Core;
using Sy.Communication.ModBus;
using Sy.Communication.Reflection;

namespace Sy.Communication.Profinet.MegMeet
{
	public class MegMeetTcpNet : ModbusTcpNet
	{
		public MegMeetTcpNet()
		{
			base.DataFormat = DataFormat.CDAB;
		}

		public MegMeetTcpNet(string ipAddress, int port = 502, byte station = 1)
			: base(ipAddress, port, station)
		{
			base.DataFormat = DataFormat.CDAB;
		}

		[SyMqttApi("ReadBoolArray", "")]
		public override OperateResult<bool[]> ReadBool(string address, ushort length)
		{
			return MegMeetHelper.ReadBool(base.ReadBool, address, length);
		}

		[SyMqttApi("ReadByteArray", "")]
		public override OperateResult<byte[]> Read(string address, ushort length)
		{
			return MegMeetHelper.Read(base.Read, address, length);
		}

		public override async Task<OperateResult<bool[]>> ReadBoolAsync(string address, ushort length)
		{
			return await MegMeetHelper.ReadBoolAsync((string address, ushort length) => base.ReadBoolAsync(address, length), address, length);
		}

		public override async Task<OperateResult<byte[]>> ReadAsync(string address, ushort length)
		{
			return await MegMeetHelper.ReadAsync((string address, ushort length) => base.ReadAsync(address, length), address, length);
		}

		public override OperateResult<string> TranslateToModbusAddress(string address, byte modbusCode)
		{
			return MegMeetHelper.PraseMegMeetAddress(address, modbusCode);
		}

		public override string ToString()
		{
			return $"MegMeetTcpNet[{IpAddress}:{Port}]";
		}
	}
}
