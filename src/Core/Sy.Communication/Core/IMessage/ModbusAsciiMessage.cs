using System.IO;
using Sy.Communication.ModBus;

namespace Sy.Communication.Core.IMessage
{
	public class ModbusAsciiMessage : NetMessageBase, INetMessage
	{
		public int ProtocolHeadBytesLength => -1;

		public int GetContentLengthByHeadBytes()
		{
			return 0;
		}

		public override bool CheckReceiveDataComplete(byte[] send, MemoryStream ms)
		{
			return ModbusInfo.CheckAsciiReceiveDataComplete(ms.ToArray());
		}
	}
}
