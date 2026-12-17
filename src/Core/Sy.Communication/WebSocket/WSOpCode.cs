namespace Sy.Communication.WebSocket
{
	public enum WSOpCode
	{
		ContinuousMessageFragment = 0,
		TextMessageFragment = 1,
		BinaryMessageFragment = 2,
		ConnectionClose = 8,
		HeartbeatPing = 9,
		HeartbeatPong = 10
	}
}
