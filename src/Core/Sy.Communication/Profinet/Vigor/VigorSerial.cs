using System.Text.RegularExpressions;
using Sy.Communication.Core;
using Sy.Communication.Core.Device;
using Sy.Communication.Core.IMessage;
using Sy.Communication.Profinet.Vigor.Helper;
using Sy.Communication.Reflection;

namespace Sy.Communication.Profinet.Vigor
{
	public class VigorSerial : DeviceSerialPort
	{
		public byte Station { get; set; }

		public VigorSerial()
		{
			base.ByteTransform = new RegularByteTransform();
			base.WordLength = 1;
			base.ReceiveEmptyDataCount = 5;
		}

		protected override INetMessage GetNewNetMessage()
		{
			return new VigorSerialMessage();
		}

		protected override ushort GetWordLength(string address, int length, int dataTypeLength)
		{
			if (Regex.IsMatch(address, "^C2[0-9][0-9]$"))
			{
				int num = length * dataTypeLength * 2 / 4;
				return (ushort)((num == 0) ? 1 : ((ushort)num));
			}
			return base.GetWordLength(address, length, dataTypeLength);
		}

		[SyMqttApi("ReadByteArray", "")]
		public override OperateResult<byte[]> Read(string address, ushort length)
		{
			return VigorHelper.Read(this, Station, address, length);
		}

		[SyMqttApi("WriteByteArray", "")]
		public override OperateResult Write(string address, byte[] value)
		{
			return VigorHelper.Write(this, Station, address, value);
		}

		[SyMqttApi("ReadBoolArray", "")]
		public override OperateResult<bool[]> ReadBool(string address, ushort length)
		{
			return VigorHelper.ReadBool(this, Station, address, length);
		}

		[SyMqttApi("WriteBoolArray", "")]
		public override OperateResult Write(string address, bool[] value)
		{
			return VigorHelper.Write(this, Station, address, value);
		}

		public override string ToString()
		{
			return $"VigorSerial[{base.PortName}:{base.BaudRate}]";
		}
	}
}
