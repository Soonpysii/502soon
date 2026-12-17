namespace Sy.Communication.Core.IMessage
{
	public class AlienMessage : NetMessageBase, INetMessage
	{
		public int ProtocolHeadBytesLength => 5;

		public override bool CheckHeadBytesLegal(byte[] token)
		{
			if (base.HeadBytes == null)
			{
				return true;
			}
			if (base.HeadBytes[0] == 72)
			{
				return true;
			}
			return false;
		}

		public int GetContentLengthByHeadBytes()
		{
			return base.HeadBytes[3] * 256 + base.HeadBytes[4];
		}
	}
}
