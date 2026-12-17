using System.IO;
using Sy.Communication.ModBus;

namespace Sy.Communication.Core.IMessage
{
	public class ModbusRtuMessage : NetMessageBase, INetMessage
	{
		public int ProtocolHeadBytesLength => -1;

		public bool StationCheckMacth { get; set; } = true;

		public ModbusRtuMessage(bool stationCheck)
		{
			StationCheckMacth = stationCheck;
		}

		public int GetContentLengthByHeadBytes()
		{
			return 0;
		}

		public override bool CheckReceiveDataComplete(byte[] send, MemoryStream ms)
		{
			return ModbusInfo.CheckRtuReceiveDataComplete(send, ms.ToArray());
		}

		public override int CheckMessageMatch(byte[] send, byte[] receive)
		{
			if (!StationCheckMacth)
			{
				return 1;
			}
			return ModbusInfo.CheckRtuMessageMatch(send, receive);
		}
	}
}
