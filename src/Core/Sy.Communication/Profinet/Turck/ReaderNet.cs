using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Sy.Communication.BasicFramework;
using Sy.Communication.Core;
using Sy.Communication.Core.Device;
using Sy.Communication.Core.IMessage;
using Sy.Communication.Reflection;

namespace Sy.Communication.Profinet.Turck
{
	public class ReaderNet : DeviceTcpNet
	{
		private bool successfullyInitialized = false;

		public string UID { get; private set; }

		public byte NumberOfBlock { get; private set; }

		public byte BytesOfBlock { get; private set; }

		public ReaderNet()
		{
			base.WordLength = 2;
			base.ByteTransform = new RegularByteTransform();
		}

		public ReaderNet(string ipAddress, int port)
			: this()
		{
			IpAddress = ipAddress;
			Port = port;
		}

		protected override INetMessage GetNewNetMessage()
		{
			return new TurckReaderMessage();
		}

		protected override OperateResult InitializationOnConnect()
		{
			successfullyInitialized = false;
			return base.InitializationOnConnect();
		}

		protected override async Task<OperateResult> InitializationOnConnectAsync()
		{
			successfullyInitialized = false;
			return await base.InitializationOnConnectAsync();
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

		public async Task<OperateResult<byte>> ReadByteAsync(string address)
		{
			return ByteTransformHelper.GetResultFromArray(await ReadAsync(address, 1));
		}

		public async Task<OperateResult> WriteAsync(string address, byte value)
		{
			return await WriteAsync(address, new byte[1] { value });
		}

		private OperateResult<byte[]> CheckResponseContent(byte[] content)
		{
			if (content[1] == 10 && content[2] == 10)
			{
				if (content[5] == 0 && content[6] == 2 && content[7] == 0)
				{
					successfullyInitialized = false;
				}
				return new OperateResult<byte[]>(GetErrorText(content[5], content[6], content[7]) + " Source: " + content.ToHexString(' '));
			}
			if (content[1] == 7 && content[2] == 7)
			{
				return OperateResult.CreateSuccessResult(new byte[0]);
			}
			if (content.Length > 7)
			{
				return OperateResult.CreateSuccessResult(content.SelectMiddle(5, content.Length - 7));
			}
			return new OperateResult<byte[]>("Error message: " + content.ToHexString(' '));
		}

		private OperateResult<byte[]> ReadRaw(byte startBlock, byte lengthOfBlock)
		{
			List<byte[]> list = BuildReadCommand(startBlock, lengthOfBlock, BytesOfBlock);
			List<byte> list2 = new List<byte>();
			for (int i = 0; i < list.Count; i++)
			{
				OperateResult<byte[]> operateResult = ReadFromCoreServer(list[i]);
				if (!operateResult.IsSuccess)
				{
					return operateResult;
				}
				OperateResult<byte[]> operateResult2 = CheckResponseContent(operateResult.Content);
				if (!operateResult2.IsSuccess)
				{
					return operateResult2;
				}
				list2.AddRange(operateResult2.Content);
			}
			return OperateResult.CreateSuccessResult(list2.ToArray());
		}

		private OperateResult WriteRaw(byte startBlock, byte lengthOfBlock, byte[] value)
		{
			List<byte[]> list = BuildWriteCommand(startBlock, lengthOfBlock, BytesOfBlock, value);
			for (int i = 0; i < list.Count; i++)
			{
				OperateResult<byte[]> operateResult = ReadFromCoreServer(list[i]);
				if (!operateResult.IsSuccess)
				{
					return operateResult;
				}
				OperateResult<byte[]> operateResult2 = CheckResponseContent(operateResult.Content);
				if (!operateResult2.IsSuccess)
				{
					return operateResult2;
				}
			}
			return OperateResult.CreateSuccessResult();
		}

		[SyMqttApi("ReadByteArray", "")]
		public override OperateResult<byte[]> Read(string address, ushort length)
		{
			if (!successfullyInitialized)
			{
				OperateResult<string> operateResult = ReadRFIDInfo();
				if (!operateResult.IsSuccess)
				{
					return OperateResult.CreateFailedResult<byte[]>(operateResult);
				}
			}
			OperateResult<ushort> operateResult2 = ParseAddress(address, isBit: false);
			if (!operateResult2.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(operateResult2);
			}
			CalculateBlockAddress(operateResult2.Content, length, BytesOfBlock, out var startBlock, out var lengthOfBlock);
			OperateResult<byte[]> operateResult3 = ReadRaw(startBlock, lengthOfBlock);
			if (!operateResult3.IsSuccess)
			{
				return operateResult3;
			}
			return OperateResult.CreateSuccessResult(operateResult3.Content.SelectMiddle((int)operateResult2.Content % (int)BytesOfBlock, length));
		}

		[SyMqttApi("WriteByteArray", "")]
		public override OperateResult Write(string address, byte[] value)
		{
			if (!successfullyInitialized)
			{
				OperateResult<string> operateResult = ReadRFIDInfo();
				if (!operateResult.IsSuccess)
				{
					return OperateResult.CreateFailedResult<byte[]>(operateResult);
				}
			}
			OperateResult<ushort> operateResult2 = ParseAddress(address, isBit: false);
			if (!operateResult2.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(operateResult2);
			}
			CalculateBlockAddress(operateResult2.Content, (ushort)value.Length, BytesOfBlock, out var startBlock, out var lengthOfBlock);
			OperateResult<byte[]> operateResult3 = ReadRaw(startBlock, lengthOfBlock);
			if (!operateResult3.IsSuccess)
			{
				return operateResult3;
			}
			value.CopyTo(operateResult3.Content, (int)operateResult2.Content % (int)BytesOfBlock);
			return WriteRaw(startBlock, lengthOfBlock, operateResult3.Content);
		}

		[SyMqttApi("ReadBoolArray", "")]
		public override OperateResult<bool[]> ReadBool(string address, ushort length)
		{
			if (!successfullyInitialized)
			{
				OperateResult<string> operateResult = ReadRFIDInfo();
				if (!operateResult.IsSuccess)
				{
					return OperateResult.CreateFailedResult<bool[]>(operateResult);
				}
			}
			OperateResult<ushort> operateResult2 = ParseAddress(address, isBit: true);
			if (!operateResult2.IsSuccess)
			{
				return OperateResult.CreateFailedResult<bool[]>(operateResult2);
			}
			ushort num = (ushort)((int)operateResult2.Content / 8);
			ushort length2 = (ushort)((operateResult2.Content + length - 1) / 8 - num + 1);
			CalculateBlockAddress(num, length2, BytesOfBlock, out var startBlock, out var lengthOfBlock);
			OperateResult<byte[]> operateResult3 = ReadRaw(startBlock, lengthOfBlock);
			if (!operateResult3.IsSuccess)
			{
				return OperateResult.CreateFailedResult<bool[]>(operateResult3);
			}
			return OperateResult.CreateSuccessResult(operateResult3.Content.SelectMiddle((int)num % (int)BytesOfBlock, length2).ToBoolArray().SelectMiddle((int)operateResult2.Content % 8, length));
		}

		[SyMqttApi("WriteBoolArray", "")]
		public override OperateResult Write(string address, bool[] value)
		{
			if (!successfullyInitialized)
			{
				OperateResult<string> operateResult = ReadRFIDInfo();
				if (!operateResult.IsSuccess)
				{
					return OperateResult.CreateFailedResult<byte[]>(operateResult);
				}
			}
			OperateResult<ushort> operateResult2 = ParseAddress(address, isBit: true);
			if (!operateResult2.IsSuccess)
			{
				return OperateResult.CreateFailedResult<bool[]>(operateResult2);
			}
			ushort num = (ushort)((int)operateResult2.Content / 8);
			ushort length = (ushort)((operateResult2.Content + value.Length - 1) / 8 - num + 1);
			CalculateBlockAddress(num, length, BytesOfBlock, out var startBlock, out var lengthOfBlock);
			OperateResult<byte[]> operateResult3 = ReadRaw(startBlock, lengthOfBlock);
			if (!operateResult3.IsSuccess)
			{
				return OperateResult.CreateFailedResult<bool[]>(operateResult3);
			}
			bool[] array = operateResult3.Content.ToBoolArray();
			value.CopyTo(array, (int)num % (int)BytesOfBlock * 8 + (int)operateResult2.Content % 8);
			return WriteRaw(startBlock, lengthOfBlock, array.ToByteArray());
		}

		private async Task<OperateResult<byte[]>> ReadRawAsync(byte startBlock, byte lengthOfBlock)
		{
			List<byte[]> list = BuildReadCommand(startBlock, lengthOfBlock, BytesOfBlock);
			List<byte> result = new List<byte>();
			for (int i = 0; i < list.Count; i++)
			{
				OperateResult<byte[]> read = await ReadFromCoreServerAsync(list[i]);
				if (!read.IsSuccess)
				{
					return read;
				}
				OperateResult<byte[]> check = CheckResponseContent(read.Content);
				if (!check.IsSuccess)
				{
					return check;
				}
				result.AddRange(check.Content);
			}
			return OperateResult.CreateSuccessResult(result.ToArray());
		}

		private async Task<OperateResult> WriteRawAsync(byte startBlock, byte lengthOfBlock, byte[] value)
		{
			List<byte[]> list = BuildWriteCommand(startBlock, lengthOfBlock, BytesOfBlock, value);
			for (int i = 0; i < list.Count; i++)
			{
				OperateResult<byte[]> read = await ReadFromCoreServerAsync(list[i]);
				if (!read.IsSuccess)
				{
					return read;
				}
				OperateResult<byte[]> check = CheckResponseContent(read.Content);
				if (!check.IsSuccess)
				{
					return check;
				}
			}
			return OperateResult.CreateSuccessResult();
		}

		public override async Task<OperateResult<byte[]>> ReadAsync(string address, ushort length)
		{
			if (!successfullyInitialized)
			{
				OperateResult<string> ini = await ReadRFIDInfoAsync();
				if (!ini.IsSuccess)
				{
					return OperateResult.CreateFailedResult<byte[]>(ini);
				}
			}
			OperateResult<ushort> addAnalysis = ParseAddress(address, isBit: false);
			if (!addAnalysis.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(addAnalysis);
			}
			CalculateBlockAddress(addAnalysis.Content, length, BytesOfBlock, out var startBlock, out var lengthOfBlock);
			OperateResult<byte[]> read = await ReadRawAsync(startBlock, lengthOfBlock);
			if (!read.IsSuccess)
			{
				return read;
			}
			return OperateResult.CreateSuccessResult(read.Content.SelectMiddle((int)addAnalysis.Content % (int)BytesOfBlock, length));
		}

		public override async Task<OperateResult> WriteAsync(string address, byte[] value)
		{
			if (!successfullyInitialized)
			{
				OperateResult<string> ini = await ReadRFIDInfoAsync();
				if (!ini.IsSuccess)
				{
					return OperateResult.CreateFailedResult<byte[]>(ini);
				}
			}
			OperateResult<ushort> addAnalysis = ParseAddress(address, isBit: false);
			if (!addAnalysis.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(addAnalysis);
			}
			CalculateBlockAddress(addAnalysis.Content, (ushort)value.Length, BytesOfBlock, out var startBlock, out var lengthOfBlock);
			OperateResult<byte[]> readRaw = await ReadRawAsync(startBlock, lengthOfBlock);
			if (!readRaw.IsSuccess)
			{
				return readRaw;
			}
			value.CopyTo(readRaw.Content, (int)addAnalysis.Content % (int)BytesOfBlock);
			return await WriteRawAsync(startBlock, lengthOfBlock, readRaw.Content);
		}

		public override async Task<OperateResult<bool[]>> ReadBoolAsync(string address, ushort length)
		{
			if (!successfullyInitialized)
			{
				OperateResult<string> ini = await ReadRFIDInfoAsync();
				if (!ini.IsSuccess)
				{
					return OperateResult.CreateFailedResult<bool[]>(ini);
				}
			}
			OperateResult<ushort> addAnalysis = ParseAddress(address, isBit: true);
			if (!addAnalysis.IsSuccess)
			{
				return OperateResult.CreateFailedResult<bool[]>(addAnalysis);
			}
			ushort byteStart = (ushort)((int)addAnalysis.Content / 8);
			ushort byteLength = (ushort)((addAnalysis.Content + length - 1) / 8 - byteStart + 1);
			CalculateBlockAddress(byteStart, byteLength, BytesOfBlock, out var startBlock, out var lengthOfBlock);
			OperateResult<byte[]> read = await ReadRawAsync(startBlock, lengthOfBlock);
			if (!read.IsSuccess)
			{
				return OperateResult.CreateFailedResult<bool[]>(read);
			}
			return OperateResult.CreateSuccessResult(read.Content.SelectMiddle((int)byteStart % (int)BytesOfBlock, byteLength).ToBoolArray().SelectMiddle((int)addAnalysis.Content % 8, length));
		}

		public override async Task<OperateResult> WriteAsync(string address, bool[] value)
		{
			if (!successfullyInitialized)
			{
				OperateResult<string> ini = await ReadRFIDInfoAsync();
				if (!ini.IsSuccess)
				{
					return OperateResult.CreateFailedResult<byte[]>(ini);
				}
			}
			OperateResult<ushort> addAnalysis = ParseAddress(address, isBit: true);
			if (!addAnalysis.IsSuccess)
			{
				return OperateResult.CreateFailedResult<bool[]>(addAnalysis);
			}
			ushort byteStart = (ushort)((int)addAnalysis.Content / 8);
			ushort byteLength = (ushort)((addAnalysis.Content + value.Length - 1) / 8 - byteStart + 1);
			CalculateBlockAddress(byteStart, byteLength, BytesOfBlock, out var startBlock, out var lengthOfBlock);
			OperateResult<byte[]> readRaw = await ReadRawAsync(startBlock, lengthOfBlock);
			if (!readRaw.IsSuccess)
			{
				return OperateResult.CreateFailedResult<bool[]>(readRaw);
			}
			bool[] boolArray = readRaw.Content.ToBoolArray();
			value.CopyTo(boolArray, (int)byteStart % (int)BytesOfBlock * 8 + (int)addAnalysis.Content % 8);
			return await WriteRawAsync(startBlock, lengthOfBlock, boolArray.ToByteArray());
		}

		private OperateResult<string> ExtraUID(byte[] content)
		{
			OperateResult<byte[]> operateResult = CheckResponseContent(content);
			if (operateResult.IsSuccess)
			{
				UID = content.SelectMiddle(5, 8).ToHexString();
				NumberOfBlock = content[15];
				BytesOfBlock = (byte)(content[16] + 1);
				successfullyInitialized = true;
				return OperateResult.CreateSuccessResult(UID);
			}
			successfullyInitialized = false;
			return OperateResult.CreateFailedResult<string>(operateResult);
		}

		public OperateResult<string> ReadRFIDInfo()
		{
			return ReadFromCoreServer(PackReaderCommand(new byte[2] { 112, 0 })).Then<string>(ExtraUID);
		}

		public async Task<OperateResult<string>> ReadRFIDInfoAsync()
		{
			return (await ReadFromCoreServerAsync(PackReaderCommand(new byte[2] { 112, 0 }))).Then<string>(ExtraUID);
		}

		public override string ToString()
		{
			return $"ReaderNet[{IpAddress}:{Port}]";
		}

		private static string GetErrorText(byte err1, byte err2, byte err3)
		{
			return err1 switch
			{
				1 => "Command not supported",
				2 => "Command not correctly detected, e.g. wrong format",
				3 => "Command option not supportde",
				15 => "Undefined/General error",
				16 => "Requested memory block not available",
				17 => "Requested memory block is already locked",
				18 => "Requested memory block is locked and cannot be written",
				19 => "Writing of requested memory block not successful",
				20 => "Requested memory block could not be locked",
				0 => err2 switch
				{
					1 => "CRC_ERR, telegram fault in the tag-response",
					2 => "TimeOut_ERR, no tag-response in the given time",
					4 => "Tag_ERR, tag defect, e.g. multiple crc-faults on the air interface",
					8 => "CHAIN_ERR, Tag has left the air interface before executing all commands",
					16 => "UID_ERR, other UID as expected was detected during addressed mode",
					0 => err3 switch
					{
						1 => "TRANS_ERR, transceiver defect, e.g. Flash-checksum",
						2 => "CMD_ERR, fault during execution of a command",
						4 => "syntax_ERR, telegram content not valid, e.g. requested tag-memory address not available",
						8 => "PS_ERR, power supply too low",
						16 => "CMD_UNKNOWN, unknown command code",
						_ => StringResources.Language.UnknownError,
					},
					_ => StringResources.Language.UnknownError,
				},
				_ => "Customer specific error codes",
			};
		}

		public static OperateResult<ushort> ParseAddress(string address, bool isBit)
		{
			try
			{
				if (!isBit)
				{
					return OperateResult.CreateSuccessResult(ushort.Parse(address));
				}
				if (address.IndexOf('.') < 0)
				{
					return OperateResult.CreateSuccessResult(ushort.Parse(address));
				}
				string[] array = address.Split(new char[1] { '.' }, StringSplitOptions.RemoveEmptyEntries);
				return OperateResult.CreateSuccessResult((ushort)(int.Parse(array[0]) * 8 + int.Parse(array[1])));
			}
			catch (Exception ex)
			{
				return new OperateResult<ushort>("Address input wrong, reason: " + ex.Message);
			}
		}

		public static byte[] CalculateCRC(byte[] data, int len)
		{
			int num = 65535;
			int num2 = 33800;
			byte[] array = new byte[2];
			for (int i = 0; i < len; i++)
			{
				num ^= data[i];
				for (int j = 0; j < 8; j++)
				{
					num = (((num & 1) != 1) ? (num >> 1) : ((num >> 1) ^ num2));
				}
			}
			num = ~num;
			array[0] = Convert.ToByte(num & 0xFF);
			array[1] = Convert.ToByte((num >> 8) & 0xFF);
			return array;
		}

		public static void CalculateAndFillCRC(byte[] data, int len)
		{
			byte[] array = CalculateCRC(data, len);
			data[len] = array[0];
			data[len + 1] = array[1];
		}

		public static bool CheckCRC(byte[] data, int len)
		{
			byte[] array = CalculateCRC(data, len);
			return data[len] == array[0] && data[len + 1] == array[1];
		}

		public static byte[] PackReaderCommand(byte[] command)
		{
			byte[] array = new byte[5 + command.Length];
			array[0] = 170;
			array[1] = (byte)array.Length;
			array[2] = (byte)array.Length;
			command.CopyTo(array, 3);
			CalculateAndFillCRC(array, 3 + command.Length);
			return array;
		}

		private static List<byte[]> BuildReadCommand(byte startBlock, byte numberBlock, byte bytesOfBlock)
		{
			int everyLength = 64 / (int)bytesOfBlock;
			int[] array = SoftBasic.SplitIntegerToArray(numberBlock, everyLength);
			List<byte[]> list = new List<byte[]>();
			for (int i = 0; i < array.Length; i++)
			{
				list.Add(PackReaderCommand(new byte[4]
				{
					104,
					0,
					startBlock,
					(byte)(array[i] - 1)
				}));
				startBlock = (byte)(startBlock + (byte)array[i]);
			}
			return list;
		}

		private static List<byte[]> BuildWriteCommand(byte startBlock, byte numberBlock, byte bytesOfBlock, byte[] value)
		{
			if (value == null)
			{
				value = new byte[0];
			}
			int everyLength = 64 / (int)bytesOfBlock;
			int[] array = SoftBasic.SplitIntegerToArray(numberBlock, everyLength);
			List<byte[]> list = new List<byte[]>();
			int num = 0;
			for (int i = 0; i < array.Length; i++)
			{
				byte[] array2 = new byte[4 + array[i] * bytesOfBlock];
				array2[0] = 105;
				array2[1] = 0;
				array2[2] = startBlock;
				array2[3] = (byte)(array[i] - 1);
				value.SelectMiddle(num, array[i] * bytesOfBlock).CopyTo(array2, 4);
				startBlock = (byte)(startBlock + (byte)array[i]);
				num += array[i] * bytesOfBlock;
				list.Add(PackReaderCommand(array2));
			}
			return list;
		}

		private static void CalculateBlockAddress(ushort address, ushort length, byte bytesOfBlock, out byte startBlock, out byte lengthOfBlock)
		{
			startBlock = (byte)((int)address / (int)bytesOfBlock);
			int num = (byte)((address + length - 1) / (int)bytesOfBlock);
			lengthOfBlock = (byte)(num - startBlock + 1);
		}
	}
}
