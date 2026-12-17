using System.Text;
using Sy.Communication.Core.Net;
using Sy.Communication.Core.Pipe;

namespace Sy.Communication.Profinet.Sick
{
	public class SickIcrTcpServer : CommunicationServer
	{
		public delegate void ReceivedBarCodeDelegate(string ipAddress, string barCode);

		public event ReceivedBarCodeDelegate OnReceivedBarCode;

		public SickIcrTcpServer()
		{
			base.OnPipeMessageReceived += SickIcrTcpServer_OnPipeMessageReceived;
		}

		private void SickIcrTcpServer_OnPipeMessageReceived(PipeSession session, byte[] buffer)
		{
			string ipAddress = string.Empty;
			PipeTcpNet pipeTcpNet = session.Communication as PipeTcpNet;
			if (pipeTcpNet != null)
			{
				ipAddress = pipeTcpNet.IpAddress;
			}
			if (session != null)
			{
				base.LogNet?.WriteDebug(ToString(), $"<{session.Communication}> Recv: " + buffer.ToHexString(' '));
			}
			this.OnReceivedBarCode?.Invoke(ipAddress, TranslateCode(Encoding.ASCII.GetString(buffer)));
		}

		private string TranslateCode(string code)
		{
			StringBuilder stringBuilder = new StringBuilder("");
			for (int i = 0; i < code.Length; i++)
			{
				if (char.IsLetterOrDigit(code, i))
				{
					stringBuilder.Append(code[i]);
				}
			}
			return stringBuilder.ToString();
		}

		public override string ToString()
		{
			return $"SickIcrTcpServer[{base.Port}]";
		}
	}
}
