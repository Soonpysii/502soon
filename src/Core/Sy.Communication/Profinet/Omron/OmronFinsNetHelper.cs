using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sy.Communication.BasicFramework;
using Sy.Communication.Core;
using Sy.Communication.Core.Address;
using Sy.Communication.Core.Net;
using Sy.Communication.Profinet.Omron.Helper;

namespace Sy.Communication.Profinet.Omron
{
	public class OmronFinsNetHelper
	{
		public static OperateResult<List<byte[]>> BuildReadCommand(string[] address, OmronPlcType plcType)
		{
			List<byte[]> list = new List<byte[]>();
			List<string[]> list2 = SoftBasic.ArraySplitByLength(address, 89);
			for (int i = 0; i < list2.Count; i++)
			{
				string[] array = list2[i];
				byte[] array2 = new byte[2 + 4 * array.Length];
				array2[0] = 1;
				array2[1] = 4;
				for (int j = 0; j < array.Length; j++)
				{
					OperateResult<OmronFinsAddress> operateResult = OmronFinsAddress.ParseFrom(array[j], 1, plcType);
					if (!operateResult.IsSuccess)
					{
						return OperateResult.CreateFailedResult<List<byte[]>>(operateResult);
					}
					array2[2 + 4 * j] = operateResult.Content.WordCode;
					array2[3 + 4 * j] = (byte)(operateResult.Content.AddressStart / 16 / 256);
					array2[4 + 4 * j] = (byte)(operateResult.Content.AddressStart / 16 % 256);
					array2[5 + 4 * j] = (byte)(operateResult.Content.AddressStart % 16);
				}
				list.Add(array2);
			}
			return OperateResult.CreateSuccessResult(list);
		}

		public static OperateResult<List<byte[]>> BuildReadCommand(OmronPlcType plcType, string address, ushort length, bool isBit, int splitLength = 500)
		{
			OperateResult<OmronFinsAddress> operateResult = OmronFinsAddress.ParseFrom(address, length, plcType);
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<List<byte[]>>(operateResult);
			}
			List<byte[]> list = new List<byte[]>();
			int[] array = SoftBasic.SplitIntegerToArray(length, isBit ? 1998 : splitLength);
			for (int i = 0; i < array.Length; i++)
			{
				list.Add(BuildReadCommand(operateResult.Content, (ushort)array[i], isBit));
				operateResult.Content.AddressStart += (isBit ? array[i] : (array[i] * 16));
			}
			return OperateResult.CreateSuccessResult(list);
		}

		public static byte[] BuildReadCommand(OmronFinsAddress address, ushort length, bool isBit)
		{
			byte[] array = new byte[8] { 1, 1, 0, 0, 0, 0, 0, 0 };
			if (isBit)
			{
				array[2] = address.BitCode;
			}
			else
			{
				array[2] = address.WordCode;
			}
			array[3] = (byte)(address.AddressStart / 16 / 256);
			array[4] = (byte)(address.AddressStart / 16 % 256);
			array[5] = (byte)(address.AddressStart % 16);
			array[6] = (byte)((int)length / 256);
			array[7] = (byte)((int)length % 256);
			return array;
		}

		public static OperateResult<byte[]> BuildWriteWordCommand(OmronPlcType plcType, string address, byte[] value, bool isBit)
		{
			OperateResult<OmronFinsAddress> operateResult = OmronFinsAddress.ParseFrom(address, 0, plcType);
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(operateResult);
			}
			byte[] array = new byte[8 + value.Length];
			array[0] = 1;
			array[1] = 2;
			if (isBit)
			{
				array[2] = operateResult.Content.BitCode;
			}
			else
			{
				array[2] = operateResult.Content.WordCode;
			}
			array[3] = (byte)(operateResult.Content.AddressStart / 16 / 256);
			array[4] = (byte)(operateResult.Content.AddressStart / 16 % 256);
			array[5] = (byte)(operateResult.Content.AddressStart % 16);
			if (isBit)
			{
				array[6] = (byte)(value.Length / 256);
				array[7] = (byte)(value.Length % 256);
			}
			else
			{
				array[6] = (byte)(value.Length / 2 / 256);
				array[7] = (byte)(value.Length / 2 % 256);
			}
			value.CopyTo(array, 8);
			return OperateResult.CreateSuccessResult(array);
		}

		public static OperateResult<byte[]> ResponseValidAnalysis(byte[] response)
		{
			if (response.Length >= 16)
			{
				int num = BitConverter.ToInt32(new byte[4]
				{
					response[15],
					response[14],
					response[13],
					response[12]
				}, 0);
				if (num > 0)
				{
					return new OperateResult<byte[]>(num, GetStatusDescription(num));
				}
				return UdpResponseValidAnalysis(response.RemoveBegin(16));
			}
			return new OperateResult<byte[]>(StringResources.Language.OmronReceiveDataError);
		}

		public static OperateResult<byte[]> UdpResponseValidAnalysis(byte[] response)
		{
			if (response.Length >= 14)
			{
				int num = response[12] * 256 + response[13];
				if (response[12].GetBoolByIndex(7))
				{
					int mainCode = response[12] & 0x7F;
					int subCode = response[13] & 0x3F;
					return new OperateResult<byte[]>(num, GetEndCodeDescription(mainCode, subCode));
				}
				if (((response[10] == 1) & (response[11] == 1)) || ((response[10] == 1) & (response[11] == 4)) || ((response[10] == 2) & (response[11] == 1)) || ((response[10] == 3) & (response[11] == 6)) || ((response[10] == 5) & (response[11] == 1)) || ((response[10] == 5) & (response[11] == 2)) || ((response[10] == 6) & (response[11] == 1)) || ((response[10] == 6) & (response[11] == 32)) || ((response[10] == 7) & (response[11] == 1)) || ((response[10] == 9) & (response[11] == 32)) || ((response[10] == 33) & (response[11] == 2)) || ((response[10] == 34) & (response[11] == 2)))
				{
					try
					{
						byte[] array = new byte[response.Length - 14];
						if (array.Length != 0)
						{
							Array.Copy(response, 14, array, 0, array.Length);
						}
						OperateResult<byte[]> operateResult = OperateResult.CreateSuccessResult(array);
						if (array.Length == 0)
						{
							operateResult.IsSuccess = false;
						}
						operateResult.ErrorCode = num;
						operateResult.Message = GetStatusDescription(num) + " Received:" + SoftBasic.ByteToHexString(response, ' ');
						if ((response[10] == 1) & (response[11] == 4))
						{
							byte[] array2 = ((array.Length != 0) ? new byte[array.Length * 2 / 3] : new byte[0]);
							for (int i = 0; i < array.Length / 3; i++)
							{
								array2[i * 2] = array[i * 3 + 1];
								array2[i * 2 + 1] = array[i * 3 + 2];
							}
							operateResult.Content = array2;
						}
						return operateResult;
					}
					catch (Exception ex)
					{
						return new OperateResult<byte[]>("UdpResponseValidAnalysis failed: " + ex.Message + Environment.NewLine + "Content: " + response.ToHexString(' '));
					}
				}
				OperateResult<byte[]> operateResult2 = OperateResult.CreateSuccessResult(new byte[0]);
				operateResult2.ErrorCode = num;
				operateResult2.Message = GetStatusDescription(num) + " Received:" + SoftBasic.ByteToHexString(response, ' ');
				return operateResult2;
			}
			return new OperateResult<byte[]>(StringResources.Language.OmronReceiveDataError);
		}

		private static string GetEndCodeDescription(int mainCode, int subCode)
		{
			switch (mainCode)
			{
			case 0:
				switch (subCode)
				{
				case 0:
					return "Normal completion";
				case 1:
					return "Data link status: Service was canceled";
				}
				break;
			case 1:
				switch (subCode)
				{
				case 1:
					return "Local node is not participating in the network.";
				case 2:
					return "Token does not arrive. [Set the local node to within the maximum node address.]";
				case 3:
					return "Send was not possible during the specified number of retries.";
				case 4:
					return "Cannot send because maximum number of event frames exceeded.";
				case 5:
					return "Node address setting error occurred";
				case 6:
					return "The same node address has been set twice in the same network";
				}
				break;
			case 2:
				switch (subCode)
				{
				case 1:
					return "The destination node is not in the network";
				case 2:
					return "There is no Unit with the specified unit address.";
				case 3:
					return "The third node does not exist";
				case 4:
					return "The destination node is busy";
				case 5:
					return "The message was destroyed by noise.";
				}
				break;
			case 3:
				switch (subCode)
				{
				case 1:
					return "An error occurred in the communications controller";
				case 2:
					return "A CPU error occurred in the destination CPU Unit.";
				case 3:
					return "A response was not returned because an error occurred in the Board";
				case 4:
					return "The unit number was set incorrectly";
				}
				break;
			case 4:
				switch (subCode)
				{
				case 1:
					return "The Unit/Board does not support the specified command code";
				case 2:
					return "The command cannot be executed because the model or version is incorrect";
				}
				break;
			case 5:
				switch (subCode)
				{
				case 1:
					return "The destination network or node address is not set in the routing tables";
				case 2:
					return "Relaying is not possible because there are no routing tables";
				case 3:
					return "There is an error in the routing tables";
				case 4:
					return "An attempt was made to send to a network that was over 3 networks away";
				}
				break;
			case 16:
				switch (subCode)
				{
				case 1:
					return "The command is longer than the maximum permissible length";
				case 2:
					return "The command is shorter than the minimum permissible length";
				case 3:
					return "The designated number of elements differs from the number of write data items";
				case 4:
					return "An incorrect format was used";
				case 5:
					return "Either the relay table in the local node or the local network table in the relay node is incorrect.";
				}
				break;
			case 17:
				switch (subCode)
				{
				case 1:
					return "The specified word does not exist in the memory area or there is no EM Area";
				case 2:
					return "The access size specification is incorrect or an odd word address is specified";
				case 3:
					return "The start address in command process is beyond the accessible area";
				case 4:
					return "The end address in command process is beyond the accessible area";
				case 11:
					return "The response format is longer than the maximum permissible length.";
				}
				break;
			case 32:
				switch (subCode)
				{
				case 2:
					return "The program area is protected";
				case 4:
					return "The search data does not exist.";
				case 5:
					return "A non-existing program number has been specified";
				}
				break;
			case 33:
				switch (subCode)
				{
				case 1:
					return "The specified area is read-only.";
				case 2:
					return "The program area is protected.";
				}
				break;
			}
			return StringResources.Language.UnknownError;
		}

		public static string GetStatusDescription(int err)
		{
			return err switch
			{
				0 => StringResources.Language.OmronStatus0,
				1 => StringResources.Language.OmronStatus1,
				2 => StringResources.Language.OmronStatus2,
				3 => StringResources.Language.OmronStatus3,
				32 => StringResources.Language.OmronStatus20,
				33 => StringResources.Language.OmronStatus21,
				34 => StringResources.Language.OmronStatus22,
				35 => StringResources.Language.OmronStatus23,
				36 => StringResources.Language.OmronStatus24,
				37 => StringResources.Language.OmronStatus25,
				_ => StringResources.Language.UnknownError,
			};
		}

		public static OperateResult<byte[]> Read(IOmronFins omron, string address, ushort length, int splits)
		{
			OperateResult<List<byte[]>> operateResult = BuildReadCommand(omron.PlcType, address, length, isBit: false, splits);
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(operateResult);
			}
			List<byte> list = new List<byte>();
			for (int i = 0; i < operateResult.Content.Count; i++)
			{
				OperateResult<byte[]> operateResult2 = omron.ReadFromCoreServer(operateResult.Content[i]);
				if (!operateResult2.IsSuccess)
				{
					return OperateResult.CreateFailedResult<byte[]>(operateResult2);
				}
				list.AddRange(operateResult2.Content);
			}
			return OperateResult.CreateSuccessResult(list.ToArray());
		}

		public static OperateResult<byte[]> Read(IOmronFins omron, string[] address)
		{
			OperateResult<List<byte[]>> operateResult = BuildReadCommand(address, omron.PlcType);
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(operateResult);
			}
			return omron.ReadFromCoreServer(operateResult.Content);
		}

		public static OperateResult Write(IOmronFins omron, string address, byte[] value)
		{
			OperateResult<byte[]> operateResult = BuildWriteWordCommand(omron.PlcType, address, value, isBit: false);
			if (!operateResult.IsSuccess)
			{
				return operateResult;
			}
			OperateResult<byte[]> operateResult2 = omron.ReadFromCoreServer(operateResult.Content);
			if (!operateResult2.IsSuccess)
			{
				return operateResult2;
			}
			return OperateResult.CreateSuccessResult();
		}

		public static async Task<OperateResult<byte[]>> ReadAsync(IOmronFins omron, string address, ushort length, int splits)
		{
			OperateResult<List<byte[]>> command = BuildReadCommand(omron.PlcType, address, length, isBit: false, splits);
			if (!command.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(command);
			}
			List<byte> contentArray = new List<byte>();
			for (int i = 0; i < command.Content.Count; i++)
			{
				OperateResult<byte[]> read = await omron.ReadFromCoreServerAsync(command.Content[i]);
				if (!read.IsSuccess)
				{
					return OperateResult.CreateFailedResult<byte[]>(read);
				}
				contentArray.AddRange(read.Content);
			}
			return OperateResult.CreateSuccessResult(contentArray.ToArray());
		}

		public static async Task<OperateResult> WriteAsync(IOmronFins omron, string address, byte[] value)
		{
			OperateResult<byte[]> command = BuildWriteWordCommand(omron.PlcType, address, value, isBit: false);
			if (!command.IsSuccess)
			{
				return command;
			}
			OperateResult<byte[]> read = await omron.ReadFromCoreServerAsync(command.Content);
			if (!read.IsSuccess)
			{
				return read;
			}
			return OperateResult.CreateSuccessResult();
		}

		public static async Task<OperateResult<byte[]>> ReadAsync(IOmronFins omron, string[] address)
		{
			OperateResult<List<byte[]>> command = BuildReadCommand(address, omron.PlcType);
			if (!command.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(command);
			}
			return await omron.ReadFromCoreServerAsync(command.Content);
		}

		public static OperateResult<bool[]> ReadBool(IOmronFins omron, string address, ushort length, int splits)
		{
			OperateResult<OmronFinsAddress> operateResult = OmronFinsAddress.ParseFrom(address, length, omron.PlcType);
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<bool[]>(operateResult);
			}
			int num = 0;
			List<bool> list = new List<bool>();
			while (num < length)
			{
				byte[] send = BuildReadCommand(operateResult.Content, (ushort)(length - num), isBit: true);
				OperateResult<byte[]> operateResult2 = omron.ReadFromCoreServer(send);
				if (!operateResult2.IsSuccess)
				{
					return OperateResult.CreateFailedResult<bool[]>(operateResult2);
				}
				if (operateResult2.Content.Length == 0)
				{
					return new OperateResult<bool[]>(operateResult2.ErrorCode, operateResult2.Message);
				}
				IEnumerable<bool> enumerable = operateResult2.Content.Select((byte m) => m != 0);
				list.AddRange(enumerable);
				num += enumerable.Count();
				operateResult.Content.AddressStart += enumerable.Count();
			}
			return OperateResult.CreateSuccessResult(list.ToArray());
		}

		public static OperateResult Write(IOmronFins omron, string address, bool[] values)
		{
			if (omron.PlcType == OmronPlcType.CV && (address.StartsWithAndNumber("CIO") || address.StartsWithAndNumber("C")))
			{
				return ReadWriteNetHelper.WriteBoolWithWord(omron, address, values, 16, reverseWord: true);
			}
			OperateResult<byte[]> operateResult = BuildWriteWordCommand(omron.PlcType, address, values.Select((bool m) => (byte)(m ? 1 : 0)).ToArray(), isBit: true);
			if (!operateResult.IsSuccess)
			{
				return operateResult;
			}
			OperateResult<byte[]> operateResult2 = omron.ReadFromCoreServer(operateResult.Content);
			if (!operateResult2.IsSuccess)
			{
				return operateResult2;
			}
			return OperateResult.CreateSuccessResult();
		}

		public static async Task<OperateResult<bool[]>> ReadBoolAsync(IOmronFins omron, string address, ushort length, int splits)
		{
			OperateResult<OmronFinsAddress> analysis = OmronFinsAddress.ParseFrom(address, length, omron.PlcType);
			if (!analysis.IsSuccess)
			{
				return OperateResult.CreateFailedResult<bool[]>(analysis);
			}
			int len = 0;
			List<bool> contentArray = new List<bool>();
			while (len < length)
			{
				byte[] cmd = BuildReadCommand(analysis.Content, (ushort)(length - len), isBit: true);
				OperateResult<byte[]> read = await omron.ReadFromCoreServerAsync(cmd);
				if (!read.IsSuccess)
				{
					return OperateResult.CreateFailedResult<bool[]>(read);
				}
				if (read.Content.Length == 0)
				{
					return new OperateResult<bool[]>(read.ErrorCode, read.Message);
				}
				IEnumerable<bool> array = read.Content.Select((byte m) => m != 0);
				contentArray.AddRange(array);
				len += array.Count();
				analysis.Content.AddressStart += array.Count();
			}
			return OperateResult.CreateSuccessResult(contentArray.ToArray());
		}

		public static async Task<OperateResult> WriteAsync(IOmronFins omron, string address, bool[] values)
		{
			if (omron.PlcType == OmronPlcType.CV && (address.StartsWithAndNumber("CIO") || address.StartsWithAndNumber("C")))
			{
				return await ReadWriteNetHelper.WriteBoolWithWordAsync(omron, address, values, 16, reverseWord: true).ConfigureAwait(continueOnCapturedContext: false);
			}
			OperateResult<byte[]> command = BuildWriteWordCommand(omron.PlcType, address, values.Select((bool m) => (byte)(m ? 1 : 0)).ToArray(), isBit: true);
			if (!command.IsSuccess)
			{
				return command;
			}
			OperateResult<byte[]> read = await omron.ReadFromCoreServerAsync(command.Content);
			if (!read.IsSuccess)
			{
				return read;
			}
			return OperateResult.CreateSuccessResult();
		}

		public static OperateResult Run(IReadWriteDevice omron)
		{
			return omron.ReadFromCoreServer(new byte[5] { 4, 1, 255, 255, 4 });
		}

		public static async Task<OperateResult> RunAsync(IReadWriteDevice omron)
		{
			return await omron.ReadFromCoreServerAsync(new byte[5] { 4, 1, 255, 255, 4 }).ConfigureAwait(continueOnCapturedContext: false);
		}

		public static OperateResult Stop(IReadWriteDevice omron)
		{
			return omron.ReadFromCoreServer(new byte[4] { 4, 2, 255, 255 });
		}

		public static async Task<OperateResult> StopAsync(IReadWriteDevice omron)
		{
			return await omron.ReadFromCoreServerAsync(new byte[4] { 4, 2, 255, 255 }).ConfigureAwait(continueOnCapturedContext: false);
		}

		public static OperateResult<OmronCpuUnitData> ReadCpuUnitData(IReadWriteDevice omron)
		{

			return omron.ReadFromCoreServer(new byte[3] { 5, 1, 0 }).Then((byte[] m) => OperateResult.CreateSuccessResult(new OmronCpuUnitData(m)));
		}

		public static async Task<OperateResult<OmronCpuUnitData>> ReadCpuUnitDataAsync(IReadWriteDevice omron)
		{

			return (await omron.ReadFromCoreServerAsync(new byte[3] { 5, 1, 0 }).ConfigureAwait(continueOnCapturedContext: false)).Then((byte[] m) => OperateResult.CreateSuccessResult(new OmronCpuUnitData(m)));
		}

		public static OperateResult<OmronCpuUnitStatus> ReadCpuUnitStatus(IReadWriteDevice omron)
		{

			return omron.ReadFromCoreServer(new byte[2] { 6, 1 }).Then((byte[] m) => OperateResult.CreateSuccessResult(new OmronCpuUnitStatus(m)));
		}

		public static async Task<OperateResult<OmronCpuUnitStatus>> ReadCpuUnitStatusAsync(IReadWriteDevice omron)
		{

			return (await omron.ReadFromCoreServerAsync(new byte[2] { 6, 1 }).ConfigureAwait(continueOnCapturedContext: false)).Then((byte[] m) => OperateResult.CreateSuccessResult(new OmronCpuUnitStatus(m)));
		}

		private static OperateResult<DateTime> CreatePlcTime(byte[] buffer)
		{
			try
			{
				string text = buffer.ToHexString();
				int year = Convert.ToInt32(DateTime.Now.Year.ToString().Substring(0, 2) + text.Substring(0, 2));
				return OperateResult.CreateSuccessResult(new DateTime(year, Convert.ToInt32(text.Substring(2, 2)), Convert.ToInt32(text.Substring(4, 2)), Convert.ToInt32(text.Substring(6, 2)), Convert.ToInt32(text.Substring(8, 2)), Convert.ToInt32(text.Substring(10, 2))));
			}
			catch (Exception ex)
			{
				return new OperateResult<DateTime>("Prase Time failed: " + ex.Message + Environment.NewLine + "Source: " + buffer.ToHexString(' '));
			}
		}

		public static OperateResult<DateTime> ReadCpuTime(IReadWriteDevice omron)
		{

			return omron.ReadFromCoreServer(new byte[2] { 7, 1 }).Then((byte[] m) => CreatePlcTime(m));
		}

		public static async Task<OperateResult<DateTime>> ReadCpuTimeAsync(IReadWriteDevice omron)
		{

			return (await omron.ReadFromCoreServerAsync(new byte[2] { 7, 1 }).ConfigureAwait(continueOnCapturedContext: false)).Then((byte[] m) => CreatePlcTime(m));
		}
	}
}
