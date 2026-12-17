using System;
using System.Collections.Generic;
using System.Threading;
using Sy.Communication.Core;

namespace Sy.Communication.Algorithms.ConnectPool
{
	public class ConnectPool<TConnector> where TConnector : IConnector
	{
		private Func<TConnector> CreateConnector = null;

		private int maxConnector = 10;

		private int usedConnector = 0;

		private int usedConnectorMax = 0;

		private int expireTime = 30;

		private bool canGetConnector = true;

		private Timer timerCheck = null;

		private object listLock;

		private List<TConnector> connectors = null;

		public int MaxConnector
		{
			get
			{
				return maxConnector;
			}
			set
			{
				maxConnector = value;
			}
		}

		public int ConectionExpireTime
		{
			get
			{
				return expireTime;
			}
			set
			{
				expireTime = value;
			}
		}

		public int UsedConnector => usedConnector;

		public int UseConnectorMax => usedConnectorMax;

		public ConnectPool(Func<TConnector> createConnector)
		{
			CreateConnector = createConnector;
			listLock = new object();
			connectors = new List<TConnector>();
			timerCheck = new Timer(TimerCheckBackground, null, 10000, 30000);
		}

		public TConnector GetAvailableConnector()
		{
			while (!canGetConnector)
			{
				SyHelper.ThreadSleep(20);
			}
			TConnector val = default(TConnector);
			lock (listLock)
			{
				TConnector val2;
				for (int i = 0; i < connectors.Count; i++)
				{
					val2 = connectors[i];
					if (!val2.IsConnectUsing)
					{
						val2 = connectors[i];
						val2.IsConnectUsing = true;
						val = connectors[i];
						break;
					}
				}
				if (val == null)
				{
					val = CreateConnector();
					val.IsConnectUsing = true;
					 TConnector reference =  val;
					val2 = default(TConnector);
					if (val2 == null)
					{
						val2 = reference;
						reference =  val2;
					}
					reference.LastUseTime = DateTime.Now;
					val.Open();
					connectors.Add(val);
					usedConnector = connectors.Count;
					if (usedConnector > usedConnectorMax)
					{
						usedConnectorMax = usedConnector;
					}
					if (usedConnector == maxConnector)
					{
						canGetConnector = false;
					}
				}
				 TConnector reference2 =  val;
				val2 = default(TConnector);
				if (val2 == null)
				{
					val2 = reference2;
					reference2 =  val2;
				}
				reference2.LastUseTime = DateTime.Now;
			}
			return val;
		}

		public void ReturnConnector(TConnector connector)
		{
			lock (listLock)
			{
				int num = connectors.IndexOf(connector);
				if (num != -1)
				{
					TConnector val = connectors[num];
					val.IsConnectUsing = false;
				}
			}
		}

		public void ResetAllConnector()
		{
			lock (listLock)
			{
				for (int num = connectors.Count - 1; num >= 0; num--)
				{
					connectors[num].Close();
					connectors.RemoveAt(num);
				}
			}
		}

		private void TimerCheckBackground(object obj)
		{
			lock (listLock)
			{
				for (int num = connectors.Count - 1; num >= 0; num--)
				{
					if ((DateTime.Now - connectors[num].LastUseTime).TotalSeconds > (double)expireTime && !connectors[num].IsConnectUsing)
					{
						connectors[num].Close();
						connectors.RemoveAt(num);
					}
				}
				usedConnector = connectors.Count;
				if (usedConnector < MaxConnector)
				{
					canGetConnector = true;
				}
			}
		}
	}
}
