using Sy.Communication.Core;
using Sy.Communication.Core.Pipe;
using Sy.Communication.Profinet.YASKAWA.Helper;

namespace Sy.Communication.Profinet.YASKAWA
{
	public class MemobusUdpNet : MemobusTcpNet, IMemobus, IReadWriteDevice, IReadWriteNet
	{
		public MemobusUdpNet()
		{
			CommunicationPipe = new PipeUdpNet();
		}

		public MemobusUdpNet(string ipAddress, int port = 502)
			: this()
		{
			IpAddress = ipAddress;
			Port = port;
		}

		public override string ToString()
		{
			return $"MemobusUdpNet[{IpAddress}:{Port}]";
		}
	}
}
