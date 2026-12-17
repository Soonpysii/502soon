using Sy.Communication.Reflection;

namespace Sy.Communication.Profinet.Keyence
{
	internal interface IKeyenceSR2000Series
	{
		[SyMqttApi]
		OperateResult<string> ReadBarcode();

		[SyMqttApi]
		OperateResult Reset();

		[SyMqttApi]
		OperateResult OpenIndicator();

		[SyMqttApi]
		OperateResult CloseIndicator();

		[SyMqttApi]
		OperateResult<string> ReadVersion();

		[SyMqttApi]
		OperateResult<string> ReadCommandState();

		[SyMqttApi]
		OperateResult<string> ReadErrorState();

		[SyMqttApi]
		OperateResult<bool> CheckInput(int number);

		[SyMqttApi]
		OperateResult SetOutput(int number, bool value);

		[SyMqttApi]
		OperateResult<int[]> ReadRecord();

		[SyMqttApi]
		OperateResult Lock();

		[SyMqttApi]
		OperateResult UnLock();

		[SyMqttApi]
		OperateResult<string> ReadCustomer(string command);
	}
}
