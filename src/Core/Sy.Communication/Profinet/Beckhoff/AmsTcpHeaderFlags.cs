namespace Sy.Communication.Profinet.Beckhoff
{
	public enum AmsTcpHeaderFlags : ushort
	{
		Command = 0,
		PortClose = 1,
		PortConnect = 0x1000,
		RouterNotification = 4097,
		GetLocalNetId = 4098
	}
}
