using System.IO.Ports;
using Sy.Communication.Core;
using Sy.Communication.Core.Device;
using Sy.Communication.Core.IMessage;
using Sy.Communication.Profinet.Omron.Helper;
using Sy.Communication.Reflection;

namespace Sy.Communication.Profinet.Omron
{
	public class OmronHostLink : DeviceSerialPort, IHostLink, IReadWriteDevice, IReadWriteNet
	{
		public byte ICF { get; set; } = 0;

		public byte DA2 { get; set; } = 0;

		public byte SA2 { get; set; }

		public byte SID { get; set; } = 0;

		public byte ResponseWaitTime { get; set; } = 48;

		public byte UnitNumber { get; set; }

		public int ReadSplits { get; set; } = 260;

		public OmronPlcType PlcType { get; set; } = OmronPlcType.CSCJ;

		public OmronHostLink()
		{
			base.ByteTransform = new RegularByteTransform(DataFormat.CDAB);
			base.WordLength = 1;
			base.ByteTransform.IsStringReverseByteWord = true;
			LogMsgFormatBinary = false;
			base.ReceiveEmptyDataCount = 5;
		}

		protected override INetMessage GetNewNetMessage()
		{
			return new SpecifiedCharacterMessage(13);
		}

		public override OperateResult<byte[]> UnpackResponseContent(byte[] send, byte[] response)
		{
			return OmronHostLinkHelper.ResponseValidAnalysis(send, response);
		}

		public override void SerialPortInni(string portName)
		{
			base.SerialPortInni(portName);
		}

		public override void SerialPortInni(string portName, int baudRate)
		{
			base.SerialPortInni(portName, baudRate, 7, StopBits.One, Parity.Even);
		}

		[SyMqttApi("ReadByteArray", "")]
		public override OperateResult<byte[]> Read(string address, ushort length)
		{
			return OmronHostLinkHelper.Read(this, address, length);
		}

		[SyMqttApi("WriteByteArray", "")]
		public override OperateResult Write(string address, byte[] value)
		{
			return OmronHostLinkHelper.Write(this, address, value);
		}

		public OperateResult<byte[]> Read(string[] address)
		{
			return OmronHostLinkHelper.Read(this, address);
		}

		[SyMqttApi("ReadBoolArray", "")]
		public override OperateResult<bool[]> ReadBool(string address, ushort length)
		{
			return OmronHostLinkHelper.ReadBool(this, address, length);
		}

		[SyMqttApi("WriteBoolArray", "")]
		public override OperateResult Write(string address, bool[] values)
		{
			return OmronHostLinkHelper.Write(this, address, values);
		}

		public override string ToString()
		{
			return $"OmronHostLink[{base.PortName}:{base.BaudRate}]";
		}
	}
}
