using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Sy.Communication.BasicFramework;
using Sy.Communication.Core;
using Sy.Communication.Core.IMessage;
using Sy.Communication.Core.Net;
using Sy.Communication.Reflection;

namespace Sy.Communication.Robot.YAMAHA
{
	public class YamahaRCX : NetworkDoubleBase
	{
		public YamahaRCX()
		{
			base.ByteTransform = new RegularByteTransform();
			base.ReceiveTimeOut = 30000;
		}

		public YamahaRCX(string ipAddress, int port)
			: this()
		{
			IpAddress = ipAddress;
			Port = port;
		}

		protected override INetMessage GetNewNetMessage()
		{
			return new SpecifiedCharacterMessage(13, 10);
		}

		public OperateResult<string[]> ReadFromServer(byte[] send, int lines)
		{
			OperateResult<string[]> operateResult = new OperateResult<string[]>();
			OperateResult<Socket> operateResult2 = null;
			pipeSocket.PipeLockEnter();
			try
			{
				operateResult2 = GetAvailableSocket();
				if (!operateResult2.IsSuccess)
				{
					pipeSocket.IsSocketError = true;
					base.AlienSession?.Offline();
					pipeSocket.PipeLockLeave();
					operateResult.CopyErrorFromOther(operateResult2);
					return operateResult;
				}
				List<string> list = new List<string>();
				bool flag = false;
				for (int i = 0; i < lines; i++)
				{
					OperateResult<byte[]> operateResult3 = ReadFromCoreServer(operateResult2.Content, send);
					if (!operateResult3.IsSuccess)
					{
						flag = true;
						pipeSocket.IsSocketError = true;
						base.AlienSession?.Offline();
						operateResult.CopyErrorFromOther(operateResult3);
						break;
					}
					list.Add(Encoding.ASCII.GetString(operateResult3.Content.RemoveLast(2)));
				}
				if (!flag)
				{
					pipeSocket.IsSocketError = false;
					operateResult.IsSuccess = true;
					operateResult.Content = list.ToArray();
					operateResult.Message = StringResources.Language.SuccessText;
				}
				ExtraAfterReadFromCoreServer(new OperateResult
				{
					IsSuccess = !flag
				});
				pipeSocket.PipeLockLeave();
			}
			catch
			{
				pipeSocket.PipeLockLeave();
				throw;
			}
			if (!isPersistentConn)
			{
				operateResult2?.Content?.Close();
			}
			return operateResult;
		}

		public async Task<OperateResult<string[]>> ReadFromServerAsync(byte[] send, int lines)
		{
			OperateResult<string[]> result = new OperateResult<string[]>();
			await Task.Run(delegate
			{
				pipeSocket.PipeLockEnter();
			});
			OperateResult<Socket> resultSocket;
			try
			{
				resultSocket = await GetAvailableSocketAsync();
				if (!resultSocket.IsSuccess)
				{
					pipeSocket.IsSocketError = true;
					base.AlienSession?.Offline();
					pipeSocket.PipeLockLeave();
					result.CopyErrorFromOther(resultSocket);
					return result;
				}
				List<string> buffers = new List<string>();
				bool isError = false;
				for (int i = 0; i < lines; i++)
				{
					OperateResult<byte[]> read = await ReadFromCoreServerAsync(resultSocket.Content, send);
					if (!read.IsSuccess)
					{
						isError = true;
						pipeSocket.IsSocketError = true;
						base.AlienSession?.Offline();
						result.CopyErrorFromOther(read);
						break;
					}
					buffers.Add(Encoding.ASCII.GetString(read.Content.RemoveLast(2)));
				}
				if (!isError)
				{
					pipeSocket.IsSocketError = false;
					result.IsSuccess = true;
					result.Content = buffers.ToArray();
					result.Message = StringResources.Language.SuccessText;
				}
				ExtraAfterReadFromCoreServer(new OperateResult
				{
					IsSuccess = !isError
				});
				pipeSocket.PipeLockLeave();
			}
			catch
			{
				pipeSocket.PipeLockLeave();
				throw;
			}
			if (!isPersistentConn)
			{
				resultSocket?.Content?.Close();
			}
			return result;
		}

		public async Task<OperateResult<string[]>> ReadCommandAsync(string command, int lines)
		{
			byte[] buffer = SoftBasic.SpliceArray<byte>(Encoding.ASCII.GetBytes(command), new byte[2] { 13, 10 });
			return await ReadFromServerAsync(buffer, lines);
		}

		public async Task<OperateResult> ResetAsync()
		{
			OperateResult<string[]> read = await ReadCommandAsync("@ RESET ", 1);
			if (!read.IsSuccess)
			{
				return read;
			}
			return CheckResponseOk(read.Content[0]);
		}

		public async Task<OperateResult> RunAsync()
		{
			OperateResult<string[]> read = await ReadCommandAsync("@ RUN ", 1);
			if (!read.IsSuccess)
			{
				return read;
			}
			return CheckResponseOk(read.Content[0]);
		}

		public async Task<OperateResult> StopAsync()
		{
			OperateResult<string[]> read = await ReadCommandAsync("@ STOP ", 1);
			if (!read.IsSuccess)
			{
				return read;
			}
			return CheckResponseOk(read.Content[0]);
		}

		public async Task<OperateResult<int>> ReadMotorStatusAsync()
		{
			OperateResult<string[]> read = await ReadCommandAsync("@?MOTOR ", 2);
			if (!read.IsSuccess)
			{
				return OperateResult.CreateFailedResult<int>(read);
			}
			OperateResult check = CheckResponseOk(read.Content[1]);
			if (!check.IsSuccess)
			{
				return OperateResult.CreateFailedResult<int>(check);
			}
			return OperateResult.CreateSuccessResult(Convert.ToInt32(read.Content[0]));
		}

		public async Task<OperateResult<int>> ReadModeStatusAsync()
		{
			OperateResult<string[]> read = await ReadCommandAsync("@?MODE ", 2);
			if (!read.IsSuccess)
			{
				return OperateResult.CreateFailedResult<int>(read);
			}
			OperateResult check = CheckResponseOk(read.Content[1]);
			if (!check.IsSuccess)
			{
				return OperateResult.CreateFailedResult<int>(check);
			}
			return OperateResult.CreateSuccessResult(Convert.ToInt32(read.Content[0]));
		}

		public async Task<OperateResult<float[]>> ReadJointsAsync()
		{
			OperateResult<string[]> read = await ReadCommandAsync("@?WHERE ", 1);
			if (!read.IsSuccess)
			{
				return OperateResult.CreateFailedResult<float[]>(read);
			}
			return OperateResult.CreateSuccessResult((from m in read.Content[0].Split(new char[1] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
				select Convert.ToSingle(m)).ToArray());
		}

		public async Task<OperateResult<int>> ReadEmergencyStatusAsync()
		{
			OperateResult<string[]> read = await ReadCommandAsync("@?EMG ", 2);
			if (!read.IsSuccess)
			{
				return OperateResult.CreateFailedResult<int>(read);
			}
			OperateResult check = CheckResponseOk(read.Content[1]);
			if (!check.IsSuccess)
			{
				return OperateResult.CreateFailedResult<int>(check);
			}
			return OperateResult.CreateSuccessResult(Convert.ToInt32(read.Content[0]));
		}

		[SyMqttApi(Description = "The method of reading the specified command requires the specified command and the line number information of the received command")]
		public OperateResult<string[]> ReadCommand(string command, int lines)
		{
			byte[] send = SoftBasic.SpliceArray<byte>(Encoding.ASCII.GetBytes(command), new byte[2] { 13, 10 });
			return ReadFromServer(send, lines);
		}

		private OperateResult CheckResponseOk(string msg)
		{
			if (msg.StartsWith("OK"))
			{
				return OperateResult.CreateSuccessResult();
			}
			return new OperateResult(msg);
		}

		[SyMqttApi(Description = "Specify the program reset information to reset all programs. When the program is restarted")]
		public OperateResult Reset()
		{
			OperateResult<string[]> operateResult = ReadCommand("@ RESET ", 1);
			if (!operateResult.IsSuccess)
			{
				return operateResult;
			}
			return CheckResponseOk(operateResult.Content[0]);
		}

		[SyMqttApi(Description = "Execute the program to run. Execute all RUN state programs.")]
		public OperateResult Run()
		{
			OperateResult<string[]> operateResult = ReadCommand("@ RUN ", 1);
			if (!operateResult.IsSuccess)
			{
				return operateResult;
			}
			return CheckResponseOk(operateResult.Content[0]);
		}

		public OperateResult Load(string program, int taskId)
		{
			OperateResult<string[]> operateResult = ReadCommand($"＠ LOAD <{program}>, T{taskId}", 1);
			if (!operateResult.IsSuccess)
			{
				return operateResult;
			}
			return CheckResponseOk(operateResult.Content[0]);
		}

		[SyMqttApi(Description = "The execution program stops. Execute all STOP state programs.")]
		public OperateResult Stop()
		{
			OperateResult<string[]> operateResult = ReadCommand("@ STOP ", 1);
			if (!operateResult.IsSuccess)
			{
				return operateResult;
			}
			return CheckResponseOk(operateResult.Content[0]);
		}

		public OperateResult JogXY(int axis, int robot = 1)
		{
			StringBuilder stringBuilder = new StringBuilder("@ JOGXY ");
			if (robot != 1)
			{
				stringBuilder.Append($"[{robot}] ");
			}
			stringBuilder.Append(Math.Abs(axis).ToString());
			stringBuilder.Append((axis > 0) ? "+" : "-");
			OperateResult<string[]> operateResult = ReadCommand(stringBuilder.ToString(), 2);
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<int>(operateResult);
			}
			return operateResult;
		}

		[SyMqttApi(Description = "Get the motor power status, return 0: motor power off; 1: motor power on; 2: motor power on + all robot servos on")]
		public OperateResult<int> ReadMotorStatus()
		{
			OperateResult<string[]> operateResult = ReadCommand("@?MOTOR ", 2);
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<int>(operateResult);
			}
			OperateResult operateResult2 = CheckResponseOk(operateResult.Content[1]);
			if (!operateResult2.IsSuccess)
			{
				return OperateResult.CreateFailedResult<int>(operateResult2);
			}
			return OperateResult.CreateSuccessResult(Convert.ToInt32(operateResult.Content[0]));
		}

		[SyMqttApi(Description = "Read mode status")]
		public OperateResult<int> ReadModeStatus()
		{
			OperateResult<string[]> operateResult = ReadCommand("@?MODE ", 2);
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<int>(operateResult);
			}
			OperateResult operateResult2 = CheckResponseOk(operateResult.Content[1]);
			if (!operateResult2.IsSuccess)
			{
				return OperateResult.CreateFailedResult<int>(operateResult2);
			}
			return OperateResult.CreateSuccessResult(Convert.ToInt32(operateResult.Content[0]));
		}

		[SyMqttApi(Description = "Read the basic data information of the joint")]
		public OperateResult<float[]> ReadJoints()
		{
			OperateResult<string[]> operateResult = ReadCommand("@?WHERE ", 1);
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<float[]>(operateResult);
			}
			return OperateResult.CreateSuccessResult((from m in operateResult.Content[0].Split(new char[1] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
				select Convert.ToSingle(m)).ToArray());
		}

		[SyMqttApi(Description = "Read emergency stop state, 0: normal state, 1: emergency stop state")]
		public OperateResult<int> ReadEmergencyStatus()
		{
			OperateResult<string[]> operateResult = ReadCommand("@?EMG ", 2);
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<int>(operateResult);
			}
			OperateResult operateResult2 = CheckResponseOk(operateResult.Content[1]);
			if (!operateResult2.IsSuccess)
			{
				return OperateResult.CreateFailedResult<int>(operateResult2);
			}
			return OperateResult.CreateSuccessResult(Convert.ToInt32(operateResult.Content[0]));
		}
	}
}
