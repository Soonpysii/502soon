using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Threading;
using Sy.Communication.Core;
using Sy.Communication.LogNet;
using Sy.Communication.Reflection;
using Newtonsoft.Json;

namespace Sy.Communication
{
	public class SyTimeOut
	{
		private static long syTimeoutId;

		private static List<SyTimeOut> WaitHandleTimeOut;

		private static object listLock;

		private static Thread threadCheckTimeOut;

		private static long threadUniqueId;

		private static DateTime threadActiveTime;

		private static int activeDisableCount;

		public static long TimeoutDealCount;

		private static bool isLinuxPlatform;

		public long UniqueId { get; private set; }

		public DateTime StartTime { get; set; }

		public bool IsSuccessful { get; set; }

		public int DelayTime { get; set; }

		[JsonIgnore]
		public Socket WorkSocket { get; set; }

		public bool IsTimeout { get; set; }

		public static ILogNet TimeoutLogNet { get; set; }

		[SyMqttApi(Description = "Get the number of current check timeout objects", HttpMethod = "GET")]
		public static int TimeOutCheckCount => WaitHandleTimeOut.Count;

		public SyTimeOut()
		{
			UniqueId = Interlocked.Increment(ref syTimeoutId);
			StartTime = DateTime.Now;
			IsSuccessful = false;
			IsTimeout = false;
		}

		public TimeSpan GetConsumeTime()
		{
			return DateTime.Now - StartTime;
		}

		public override string ToString()
		{
			return $"SyTimeOut[{DelayTime}]";
		}

		public static void HandleTimeOutCheck(SyTimeOut timeOut)
		{
			lock (listLock)
			{
				if ((DateTime.Now - threadActiveTime).TotalSeconds > 60.0)
				{
					threadActiveTime = DateTime.Now;
					if (Interlocked.Increment(ref activeDisableCount) >= 2)
					{
						CreateTimeoutCheckThread();
					}
				}
				WaitHandleTimeOut.Add(timeOut);
			}
		}

		[SyMqttApi(Description = "Get the current list of all waiting timeout check objects, do not manually change the property value of the object", HttpMethod = "GET")]
		public static SyTimeOut[] GetSyTimeOutsSnapShoot()
		{
			lock (listLock)
			{
				return WaitHandleTimeOut.ToArray();
			}
		}

		public static SyTimeOut HandleTimeOutCheck(Socket socket, int timeout)
		{
			SyTimeOut syTimeOut = new SyTimeOut
			{
				DelayTime = timeout,
				IsSuccessful = false,
				StartTime = DateTime.Now,
				WorkSocket = socket
			};
			if (timeout > 0)
			{
				HandleTimeOutCheck(syTimeOut);
			}
			return syTimeOut;
		}

		static SyTimeOut()
		{
			syTimeoutId = 0L;
			WaitHandleTimeOut = new List<SyTimeOut>(128);
			listLock = new object();
			threadUniqueId = 0L;
			activeDisableCount = 0;
			TimeoutDealCount = 0L;
			isLinuxPlatform = false;
			CreateTimeoutCheckThread();
		}

		private static void CreateTimeoutCheckThread()
		{
			threadActiveTime = DateTime.Now;
			try
			{
				threadCheckTimeOut?.Abort();
			}
			catch
			{
			}
			threadCheckTimeOut = new Thread(CheckTimeOut);
			threadCheckTimeOut.IsBackground = true;
			threadCheckTimeOut.Priority = ThreadPriority.AboveNormal;
			threadCheckTimeOut.Start(Interlocked.Increment(ref threadUniqueId));
		}

		private static void CheckTimeOut(object obj)
		{
			long num = (long)obj;
			TimeoutLogNet?.WriteInfo("Sy.Communication.TimeoutThread", $"ID[{num}] CheckTimeOut start.");
			while (true)
			{
				SyHelper.ThreadSleep(100);
				if (num != threadUniqueId)
				{
					break;
				}
				threadActiveTime = DateTime.Now;
				activeDisableCount = 0;
				lock (listLock)
				{
					for (int num2 = WaitHandleTimeOut.Count - 1; num2 >= 0; num2--)
					{
						SyTimeOut syTimeOut = WaitHandleTimeOut[num2];
						if (syTimeOut.IsSuccessful)
						{
							WaitHandleTimeOut.RemoveAt(num2);
							Interlocked.Increment(ref TimeoutDealCount);
						}
						else
						{
							double num3 = (DateTime.Now - syTimeOut.StartTime).TotalMilliseconds;
							if (num3 < 0.0)
							{
								syTimeOut.StartTime = DateTime.Now;
								num3 = 0.0;
							}
							if (num3 > (double)syTimeOut.DelayTime)
							{
								if (!syTimeOut.IsSuccessful)
								{
									if (isLinuxPlatform)
									{
										try
										{
											syTimeOut.WorkSocket?.Disconnect(reuseSocket: false);
										}
										catch
										{
										}
									}
									syTimeOut.WorkSocket?.Close();
									syTimeOut.IsTimeout = true;
								}
								WaitHandleTimeOut.RemoveAt(num2);
								Interlocked.Increment(ref TimeoutDealCount);
							}
						}
					}
				}
			}
			TimeoutLogNet?.WriteWarn("Sy.Communication.TimeoutThread", $"ID[{num}] break not same as {threadUniqueId}");
		}
	}
}
