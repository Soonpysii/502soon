using System.Threading.Tasks;
using Sy.Communication.Core;
using Sy.Communication.ModBus;
using Sy.Communication.Profinet.Delta.Helper;
using Sy.Communication.Reflection;

namespace Sy.Communication.Profinet.Delta
{
	public class DeltaTcpNet : ModbusTcpNet, IDelta, IReadWriteDevice, IReadWriteNet
	{
		public DeltaSeries Series { get; set; } = DeltaSeries.Dvp;

		public DeltaTcpNet()
		{
			base.ByteTransform.DataFormat = DataFormat.CDAB;
		}

		public DeltaTcpNet(string ipAddress, int port = 502, byte station = 1)
			: base(ipAddress, port, station)
		{
			base.ByteTransform.DataFormat = DataFormat.CDAB;
		}

		public override OperateResult<string> TranslateToModbusAddress(string address, byte modbusCode)
		{
			return DeltaHelper.TranslateToModbusAddress(this, address, modbusCode);
		}

		[SyMqttApi("ReadBoolArray", "")]
		public override OperateResult<bool[]> ReadBool(string address, ushort length)
		{
			return DeltaHelper.ReadBool(this, base.ReadBool, address, length);
		}

		[SyMqttApi("WriteBoolArray", "")]
		public override OperateResult Write(string address, bool[] values)
		{
			return DeltaHelper.Write(this, base.Write, address, values);
		}

		[SyMqttApi("WriteBool", "")]
		public override OperateResult Write(string address, bool value)
		{
			return base.Write(address, value);
		}

		[SyMqttApi("ReadByteArray", "")]
		public override OperateResult<byte[]> Read(string address, ushort length)
		{
			return DeltaHelper.Read(this, base.Read, address, length);
		}

		[SyMqttApi("WriteByteArray", "")]
		public override OperateResult Write(string address, byte[] value)
		{
			return DeltaHelper.Write(this, base.Write, address, value);
		}

		public override async Task<OperateResult<bool[]>> ReadBoolAsync(string address, ushort length)
		{
			return await DeltaHelper.ReadBoolAsync(this, (string address, ushort length) => base.ReadBoolAsync(address, length), address, length);
		}

		public override async Task<OperateResult> WriteAsync(string address, bool[] values)
		{
			return await DeltaHelper.WriteAsync(this, (string address, bool[] values) => base.WriteAsync(address, values), address, values);
		}

		public override async Task<OperateResult<byte[]>> ReadAsync(string address, ushort length)
		{
			return await DeltaHelper.ReadAsync(this, (string address, ushort length) => base.ReadAsync(address, length), address, length);
		}

		public override async Task<OperateResult> WriteAsync(string address, byte[] value)
		{
			return await DeltaHelper.WriteAsync(this, (string address, byte[] value) => base.WriteAsync(address, value), address, value);
		}

		public override string ToString()
		{
			return $"DeltaTcpNet[{IpAddress}:{Port}]";
		}
	}
}
