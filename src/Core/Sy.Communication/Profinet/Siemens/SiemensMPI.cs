using System;
using Sy.Communication.BasicFramework;
using Sy.Communication.Core;
using Sy.Communication.Core.Address;
using Sy.Communication.Core.Device;
using Sy.Communication.Core.Pipe;

namespace Sy.Communication.Profinet.Siemens
{
	public class SiemensMPI : DeviceSerialPort
	{
		private byte station = 2;

		private byte[] readConfirm = new byte[15]
		{
			104, 8, 8, 104, 130, 128, 92, 22, 2, 176,
			7, 0, 45, 22, 229
		};

		private byte[] writeConfirm = new byte[15]
		{
			104, 8, 8, 104, 130, 128, 124, 22, 2, 176,
			7, 0, 77, 22, 229
		};

		public byte Station
		{
			get
			{
				return station;
			}
			set
			{
				station = value;
				readConfirm[4] = (byte)(value + 128);
				writeConfirm[4] = (byte)(value + 128);
				int num = 0;
				int num2 = 0;
				for (int i = 4; i < 12; i++)
				{
					num += readConfirm[i];
					num2 += writeConfirm[i];
				}
				readConfirm[12] = (byte)num;
				writeConfirm[12] = (byte)num2;
			}
		}

		public SiemensMPI()
		{
			base.ByteTransform = new ReverseBytesTransform();
			base.WordLength = 2;
		}

		public OperateResult Handle()
		{
			while (true)
			{
				OperateResult<byte[]> operateResult = CommunicationPipe.ReceiveMessage(null, null);
				if (!operateResult.IsSuccess)
				{
					return OperateResult.CreateFailedResult<byte[]>(operateResult);
				}
				if (operateResult.Content[0] == 220 && operateResult.Content[1] == 2 && operateResult.Content[2] == 2)
				{
					OperateResult operateResult2 = CommunicationPipe.Send(new byte[3] { 220, 0, 0 });
					if (!operateResult2.IsSuccess)
					{
						return OperateResult.CreateFailedResult<byte[]>(operateResult2);
					}
				}
				else if (operateResult.Content[0] == 220 && operateResult.Content[1] == 0 && operateResult.Content[2] == 2)
				{
					break;
				}
			}
			OperateResult operateResult3 = CommunicationPipe.Send(new byte[3] { 220, 2, 0 });
			if (!operateResult3.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(operateResult3);
			}
			return OperateResult.CreateSuccessResult();
		}

		public override OperateResult<byte[]> Read(string address, ushort length)
		{
			OperateResult<byte[]> operateResult = BuildReadCommand(station, address, length, isBit: false);
			if (!operateResult.IsSuccess)
			{
				return operateResult;
			}
			if (base.IsClearCacheBeforeRead)
			{
				((PipeSerialPort)CommunicationPipe).ClearSerialCache();
			}
			OperateResult operateResult2 = CommunicationPipe.Send(operateResult.Content);
			if (!operateResult2.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(operateResult2);
			}
			OperateResult<byte[]> operateResult3 = CommunicationPipe.ReceiveMessage(null, null);
			if (!operateResult3.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(operateResult3);
			}
			if (operateResult3.Content[14] != 229)
			{
				return new OperateResult<byte[]>("PLC Receive Check Failed:" + SoftBasic.ByteToHexString(operateResult3.Content));
			}
			operateResult3 = CommunicationPipe.ReceiveMessage(null, null);
			if (!operateResult3.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(operateResult3);
			}
			if (operateResult3.Content[19] != 0)
			{
				return new OperateResult<byte[]>("PLC Receive Check Failed:" + operateResult3.Content[19]);
			}
			operateResult2 = CommunicationPipe.Send(readConfirm);
			if (!operateResult2.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(operateResult2);
			}
			byte[] array = new byte[length];
			if (operateResult3.Content[25] == byte.MaxValue && operateResult3.Content[26] == 4)
			{
				Array.Copy(operateResult3.Content, 29, array, 0, length);
			}
			return OperateResult.CreateSuccessResult(array);
		}

		public override OperateResult<bool[]> ReadBool(string address, ushort length)
		{
			OperateResult<byte[]> operateResult = BuildReadCommand(station, address, length, isBit: true);
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<bool[]>(operateResult);
			}
			OperateResult operateResult2 = CommunicationPipe.Send(operateResult.Content);
			if (!operateResult2.IsSuccess)
			{
				return OperateResult.CreateFailedResult<bool[]>(operateResult2);
			}
			OperateResult<byte[]> operateResult3 = CommunicationPipe.ReceiveMessage(null, null);
			if (!operateResult3.IsSuccess)
			{
				return OperateResult.CreateFailedResult<bool[]>(operateResult3);
			}
			if (operateResult3.Content[14] != 229)
			{
				return new OperateResult<bool[]>("PLC Receive Check Failed:" + SoftBasic.ByteToHexString(operateResult3.Content));
			}
			operateResult3 = CommunicationPipe.ReceiveMessage(null, null);
			if (!operateResult3.IsSuccess)
			{
				return OperateResult.CreateFailedResult<bool[]>(operateResult3);
			}
			if (operateResult3.Content[19] != 0)
			{
				return new OperateResult<bool[]>("PLC Receive Check Failed:" + operateResult3.Content[19]);
			}
			operateResult2 = CommunicationPipe.Send(readConfirm);
			if (!operateResult2.IsSuccess)
			{
				return OperateResult.CreateFailedResult<bool[]>(operateResult2);
			}
			byte[] array = new byte[operateResult3.Content.Length - 31];
			if (operateResult3.Content[21] == byte.MaxValue && operateResult3.Content[22] == 3)
			{
				Array.Copy(operateResult3.Content, 28, array, 0, array.Length);
			}
			return OperateResult.CreateSuccessResult(SoftBasic.ByteToBoolArray(array, length));
		}

		public override OperateResult Write(string address, byte[] value)
		{
			OperateResult<byte[]> operateResult = BuildWriteCommand(station, address, value);
			if (!operateResult.IsSuccess)
			{
				return operateResult;
			}
			if (base.IsClearCacheBeforeRead)
			{
				((PipeSerialPort)CommunicationPipe).ClearSerialCache();
			}
			OperateResult operateResult2 = CommunicationPipe.Send(operateResult.Content);
			if (!operateResult2.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(operateResult2);
			}
			OperateResult<byte[]> operateResult3 = CommunicationPipe.ReceiveMessage(null, null);
			if (!operateResult3.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(operateResult3);
			}
			if (operateResult3.Content[14] != 229)
			{
				return new OperateResult<byte[]>("PLC Receive Check Failed:" + SoftBasic.ByteToHexString(operateResult3.Content));
			}
			operateResult3 = CommunicationPipe.ReceiveMessage(null, null);
			if (!operateResult3.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(operateResult3);
			}
			if (operateResult3.Content[25] != byte.MaxValue)
			{
				return new OperateResult<byte[]>("PLC Receive Check Failed:" + operateResult3.Content[25]);
			}
			operateResult2 = CommunicationPipe.Send(writeConfirm);
			if (!operateResult2.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(operateResult2);
			}
			return OperateResult.CreateSuccessResult();
		}

		public OperateResult<byte> ReadByte(string address)
		{
			return ByteTransformHelper.GetResultFromArray(Read(address, 1));
		}

		public OperateResult Write(string address, byte value)
		{
			return Write(address, new byte[1] { value });
		}

		public override string ToString()
		{
			return $"SiemensMPI[{base.PortName}:{base.BaudRate}]";
		}

		public static OperateResult<byte[]> BuildReadCommand(byte station, string address, ushort length, bool isBit)
		{
			OperateResult<S7AddressData> operateResult = S7AddressData.ParseFrom(address, length);
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(operateResult);
			}
			byte[] array = new byte[38];
			array[0] = 104;
			array[1] = BitConverter.GetBytes(array.Length - 6)[0];
			array[2] = BitConverter.GetBytes(array.Length - 6)[0];
			array[3] = 104;
			array[4] = (byte)(station + 128);
			array[5] = 128;
			array[6] = 124;
			array[7] = 22;
			array[8] = 1;
			array[9] = 241;
			array[10] = 0;
			array[11] = 50;
			array[12] = 1;
			array[13] = 0;
			array[14] = 0;
			array[15] = 51;
			array[16] = 2;
			array[17] = 0;
			array[18] = 14;
			array[19] = 0;
			array[20] = 0;
			array[21] = 4;
			array[22] = 1;
			array[23] = 18;
			array[24] = 10;
			array[25] = 16;
			array[26] = (byte)(isBit ? 1 : 2);
			array[27] = BitConverter.GetBytes(length)[1];
			array[28] = BitConverter.GetBytes(length)[0];
			array[29] = BitConverter.GetBytes(operateResult.Content.DbBlock)[1];
			array[30] = BitConverter.GetBytes(operateResult.Content.DbBlock)[0];
			array[31] = operateResult.Content.DataCode;
			array[32] = BitConverter.GetBytes(operateResult.Content.AddressStart)[2];
			array[33] = BitConverter.GetBytes(operateResult.Content.AddressStart)[1];
			array[34] = BitConverter.GetBytes(operateResult.Content.AddressStart)[0];
			int num = 0;
			for (int i = 4; i < 35; i++)
			{
				num += array[i];
			}
			array[35] = BitConverter.GetBytes(num)[0];
			array[36] = 22;
			array[37] = 229;
			return OperateResult.CreateSuccessResult(array);
		}

		public static OperateResult<byte[]> BuildWriteCommand(byte station, string address, byte[] values)
		{
			OperateResult<S7AddressData> operateResult = S7AddressData.ParseFrom(address);
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(operateResult);
			}
			int num = values.Length;
			byte[] array = new byte[42 + values.Length];
			array[0] = 104;
			array[1] = BitConverter.GetBytes(array.Length - 6)[0];
			array[2] = BitConverter.GetBytes(array.Length - 6)[0];
			array[3] = 104;
			array[4] = (byte)(station + 128);
			array[5] = 128;
			array[6] = 92;
			array[7] = 22;
			array[8] = 2;
			array[9] = 241;
			array[10] = 0;
			array[11] = 50;
			array[12] = 1;
			array[13] = 0;
			array[14] = 0;
			array[15] = 67;
			array[16] = 2;
			array[17] = 0;
			array[18] = 14;
			array[19] = 0;
			array[20] = (byte)(values.Length + 4);
			array[21] = 5;
			array[22] = 1;
			array[23] = 18;
			array[24] = 10;
			array[25] = 16;
			array[26] = 2;
			array[27] = BitConverter.GetBytes(num)[0];
			array[28] = BitConverter.GetBytes(num)[1];
			array[29] = BitConverter.GetBytes(operateResult.Content.DbBlock)[0];
			array[30] = BitConverter.GetBytes(operateResult.Content.DbBlock)[1];
			array[31] = operateResult.Content.DataCode;
			array[32] = BitConverter.GetBytes(operateResult.Content.AddressStart)[2];
			array[33] = BitConverter.GetBytes(operateResult.Content.AddressStart)[1];
			array[34] = BitConverter.GetBytes(operateResult.Content.AddressStart)[0];
			array[35] = 0;
			array[36] = 4;
			array[37] = BitConverter.GetBytes(num * 8)[1];
			array[38] = BitConverter.GetBytes(num * 8)[0];
			values.CopyTo(array, 39);
			int num2 = 0;
			for (int i = 4; i < array.Length - 3; i++)
			{
				num2 += array[i];
			}
			array[array.Length - 3] = BitConverter.GetBytes(num2)[0];
			array[array.Length - 2] = 22;
			array[array.Length - 1] = 229;
			return OperateResult.CreateSuccessResult(array);
		}

		public static string GetMsgFromStatus(byte code)
		{
			return code switch
			{
				byte.MaxValue => "No error",
				1 => "Hardware fault",
				3 => "Illegal object access",
				5 => "Invalid address(incorrent variable address)",
				6 => "Data type is not supported",
				10 => "Object does not exist or length error",
				_ => StringResources.Language.UnknownError,
			};
		}

		public static string GetMsgFromStatus(byte errorClass, byte errorCode)
		{
			if (errorClass == 128 && errorCode == 1)
			{
				return "Switch\u2002in\u2002wrong\u2002position\u2002for\u2002requested\u2002operation";
			}
			if (errorClass == 129 && errorCode == 4)
			{
				return "Miscellaneous\u2002structure\u2002error\u2002in\u2002command.\u2002\u2002Command is not supportedby CPU";
			}
			if (errorClass == 132 && errorCode == 4)
			{
				return "CPU is busy processing an upload or download CPU cannot process command because of system fault condition";
			}
			if (errorClass == 133 && errorCode == 0)
			{
				return "Length fields are not correct or do not agree with the amount of data received";
			}
			int num;
			switch (errorClass)
			{
			case 210:
				return "Error in upload or download command";
			case 214:
				return "Protection error(password)";
			case 220:
				num = ((errorCode == 1) ? 1 : 0);
				break;
			default:
				num = 0;
				break;
			}
			if (num != 0)
			{
				return "Error in time-of-day clock data";
			}
			return StringResources.Language.UnknownError;
		}
	}
}
