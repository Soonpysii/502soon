using System;
using System.Text;
using Sy.Communication.BasicFramework;
using Sy.Communication.Core;
using Sy.Communication.Core.Device;
using Sy.Communication.Core.IMessage;
using Sy.Communication.Core.Net;
using Sy.Communication.Profinet.Yamatake.Helper;
using Sy.Communication.Reflection;

namespace Sy.Communication.Profinet.Yamatake
{
	public class DigitronCPLServer : DeviceServer
	{
		private SoftBuffer softBuffer;

		private const int DataPoolLength = 65536;

		public byte Station { get; set; }

		public DigitronCPLServer()
		{
			softBuffer = new SoftBuffer(131072);
			base.ByteTransform = new RegularByteTransform();
			Station = 1;
			LogMsgFormatBinary = false;
		}

		[SyMqttApi("ReadByteArray", "")]
		public override OperateResult<byte[]> Read(string address, ushort length)
		{
			try
			{
				ushort num = ushort.Parse(address);
				return OperateResult.CreateSuccessResult(softBuffer.GetBytes(num * 2, length * 2));
			}
			catch (Exception ex)
			{
				return new OperateResult<byte[]>("Read Failed: " + ex.Message);
			}
		}

		[SyMqttApi("WriteByteArray", "")]
		public override OperateResult Write(string address, byte[] value)
		{
			try
			{
				ushort num = ushort.Parse(address);
				softBuffer.SetBytes(value, num * 2);
				return OperateResult.CreateSuccessResult();
			}
			catch (Exception ex)
			{
				return new OperateResult("Write Failed: " + ex.Message);
			}
		}

		protected override INetMessage GetNewNetMessage()
		{
			return new SpecifiedCharacterMessage(10);
		}

		protected override OperateResult<byte[]> ReadFromCoreServer(PipeSession session, byte[] receive)
		{
			return OperateResult.CreateSuccessResult(ReadFromCore(session, receive));
		}

		private byte[] ReadFromCore(PipeSession session, byte[] command)
		{
			try
			{
				int num = 9;
				for (int i = 9; i < command.Length; i++)
				{
					if (command[i] == 3)
					{
						num = i;
						break;
					}
				}
				byte b = Convert.ToByte(Encoding.ASCII.GetString(command, 1, 2), 16);
				if (b != Station)
				{
					base.LogNet?.WriteDebug(ToString(), $"<{session.Communication}> Station not same, need: {Station} but {b}");
					return DigitronCPLHelper.PackResponseContent(Station, 40, null, 87);
				}
				string[] array = Encoding.ASCII.GetString(command, 9, num - 9).Split(new char[1] { ',' }, StringSplitOptions.RemoveEmptyEntries);
				string @string = Encoding.ASCII.GetString(command, 6, 2);
				int num2 = int.Parse(array[0].Substring(0, array[0].Length - 1));
				byte b2 = (byte)(array[0].EndsWith("W") ? 87 : 83);
				if (num2 >= 65536 || num2 < 0)
				{
					return DigitronCPLHelper.PackResponseContent(Station, 42, null, b2);
				}
				if (@string == "RS")
				{
					int num3 = int.Parse(array[1]);
					if (num2 + num3 > 65535)
					{
						return DigitronCPLHelper.PackResponseContent(Station, 42, null, b2);
					}
					if (num3 > 16)
					{
						return DigitronCPLHelper.PackResponseContent(Station, 41, null, b2);
					}
					return DigitronCPLHelper.PackResponseContent(Station, 0, softBuffer.GetBytes(num2 * 2, num3 * 2), b2);
				}
				if (@string == "WS")
				{
					if (!base.EnableWrite)
					{
						return DigitronCPLHelper.PackResponseContent(Station, 46, null, b2);
					}
					if (array.Length > 17)
					{
						return DigitronCPLHelper.PackResponseContent(Station, 41, null, b2);
					}
					byte[] array2 = new byte[(array.Length - 1) * 2];
					for (int j = 1; j < array.Length; j++)
					{
						if (b2 == 87)
						{
							BitConverter.GetBytes(short.Parse(array[j])).CopyTo(array2, j * 2 - 2);
						}
						else
						{
							BitConverter.GetBytes(ushort.Parse(array[j])).CopyTo(array2, j * 2 - 2);
						}
					}
					softBuffer.SetBytes(array2, num2 * 2);
					return DigitronCPLHelper.PackResponseContent(Station, 0, null, b2);
				}
				return DigitronCPLHelper.PackResponseContent(Station, 40, null, b2);
			}
			catch
			{
				return null;
			}
		}

		protected override bool CheckSerialReceiveDataComplete(byte[] buffer, int receivedLength)
		{
			if (receivedLength > 5)
			{
				return buffer[receivedLength - 2] == 13 && buffer[receivedLength - 1] == 10;
			}
			return base.CheckSerialReceiveDataComplete(buffer, receivedLength);
		}

		public override string ToString()
		{
			return $"DigitronCPLServer[{base.Port}]";
		}
	}
}
