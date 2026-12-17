namespace Sy.Communication.Secs.Types
{
	public interface ISecs
	{
		OperateResult SendByCommand(byte stream, byte function, byte[] data, bool back);

		OperateResult SendByCommand(byte stream, byte function, SecsValue data, bool back);

		OperateResult<SecsMessage> ReadSecsMessage(byte stream, byte function, byte[] data, bool back);

		OperateResult<SecsMessage> ReadSecsMessage(byte stream, byte function, SecsValue data, bool back);
	}
}
