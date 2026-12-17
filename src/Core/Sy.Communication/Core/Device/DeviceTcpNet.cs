using System;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using Sy.Communication.Core.Pipe;
using Sy.Communication.Reflection;

namespace Sy.Communication.Core.Device
{
	public class DeviceTcpNet : DeviceCommunication
	{
		private PipeTcpNet pipeTcpNet;

		private Lazy<Ping> ping = new Lazy<Ping>(() => new Ping());

		[SyMqttApi(HttpMethod = "GET", Description = "Gets or sets the timeout for the connection, in milliseconds")]
		public virtual int ConnectTimeOut
		{
			get
			{
				return (CommunicationPipe as PipeTcpNet)?.ConnectTimeOut ?? pipeTcpNet.ConnectTimeOut;
			}
			set
			{
				PipeTcpNet pipeTcpNet = default(PipeTcpNet);
				int num;
				if (value >= 0)
				{
					pipeTcpNet = CommunicationPipe as PipeTcpNet;
					num = ((pipeTcpNet != null) ? 1 : 0);
				}
				else
				{
					num = 0;
				}
				if (num != 0)
				{
					pipeTcpNet.ConnectTimeOut = value;
				}
			}
		}

		[SyMqttApi(HttpMethod = "GET", Description = "Get or set the IP address of the remote server. If it is a local test, then it needs to be set to 127.0.0.1")]
		public virtual string IpAddress
		{
			get
			{
				PipeTcpNet pipeTcpNet = CommunicationPipe as PipeTcpNet;
				if (pipeTcpNet != null)
				{
					return pipeTcpNet.IpAddress;
				}
				return this.pipeTcpNet.IpAddress;
			}
			set
			{
				PipeTcpNet pipeTcpNet = CommunicationPipe as PipeTcpNet;
				if (pipeTcpNet != null)
				{
					pipeTcpNet.IpAddress = value;
				}
			}
		}

		[SyMqttApi(HttpMethod = "GET", Description = "Gets or sets the port number of the server. The specific value depends on the configuration of the other party.")]
		public virtual int Port
		{
			get
			{
				return (CommunicationPipe as PipeTcpNet)?.Port ?? pipeTcpNet.Port;
			}
			set
			{
				PipeTcpNet pipeTcpNet = CommunicationPipe as PipeTcpNet;
				if (pipeTcpNet != null)
				{
					pipeTcpNet.Port = value;
				}
			}
		}

		public IPEndPoint LocalBinding
		{
			get
			{
				PipeTcpNet pipeTcpNet = CommunicationPipe as PipeTcpNet;
				if (pipeTcpNet != null)
				{
					return pipeTcpNet.LocalBinding;
				}
				return this.pipeTcpNet.LocalBinding;
			}
			set
			{
				PipeTcpNet pipeTcpNet = CommunicationPipe as PipeTcpNet;
				if (pipeTcpNet != null)
				{
					pipeTcpNet.LocalBinding = value;
				}
			}
		}

		public int SocketKeepAliveTime
		{
			get
			{
				return (CommunicationPipe as PipeTcpNet)?.SocketKeepAliveTime ?? pipeTcpNet.SocketKeepAliveTime;
			}
			set
			{
				PipeTcpNet pipeTcpNet = CommunicationPipe as PipeTcpNet;
				if (pipeTcpNet != null)
				{
					pipeTcpNet.SocketKeepAliveTime = value;
				}
			}
		}

		public DeviceTcpNet()
			: this("127.0.0.1", 5000)
		{
		}

		public DeviceTcpNet(string ipAddress, int port)
		{
			pipeTcpNet = new PipeTcpNet();
			pipeTcpNet.IpAddress = ipAddress;
			pipeTcpNet.Port = port;
			CommunicationPipe = pipeTcpNet;
		}

		[Obsolete]
		public void SetPersistentConnection()
		{
		}

		public IPStatus IpAddressPing()
		{
			return ping.Value.Send(IpAddress).Status;
		}

		public OperateResult ConnectServer()
		{
			CommunicationPipe?.CloseCommunication();
			OperateResult<bool> operateResult = CommunicationPipe.OpenCommunication();
			if (!operateResult.IsSuccess)
			{
				return operateResult;
			}
			base.LogNet?.WriteDebug(ToString(), StringResources.Language.ConnectedSuccess);
			if (operateResult.Content)
			{
				return InitializationOnConnect();
			}
			return OperateResult.CreateSuccessResult();
		}

		public async Task<OperateResult> ConnectServerAsync()
		{
			await CommunicationPipe.CloseCommunicationAsync().ConfigureAwait(continueOnCapturedContext: false);
			OperateResult<bool> open = await CommunicationPipe.OpenCommunicationAsync().ConfigureAwait(continueOnCapturedContext: false);
			if (!open.IsSuccess)
			{
				return open;
			}
			base.LogNet?.WriteDebug(ToString(), StringResources.Language.ConnectedSuccess);
			if (open.Content)
			{
				return await InitializationOnConnectAsync().ConfigureAwait(continueOnCapturedContext: false);
			}
			return OperateResult.CreateSuccessResult();
		}

		public OperateResult ConnectClose()
		{
			OperateResult operateResult = ExtraOnDisconnect();
			if (!operateResult.IsSuccess)
			{
				return operateResult;
			}
			base.LogNet?.WriteDebug(ToString(), StringResources.Language.Close);
			return CommunicationPipe.CloseCommunication();
		}

		public async Task<OperateResult> ConnectCloseAsync()
		{
			OperateResult result = await ExtraOnDisconnectAsync().ConfigureAwait(continueOnCapturedContext: false);
			if (!result.IsSuccess)
			{
				return result;
			}
			base.LogNet?.WriteDebug(ToString(), StringResources.Language.Close);
			return await CommunicationPipe.CloseCommunicationAsync().ConfigureAwait(continueOnCapturedContext: false);
		}

		public override string ToString()
		{
			return $"DeviceTcpNet<{base.ByteTransform}>{{{CommunicationPipe}}}";
		}
	}
}
