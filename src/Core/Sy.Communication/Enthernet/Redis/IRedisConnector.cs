using System;
using Sy.Communication.Algorithms.ConnectPool;

namespace Sy.Communication.Enthernet.Redis
{
	public class IRedisConnector : IConnector
	{
		public bool IsConnectUsing { get; set; }

		public string GuidToken { get; set; }

		public DateTime LastUseTime { get; set; }

		public RedisClient Redis { get; set; }

		public void Close()
		{
			Redis?.ConnectClose();
		}

		public void Open()
		{
			Redis?.SetPersistentConnection();
		}
	}
}
