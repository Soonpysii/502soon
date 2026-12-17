using System;
using Sy.Communication.BasicFramework;
using Sy.Communication.Core;
using Sy.Communication.Core.Address;
using Sy.Communication.Core.Device;
using Sy.Communication.Core.IMessage;
using Sy.Communication.Core.Net;
using Sy.Communication.Reflection;

namespace Sy.Communication.Profinet.Siemens
{
	public class SiemensFetchWriteServer : DeviceServer
	{
		private SoftBuffer inputBuffer;

		private SoftBuffer outputBuffer;

		private SoftBuffer memeryBuffer;

		private SoftBuffer counterBuffer;

		private SoftBuffer timerBuffer;

		private SoftBuffer db1BlockBuffer;

		private SoftBuffer db2BlockBuffer;

		private SoftBuffer db3BlockBuffer;

		private SoftBuffer dbOtherBlockBuffer;

		private const int DataPoolLength = 65536;

		public SiemensFetchWriteServer()
		{
			inputBuffer = new SoftBuffer(65536);
			outputBuffer = new SoftBuffer(65536);
			memeryBuffer = new SoftBuffer(65536);
			db1BlockBuffer = new SoftBuffer(65536);
			db2BlockBuffer = new SoftBuffer(65536);
			db3BlockBuffer = new SoftBuffer(65536);
			dbOtherBlockBuffer = new SoftBuffer(65536);
			counterBuffer = new SoftBuffer(65536);
			timerBuffer = new SoftBuffer(65536);
			base.WordLength = 2;
			base.ByteTransform = new ReverseBytesTransform();
		}

		private OperateResult<SoftBuffer> GetDataAreaFromS7Address(S7AddressData s7Address)
		{
			switch (s7Address.DataCode)
			{
			case 129:
				return OperateResult.CreateSuccessResult(inputBuffer);
			case 130:
				return OperateResult.CreateSuccessResult(outputBuffer);
			case 131:
				return OperateResult.CreateSuccessResult(memeryBuffer);
			case 132:
				if (s7Address.DbBlock == 1)
				{
					return OperateResult.CreateSuccessResult(db1BlockBuffer);
				}
				if (s7Address.DbBlock == 2)
				{
					return OperateResult.CreateSuccessResult(db2BlockBuffer);
				}
				if (s7Address.DbBlock == 3)
				{
					return OperateResult.CreateSuccessResult(db3BlockBuffer);
				}
				return OperateResult.CreateSuccessResult(dbOtherBlockBuffer);
			default:
				return new OperateResult<SoftBuffer>(StringResources.Language.NotSupportedDataType);
			}
		}

		[SyMqttApi("ReadByteArray", "")]
		public override OperateResult<byte[]> Read(string address, ushort length)
		{
			OperateResult<S7AddressData> operateResult = S7AddressData.ParseFrom(address, length);
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(operateResult);
			}
			OperateResult<SoftBuffer> dataAreaFromS7Address = GetDataAreaFromS7Address(operateResult.Content);
			if (!dataAreaFromS7Address.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(dataAreaFromS7Address);
			}
			return OperateResult.CreateSuccessResult(dataAreaFromS7Address.Content.GetBytes(operateResult.Content.AddressStart / 8, length));
		}

		[SyMqttApi("WriteByteArray", "")]
		public override OperateResult Write(string address, byte[] value)
		{
			OperateResult<S7AddressData> operateResult = S7AddressData.ParseFrom(address);
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(operateResult);
			}
			OperateResult<SoftBuffer> dataAreaFromS7Address = GetDataAreaFromS7Address(operateResult.Content);
			if (!dataAreaFromS7Address.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(dataAreaFromS7Address);
			}
			dataAreaFromS7Address.Content.SetBytes(value, operateResult.Content.AddressStart / 8);
			return OperateResult.CreateSuccessResult();
		}

		[SyMqttApi("ReadByte", "")]
		public OperateResult<byte> ReadByte(string address)
		{
			return ByteTransformHelper.GetResultFromArray(Read(address, 1));
		}

		[SyMqttApi("WriteByte", "")]
		public OperateResult Write(string address, byte value)
		{
			return Write(address, new byte[1] { value });
		}

		[SyMqttApi("ReadBool", "")]
		public override OperateResult<bool> ReadBool(string address)
		{
			OperateResult<S7AddressData> operateResult = S7AddressData.ParseFrom(address);
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<bool>(operateResult);
			}
			OperateResult<SoftBuffer> dataAreaFromS7Address = GetDataAreaFromS7Address(operateResult.Content);
			if (!dataAreaFromS7Address.IsSuccess)
			{
				return OperateResult.CreateFailedResult<bool>(dataAreaFromS7Address);
			}
			return OperateResult.CreateSuccessResult(dataAreaFromS7Address.Content.GetBool(operateResult.Content.AddressStart));
		}

		[SyMqttApi("WriteBool", "")]
		public override OperateResult Write(string address, bool value)
		{
			OperateResult<S7AddressData> operateResult = S7AddressData.ParseFrom(address);
			if (!operateResult.IsSuccess)
			{
				return operateResult;
			}
			OperateResult<SoftBuffer> dataAreaFromS7Address = GetDataAreaFromS7Address(operateResult.Content);
			if (!dataAreaFromS7Address.IsSuccess)
			{
				return dataAreaFromS7Address;
			}
			dataAreaFromS7Address.Content.SetBool(value, operateResult.Content.AddressStart);
			return OperateResult.CreateSuccessResult();
		}

		protected override INetMessage GetNewNetMessage()
		{
			return new FetchWriteMessage();
		}

		protected override OperateResult<byte[]> ReadFromCoreServer(PipeSession session, byte[] receive)
		{
			byte[] value = null;
			if (receive[5] == 3)
			{
				value = WriteByMessage(receive);
			}
			else if (receive[5] == 5)
			{
				value = ReadByMessage(receive);
			}
			return OperateResult.CreateSuccessResult(value);
		}

		private SoftBuffer GetBufferFromCommand(byte[] command)
		{
			if (command[8] == 2)
			{
				return memeryBuffer;
			}
			if (command[8] == 3)
			{
				return inputBuffer;
			}
			if (command[8] == 4)
			{
				return outputBuffer;
			}
			if (command[8] == 1)
			{
				if (command[9] == 1)
				{
					return db1BlockBuffer;
				}
				if (command[9] == 2)
				{
					return db2BlockBuffer;
				}
				if (command[9] == 3)
				{
					return db3BlockBuffer;
				}
				return dbOtherBlockBuffer;
			}
			if (command[8] == 6)
			{
				return counterBuffer;
			}
			if (command[8] == 7)
			{
				return timerBuffer;
			}
			return null;
		}

		private byte[] ReadByMessage(byte[] command)
		{
			SoftBuffer bufferFromCommand = GetBufferFromCommand(command);
			int index = command[10] * 256 + command[11];
			int num = command[12] * 256 + command[13];
			if (bufferFromCommand == null)
			{
				return PackCommandResponse(6, 1, null);
			}
			if (command[8] == 1 || command[8] == 6 || command[8] == 7)
			{
				return PackCommandResponse(6, 0, bufferFromCommand.GetBytes(index, num * 2));
			}
			return PackCommandResponse(6, 0, bufferFromCommand.GetBytes(index, num));
		}

		private byte[] WriteByMessage(byte[] command)
		{
			if (!base.EnableWrite)
			{
				return PackCommandResponse(4, 1, null);
			}
			SoftBuffer bufferFromCommand = GetBufferFromCommand(command);
			int destIndex = command[10] * 256 + command[11];
			int num = command[12] * 256 + command[13];
			if (bufferFromCommand == null)
			{
				return PackCommandResponse(4, 1, null);
			}
			if (command[8] == 1 || command[8] == 6 || command[8] == 7)
			{
				if (num != (command.Length - 16) / 2)
				{
					return PackCommandResponse(4, 1, null);
				}
				bufferFromCommand.SetBytes(command.RemoveBegin(16), destIndex);
				return PackCommandResponse(4, 0, null);
			}
			if (num != command.Length - 16)
			{
				return PackCommandResponse(4, 1, null);
			}
			bufferFromCommand.SetBytes(command.RemoveBegin(16), destIndex);
			return PackCommandResponse(4, 0, null);
		}

		private byte[] PackCommandResponse(byte opCode, byte err, byte[] data)
		{
			if (data == null)
			{
				data = new byte[0];
			}
			byte[] array = new byte[16 + data.Length];
			array[0] = 83;
			array[1] = 53;
			array[2] = 16;
			array[3] = 1;
			array[4] = 3;
			array[5] = opCode;
			array[6] = 15;
			array[7] = 3;
			array[8] = err;
			array[9] = byte.MaxValue;
			array[10] = 7;
			if (data.Length != 0)
			{
				data.CopyTo(array, 16);
			}
			return array;
		}

		protected override void LoadFromBytes(byte[] content)
		{
			if (content.Length < 589824)
			{
				throw new Exception("File is not correct");
			}
			inputBuffer.SetBytes(content, 0, 0, 65536);
			outputBuffer.SetBytes(content, 65536, 0, 65536);
			memeryBuffer.SetBytes(content, 131072, 0, 65536);
			db1BlockBuffer.SetBytes(content, 196608, 0, 65536);
			db2BlockBuffer.SetBytes(content, 262144, 0, 65536);
			db3BlockBuffer.SetBytes(content, 327680, 0, 65536);
			dbOtherBlockBuffer.SetBytes(content, 393216, 0, 65536);
			counterBuffer.SetBytes(content, 458752, 0, 65536);
			timerBuffer.SetBytes(content, 524288, 0, 65536);
		}

		protected override byte[] SaveToBytes()
		{
			byte[] array = new byte[589824];
			Array.Copy(inputBuffer.GetBytes(), 0, array, 0, 65536);
			Array.Copy(outputBuffer.GetBytes(), 0, array, 65536, 65536);
			Array.Copy(memeryBuffer.GetBytes(), 0, array, 131072, 65536);
			Array.Copy(db1BlockBuffer.GetBytes(), 0, array, 196608, 65536);
			Array.Copy(db2BlockBuffer.GetBytes(), 0, array, 262144, 65536);
			Array.Copy(db3BlockBuffer.GetBytes(), 0, array, 327680, 65536);
			Array.Copy(dbOtherBlockBuffer.GetBytes(), 0, array, 393216, 65536);
			Array.Copy(counterBuffer.GetBytes(), 0, array, 458752, 65536);
			Array.Copy(timerBuffer.GetBytes(), 0, array, 524288, 65536);
			return array;
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				inputBuffer?.Dispose();
				outputBuffer?.Dispose();
				memeryBuffer?.Dispose();
				db1BlockBuffer?.Dispose();
				db2BlockBuffer?.Dispose();
				db3BlockBuffer?.Dispose();
				dbOtherBlockBuffer?.Dispose();
			}
			base.Dispose(disposing);
		}

		public override string ToString()
		{
			return $"SiemensFetchWriteServer[{base.Port}]";
		}
	}
}
