using System;

namespace Sy.Communication.Core.IMessage
{
	public class ModbusTcpMessage : NetMessageBase, INetMessage
	{
		public int ProtocolHeadBytesLength => 8;

		public bool IsCheckMessageId { get; set; } = true;

		public int GetContentLengthByHeadBytes()
		{
			if (base.HeadBytes?.Length >= ProtocolHeadBytesLength)
			{
				int num = base.HeadBytes[4] * 256 + base.HeadBytes[5];
				if (num == 0)
				{
					base.HeadBytes = base.HeadBytes.RemoveBegin(1);
					return base.HeadBytes[4] * 256 + base.HeadBytes[5] - 1;
				}
				return Math.Min(num - 2, 300);
			}
			return 0;
		}

		public override int CheckMessageMatch(byte[] send, byte[] receive)
		{
			if (!IsCheckMessageId)
			{
				return 1;
			}
			if (send == null)
			{
				return 1;
			}
			if (receive == null)
			{
				return 1;
			}
			if (send.Length < 8 || receive.Length < 8)
			{
				return 1;
			}
			if (send[0] == receive[0] && send[1] == receive[1])
			{
				return 1;
			}
			return -1;
		}

		public override int GetHeadBytesIdentity()
		{
			return base.HeadBytes[0] * 256 + base.HeadBytes[1];
		}
	}
}
