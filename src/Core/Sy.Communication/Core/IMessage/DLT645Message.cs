using System.IO;
using Sy.Communication.Instrument.DLT.Helper;

namespace Sy.Communication.Core.IMessage
{
	public class DLT645Message : NetMessageBase, INetMessage
	{
		public int ProtocolHeadBytesLength => 10;

		public int GetContentLengthByHeadBytes()
		{
			return base.HeadBytes[9] + 2;
		}

		public override int PependedUselesByteLength(byte[] headByte)
		{
			int num = DLT645Helper.FindHeadCode68H(headByte);
			if (num < 0)
			{
				return 10;
			}
			return num;
		}

		public override bool CheckReceiveDataComplete(byte[] send, MemoryStream ms)
		{
			return DLT645Helper.CheckReceiveDataComplete(ms);
		}
	}
}
