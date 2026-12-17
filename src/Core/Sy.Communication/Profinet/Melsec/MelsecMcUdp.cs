using Sy.Communication.Core;
using Sy.Communication.Core.Pipe;
using Sy.Communication.Profinet.Melsec.Helper;

namespace Sy.Communication.Profinet.Melsec
{
	public class MelsecMcUdp : MelsecMcNet, IReadWriteMc, IReadWriteDevice, IReadWriteNet
	{
		public MelsecMcUdp()
			: this("127.0.0.1", 6000)
		{
		}

		public MelsecMcUdp(string ipAddress, int port)
		{
			base.WordLength = 1;
			base.ByteTransform = new RegularByteTransform();
			CommunicationPipe = new PipeUdpNet();
			IpAddress = ipAddress;
			Port = port;
		}

		public override string ToString()
		{
			return $"MelsecMcUdp[{IpAddress}:{Port}]";
		}
	}
}
