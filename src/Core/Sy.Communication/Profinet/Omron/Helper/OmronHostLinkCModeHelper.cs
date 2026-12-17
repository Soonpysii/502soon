using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Sy.Communication.BasicFramework;
using Sy.Communication.Core;

namespace Sy.Communication.Profinet.Omron.Helper
{
	public class OmronHostLinkCModeHelper
	{
		public static OperateResult<byte[]> Read(IReadWriteDevice omron, byte unitNumber, string address, ushort length)
		{
			byte unitNumber2 = (byte)SyHelper.ExtractParameter(ref address, "s", unitNumber);
			OperateResult<List<byte[]>> operateResult = BuildReadCommand(address, length, isBit: false);
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(operateResult);
			}
			List<byte> list = new List<byte>();
			for (int i = 0; i < operateResult.Content.Count; i++)
			{
				OperateResult<byte[]> operateResult2 = omron.ReadFromCoreServer(PackCommand(operateResult.Content[i], unitNumber2));
				if (!operateResult2.IsSuccess)
				{
					return OperateResult.CreateFailedResult<byte[]>(operateResult2);
				}
				OperateResult<byte[]> operateResult3 = ResponseValidAnalysis(operateResult2.Content, isRead: true);
				if (!operateResult3.IsSuccess)
				{
					return OperateResult.CreateFailedResult<byte[]>(operateResult3);
				}
				list.AddRange(operateResult3.Content);
			}
			return OperateResult.CreateSuccessResult(list.ToArray());
		}

		public static async Task<OperateResult<byte[]>> ReadAsync(IReadWriteDevice omron, byte unitNumber, string address, ushort length)
		{
			byte station = (byte)SyHelper.ExtractParameter(ref address, "s", unitNumber);
			OperateResult<List<byte[]>> command = BuildReadCommand(address, length, isBit: false);
			if (!command.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(command);
			}
			List<byte> array = new List<byte>();
			for (int i = 0; i < command.Content.Count; i++)
			{
				OperateResult<byte[]> read = await omron.ReadFromCoreServerAsync(PackCommand(command.Content[i], station));
				if (!read.IsSuccess)
				{
					return OperateResult.CreateFailedResult<byte[]>(read);
				}
				OperateResult<byte[]> valid = ResponseValidAnalysis(read.Content, isRead: true);
				if (!valid.IsSuccess)
				{
					return OperateResult.CreateFailedResult<byte[]>(valid);
				}
				array.AddRange(valid.Content);
			}
			return OperateResult.CreateSuccessResult(array.ToArray());
		}

		public static OperateResult Write(IReadWriteDevice omron, byte unitNumber, string address, byte[] value)
		{
			byte unitNumber2 = (byte)SyHelper.ExtractParameter(ref address, "s", unitNumber);
			OperateResult<List<byte[]>> operateResult = BuildWriteWordCommand(address, value);
			if (!operateResult.IsSuccess)
			{
				return operateResult;
			}
			for (int i = 0; i < operateResult.Content.Count; i++)
			{
				OperateResult<byte[]> operateResult2 = omron.ReadFromCoreServer(PackCommand(operateResult.Content[i], unitNumber2));
				if (!operateResult2.IsSuccess)
				{
					return operateResult2;
				}
				OperateResult<byte[]> operateResult3 = ResponseValidAnalysis(operateResult2.Content, isRead: false);
				if (!operateResult3.IsSuccess)
				{
					return operateResult3;
				}
			}
			return OperateResult.CreateSuccessResult();
		}

		public static async Task<OperateResult> WriteAsync(IReadWriteDevice omron, byte unitNumber, string address, byte[] value)
		{
			byte station = (byte)SyHelper.ExtractParameter(ref address, "s", unitNumber);
			OperateResult<List<byte[]>> command = BuildWriteWordCommand(address, value);
			if (!command.IsSuccess)
			{
				return command;
			}
			for (int i = 0; i < command.Content.Count; i++)
			{
				OperateResult<byte[]> read = await omron.ReadFromCoreServerAsync(PackCommand(command.Content[i], station));
				if (!read.IsSuccess)
				{
					return read;
				}
				OperateResult<byte[]> valid = ResponseValidAnalysis(read.Content, isRead: false);
				if (!valid.IsSuccess)
				{
					return valid;
				}
			}
			return OperateResult.CreateSuccessResult();
		}

		public static OperateResult<string> ReadPlcType(IReadWriteDevice omron, byte unitNumber)
		{

			OperateResult<byte[]> operateResult = omron.ReadFromCoreServer(PackCommand(Encoding.ASCII.GetBytes("MM"), unitNumber));
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<string>(operateResult);
			}
			int num = Convert.ToInt32(Encoding.ASCII.GetString(operateResult.Content, 5, 2), 16);
			if (num > 0)
			{
				return new OperateResult<string>(num, "Unknown Error");
			}
			string @string = Encoding.ASCII.GetString(operateResult.Content, 7, 2);
			return GetModelText(@string);
		}

		public static OperateResult<int> ReadPlcMode(IReadWriteDevice omron, byte unitNumber)
		{

			OperateResult<byte[]> operateResult = omron.ReadFromCoreServer(PackCommand(Encoding.ASCII.GetBytes("MS"), unitNumber));
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<int>(operateResult);
			}
			int num = Convert.ToInt32(Encoding.ASCII.GetString(operateResult.Content, 5, 2), 16);
			if (num > 0)
			{
				return new OperateResult<int>(num, "Unknown Error");
			}
			byte[] array = Encoding.ASCII.GetString(operateResult.Content, 7, 4).ToHexBytes();
			return OperateResult.CreateSuccessResult(array[0] & 3);
		}

		public static OperateResult ChangePlcMode(IReadWriteDevice omron, byte unitNumber, byte mode)
		{

			OperateResult<byte[]> operateResult = omron.ReadFromCoreServer(PackCommand(Encoding.ASCII.GetBytes("SC" + mode.ToString("X2")), unitNumber));
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<int>(operateResult);
			}
			int num = Convert.ToInt32(Encoding.ASCII.GetString(operateResult.Content, 5, 2), 16);
			if (num > 0)
			{
				return new OperateResult<int>(num, "Unknown Error");
			}
			return OperateResult.CreateSuccessResult();
		}

		private static OperateResult<string, int> GetEMAddress(string address, int start, bool isRead)
		{
			string[] array = address.SplitDot();
			int num = Convert.ToInt32(array[0].Substring(start), 16);
			return OperateResult.CreateSuccessResult((isRead ? "RE" : "WE") + Encoding.ASCII.GetString(SoftBasic.BuildAsciiBytesFrom((byte)num)), (int)ushort.Parse(array[1]));
		}

		public static OperateResult<string, int> AnalysisAddress(string address, bool isBit, bool isRead)
		{
			try
			{
				if (address.StartsWith("DM", StringComparison.OrdinalIgnoreCase))
				{
					return OperateResult.CreateSuccessResult(isRead ? "RD" : "WD", (int)ushort.Parse(address.Substring(2)));
				}
				if (address.StartsWith("LR", StringComparison.OrdinalIgnoreCase))
				{
					return OperateResult.CreateSuccessResult(isRead ? "RL" : "WL", (int)ushort.Parse(address.Substring(2)));
				}
				if (address.StartsWith("HR", StringComparison.OrdinalIgnoreCase))
				{
					return OperateResult.CreateSuccessResult(isRead ? "RH" : "WH", (int)ushort.Parse(address.Substring(2)));
				}
				if (address.StartsWith("AR", StringComparison.OrdinalIgnoreCase))
				{
					return OperateResult.CreateSuccessResult(isRead ? "RJ" : "WJ", (int)ushort.Parse(address.Substring(2)));
				}
				if (address.StartsWith("CIO", StringComparison.OrdinalIgnoreCase))
				{
					return OperateResult.CreateSuccessResult(isRead ? "RR" : "WR", (int)ushort.Parse(address.Substring(3)));
				}
				if (address.StartsWith("TIM", StringComparison.OrdinalIgnoreCase))
				{
					return OperateResult.CreateSuccessResult(isRead ? "RC" : "WC", (int)ushort.Parse(address.Substring(3)));
				}
				if (address.StartsWith("CNT", StringComparison.OrdinalIgnoreCase))
				{
					return OperateResult.CreateSuccessResult(isRead ? "RC" : "WC", ushort.Parse(address.Substring(3)) + 2048);
				}
				if (address.StartsWith("EM", StringComparison.OrdinalIgnoreCase))
				{
					return GetEMAddress(address, 2, isRead);
				}
				switch (address[0])
				{
				case 'D':
				case 'd':
					return OperateResult.CreateSuccessResult(isRead ? "RD" : "WD", (int)ushort.Parse(address.Substring(1)));
				case 'C':
				case 'c':
					return OperateResult.CreateSuccessResult(isRead ? "RR" : "WR", (int)ushort.Parse(address.Substring(1)));
				case 'H':
				case 'h':
					return OperateResult.CreateSuccessResult(isRead ? "RH" : "WH", (int)ushort.Parse(address.Substring(1)));
				case 'A':
				case 'a':
					return OperateResult.CreateSuccessResult(isRead ? "RJ" : "WJ", (int)ushort.Parse(address.Substring(1)));
				case 'E':
				case 'e':
					return GetEMAddress(address, 1, isRead);
				default:
					throw new Exception(StringResources.Language.NotSupportedDataType);
				}
			}
			catch (Exception ex)
			{
				return new OperateResult<string, int>(ex.Message);
			}
		}

		public static OperateResult<List<byte[]>> BuildReadCommand(string address, ushort length, bool isBit)
		{
			OperateResult<string, int> operateResult = AnalysisAddress(address, isBit, isRead: true);
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<List<byte[]>>(operateResult);
			}
			int[] array = SoftBasic.SplitIntegerToArray(length, 30);
			List<byte[]> list = new List<byte[]>();
			for (int i = 0; i < array.Length; i++)
			{
				StringBuilder stringBuilder = new StringBuilder();
				stringBuilder.Append(operateResult.Content1);
				stringBuilder.Append(operateResult.Content2.ToString("D4"));
				stringBuilder.Append(array[i].ToString("D4"));
				list.Add(Encoding.ASCII.GetBytes(stringBuilder.ToString()));
				operateResult.Content2 += array[i];
			}
			return OperateResult.CreateSuccessResult(list);
		}

		public static OperateResult<List<byte[]>> BuildWriteWordCommand(string address, byte[] value)
		{
			OperateResult<string, int> operateResult = AnalysisAddress(address, isBit: false, isRead: false);
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<List<byte[]>>(operateResult);
			}
			List<byte[]> list = SoftBasic.ArraySplitByLength(value, 60);
			List<byte[]> list2 = new List<byte[]>();
			for (int i = 0; i < list.Count; i++)
			{
				StringBuilder stringBuilder = new StringBuilder();
				stringBuilder.Append(operateResult.Content1);
				stringBuilder.Append(operateResult.Content2.ToString("D4"));
				if (list[i].Length != 0)
				{
					stringBuilder.Append(list[i].ToHexString());
				}
				list2.Add(Encoding.ASCII.GetBytes(stringBuilder.ToString()));
				operateResult.Content2 += list[i].Length / 2;
			}
			return OperateResult.CreateSuccessResult(list2);
		}

		public static OperateResult<byte[]> ResponseValidAnalysis(byte[] response, bool isRead)
		{
			if (response.Length >= 11)
			{
				try
				{
					int num = Convert.ToInt32(Encoding.ASCII.GetString(response, 5, 2), 16);
					byte[] array = null;
					if (response.Length > 11)
					{
						array = Encoding.ASCII.GetString(response, 7, response.Length - 11).ToHexBytes();
					}
					if (num > 0)
					{
						return new OperateResult<byte[]>
						{
							ErrorCode = num,
							Message = GetErrorMessage(num),
							Content = array
						};
					}
					return OperateResult.CreateSuccessResult(array);
				}
				catch (Exception ex)
				{
					return new OperateResult<byte[]>("ResponseValidAnalysis failed: " + ex.Message + " Source: " + response.ToHexString(' '));
				}
			}
			return new OperateResult<byte[]>(StringResources.Language.OmronReceiveDataError);
		}

		public static byte[] PackCommand(byte[] cmd, byte unitNumber)
		{
			byte[] array = new byte[7 + cmd.Length];
			array[0] = 64;
			array[1] = SoftBasic.BuildAsciiBytesFrom(unitNumber)[0];
			array[2] = SoftBasic.BuildAsciiBytesFrom(unitNumber)[1];
			array[array.Length - 2] = 42;
			array[array.Length - 1] = 13;
			cmd.CopyTo(array, 3);
			int num = array[0];
			for (int i = 1; i < array.Length - 4; i++)
			{
				num ^= array[i];
			}
			array[array.Length - 4] = SoftBasic.BuildAsciiBytesFrom((byte)num)[0];
			array[array.Length - 3] = SoftBasic.BuildAsciiBytesFrom((byte)num)[1];
			return array;
		}

		public static OperateResult<string> GetModelText(string model)
		{
			return model switch
			{
				"30" => OperateResult.CreateSuccessResult("CS/CJ"),
				"01" => OperateResult.CreateSuccessResult("C250"),
				"02" => OperateResult.CreateSuccessResult("C500"),
				"03" => OperateResult.CreateSuccessResult("C120/C50"),
				"09" => OperateResult.CreateSuccessResult("C250F"),
				"0A" => OperateResult.CreateSuccessResult("C500F"),
				"0B" => OperateResult.CreateSuccessResult("C120F"),
				"0E" => OperateResult.CreateSuccessResult("C2000"),
				"10" => OperateResult.CreateSuccessResult("C1000H"),
				"11" => OperateResult.CreateSuccessResult("C2000H/CQM1/CPM1"),
				"12" => OperateResult.CreateSuccessResult("C20H/C28H/C40H, C200H, C200HS, C200HX/HG/HE (-ZE)"),
				"20" => OperateResult.CreateSuccessResult("CV500"),
				"21" => OperateResult.CreateSuccessResult("CV1000"),
				"22" => OperateResult.CreateSuccessResult("CV2000"),
				"40" => OperateResult.CreateSuccessResult("CVM1-CPU01-E"),
				"41" => OperateResult.CreateSuccessResult("CVM1-CPU11-E"),
				"42" => OperateResult.CreateSuccessResult("CVM1-CPU21-E"),
				_ => new OperateResult<string>("Unknown model, model code:" + model),
			};
		}

		public static string GetErrorMessage(int err)
		{
			return err switch
			{
				1 => "Not executable in RUN mode",
				2 => "Not executable in MONITOR mode",
				3 => "UM write-protected",
				4 => "Address over: The program address setting in an read or write command is above the highest program address.",
				11 => "Not executable in PROGRAM mode",
				19 => "The FCS is wrong.",
				20 => "The command format is wrong, or a command that cannot be divided has been divided, or the frame length is smaller than the minimum length for the applicable command.",
				21 => "1. The data is outside of the specified range or too long. 2.Hexadecimal data has not been specified.",
				22 => "Command not supported: The operand specified in an SV Read or SV Change command does not exist in the program.",
				24 => "Frame length error: The maximum frame length of 131 bytes was exceeded.",
				25 => "Not executable: The read SV exceeded 9,999, or an I/O memory batch read was executed when items to read were not registered for composite command, or access right was not obtained.",
				32 => "Could not create I/O table",
				33 => "Not executable due to CPU Unit CPU error( See note.)",
				35 => "User memory protected, The UM is read-protected or writeprotected.",
				163 => "Aborted due to FCS error in transmission data",
				164 => "Aborted due to format error in transmission data",
				165 => "Aborted due to entry number data error in transmission data",
				168 => "Aborted due to frame length error in transmission data",
				_ => StringResources.Language.UnknownError,
			};
		}
	}
}
