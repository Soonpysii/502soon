using Sy.Communication.Core;
using Sy.Communication.Core.Device;
using Sy.Communication.Profinet.Melsec.Helper;
using Sy.Communication.Reflection;

namespace Sy.Communication.Profinet.Melsec
{
	public class MelsecA3CNet : DeviceSerialPort, IReadWriteA3C, IReadWriteDevice, IReadWriteNet
	{
		private byte station = 0;

		public byte Station
		{
			get
			{
				return station;
			}
			set
			{
				station = value;
			}
		}

		public bool SumCheck { get; set; } = true;

		public int Format { get; set; } = 1;

		public bool EnableWriteBitToWordRegister { get; set; }

		public MelsecA3CNet()
		{
			base.ByteTransform = new RegularByteTransform();
			base.WordLength = 1;
		}

		[SyMqttApi("ReadByteArray", "")]
		public override OperateResult<byte[]> Read(string address, ushort length)
		{
			return MelsecA3CNetHelper.Read(this, address, length);
		}

		[SyMqttApi("WriteByteArray", "")]
		public override OperateResult Write(string address, byte[] value)
		{
			return MelsecA3CNetHelper.Write(this, address, value);
		}

		[SyMqttApi("ReadBoolArray", "")]
		public override OperateResult<bool[]> ReadBool(string address, ushort length)
		{
			return MelsecA3CNetHelper.ReadBool(this, address, length);
		}

		[SyMqttApi("WriteBoolArray", "")]
		public override OperateResult Write(string address, bool[] value)
		{
			return MelsecA3CNetHelper.Write(this, address, value);
		}

		[SyMqttApi]
		public OperateResult RemoteRun()
		{
			return MelsecA3CNetHelper.RemoteRun(this);
		}

		[SyMqttApi]
		public OperateResult RemoteStop()
		{
			return MelsecA3CNetHelper.RemoteStop(this);
		}

		[SyMqttApi]
		public OperateResult<string> ReadPlcType()
		{
			return MelsecA3CNetHelper.ReadPlcType(this);
		}

		public override string ToString()
		{
			return $"MelsecA3CNet[{base.PortName}:{base.BaudRate}]";
		}
	}
}
