using System.Threading.Tasks;
using Sy.Communication.Profinet.AllenBradley;
using Sy.Communication.Reflection;

namespace Sy.Communication.Profinet.Melsec
{
	public class MelsecCipNet : AllenBradleyNet
	{
		public MelsecCipNet()
		{
		}

		public MelsecCipNet(string ipAddress, int port = 44818)
			: base(ipAddress, port)
		{
		}

		[SyMqttApi("ReadByteArray", "")]
		public override OperateResult<byte[]> Read(string address, ushort length)
		{
			return Read(new string[1] { address }, new ushort[1] { length });
		}

		public override async Task<OperateResult<byte[]>> ReadAsync(string address, ushort length)
		{
			return await ReadAsync(new string[1] { address }, new ushort[1] { length });
		}
	}
}
