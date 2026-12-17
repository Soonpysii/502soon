using Sy.Communication.Core.Net;
using Sy.Communication.Reflection;

namespace Sy.Communication.Profinet.Keyence
{
	public class KeyenceSR2000SeriesTcp : NetworkDoubleBase, IKeyenceSR2000Series
	{
		public KeyenceSR2000SeriesTcp()
		{
			base.ReceiveTimeOut = 10000;
			base.SleepTime = 20;
		}

		public KeyenceSR2000SeriesTcp(string ipAddress, int port)
			: this()
		{
			IpAddress = ipAddress;
			Port = port;
		}

		[SyMqttApi]
		public OperateResult<string> ReadBarcode()
		{
			return KeyenceSR2000Helper.ReadBarcode(ReadFromCoreServer);
		}

		[SyMqttApi]
		public OperateResult Reset()
		{
			return KeyenceSR2000Helper.Reset(ReadFromCoreServer);
		}

		[SyMqttApi]
		public OperateResult OpenIndicator()
		{
			return KeyenceSR2000Helper.OpenIndicator(ReadFromCoreServer);
		}

		[SyMqttApi]
		public OperateResult CloseIndicator()
		{
			return KeyenceSR2000Helper.CloseIndicator(ReadFromCoreServer);
		}

		[SyMqttApi]
		public OperateResult<string> ReadVersion()
		{
			return KeyenceSR2000Helper.ReadVersion(ReadFromCoreServer);
		}

		[SyMqttApi]
		public OperateResult<string> ReadCommandState()
		{
			return KeyenceSR2000Helper.ReadCommandState(ReadFromCoreServer);
		}

		[SyMqttApi]
		public OperateResult<string> ReadErrorState()
		{
			return KeyenceSR2000Helper.ReadErrorState(ReadFromCoreServer);
		}

		[SyMqttApi]
		public OperateResult<bool> CheckInput(int number)
		{
			return KeyenceSR2000Helper.CheckInput(number, ReadFromCoreServer);
		}

		[SyMqttApi]
		public OperateResult SetOutput(int number, bool value)
		{
			return KeyenceSR2000Helper.SetOutput(number, value, ReadFromCoreServer);
		}

		[SyMqttApi]
		public OperateResult<int[]> ReadRecord()
		{
			return KeyenceSR2000Helper.ReadRecord(ReadFromCoreServer);
		}

		[SyMqttApi]
		public OperateResult Lock()
		{
			return KeyenceSR2000Helper.Lock(ReadFromCoreServer);
		}

		[SyMqttApi]
		public OperateResult UnLock()
		{
			return KeyenceSR2000Helper.UnLock(ReadFromCoreServer);
		}

		[SyMqttApi]
		public OperateResult<string> ReadCustomer(string command)
		{
			return KeyenceSR2000Helper.ReadCustomer(command, ReadFromCoreServer);
		}

		public override string ToString()
		{
			return $"KeyenceSR2000SeriesTcp[{IpAddress}:{Port}]";
		}
	}
}
