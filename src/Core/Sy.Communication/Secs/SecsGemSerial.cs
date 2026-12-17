using Sy.Communication.BasicFramework;
using Sy.Communication.Core;
using Sy.Communication.Core.Device;

namespace Sy.Communication.Secs
{
	public class SecsGemSerial : DeviceSerialPort
	{
		private SoftIncrementCount incrementCount;

		public SecsGemSerial()
		{
			incrementCount = new SoftIncrementCount(4294967295L, 0L);
			base.ByteTransform = new ReverseBytesTransform();
			base.WordLength = 2;
		}

		public OperateResult<byte[]> ExecuteCommand(byte[] command)
		{
			OperateResult<byte[]> operateResult = ReadFromCoreServer(new byte[1] { 5 });
			if (!operateResult.IsSuccess)
			{
				return operateResult;
			}
			if (operateResult.Content[0] != 4)
			{
				return new OperateResult<byte[]>($"Send Enq to device, but receive [{operateResult.Content[0]}], need receive [EOT]");
			}
			OperateResult<byte[]> operateResult2;
			do
			{
				operateResult2 = ReadFromCoreServer(command);
			}
			while (operateResult2.IsSuccess);
			return operateResult2;
		}
	}
}
