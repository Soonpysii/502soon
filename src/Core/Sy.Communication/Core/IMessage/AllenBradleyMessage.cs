using System;

namespace Sy.Communication.Core.IMessage
{
	public class AllenBradleyMessage : NetMessageBase, INetMessage
	{
		public int ProtocolHeadBytesLength => 24;

		public int GetContentLengthByHeadBytes()
		{
			return BitConverter.ToUInt16(base.HeadBytes, 2);
		}
	}
}
