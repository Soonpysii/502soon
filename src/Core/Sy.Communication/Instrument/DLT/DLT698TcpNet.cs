using System;
using System.Threading.Tasks;
using Sy.Communication.Core;
using Sy.Communication.Instrument.DLT.Helper;

namespace Sy.Communication.Instrument.DLT
{
	public class DLT698TcpNet : DLT698OverTcp, IDlt698, IReadWriteDevice, IReadWriteNet
	{
		public DLT698TcpNet()
		{
		}

		public DLT698TcpNet(string station = "AAAAAAAAAAAA")
			: base(station)
		{
		}

		public DLT698TcpNet(string ipAddress, int port, string station = "AAAAAAAAAAAA")
			: base(ipAddress, port, station)
		{
		}

		protected override OperateResult InitializationOnConnect()
		{
			OperateResult<byte[]> operateResult = ReadFromCoreServer(CommunicationPipe, DLT698Helper.BuildEntireCommand(129, base.Station, base.CA, CreateLoginApdu(1, 0, 0)).Content, hasResponseData: true, usePackAndUnpack: true);
			if (!operateResult.IsSuccess)
			{
				return operateResult;
			}
			OperateResult<byte[]> operateResult2 = ReadFromCoreServer(CommunicationPipe, DLT698Helper.BuildEntireCommand(129, base.Station, base.CA, CreateConnectApdu()).Content, hasResponseData: true, usePackAndUnpack: true);
			if (!operateResult2.IsSuccess)
			{
				return operateResult2;
			}
			return base.InitializationOnConnect();
		}

		protected override async Task<OperateResult> InitializationOnConnectAsync()
		{
			OperateResult<byte[]> read1 = await ReadFromCoreServerAsync(CommunicationPipe, DLT698Helper.BuildEntireCommand(129, base.Station, base.CA, CreateLoginApdu(1, 0, 0)).Content, hasResponseData: true, usePackAndUnpack: true);
			if (!read1.IsSuccess)
			{
				return read1;
			}
			OperateResult<byte[]> read2 = await ReadFromCoreServerAsync(CommunicationPipe, DLT698Helper.BuildEntireCommand(129, base.Station, base.CA, CreateConnectApdu()).Content, hasResponseData: true, usePackAndUnpack: true);
			if (!read2.IsSuccess)
			{
				return read2;
			}
			return await base.InitializationOnConnectAsync();
		}

		public override string ToString()
		{
			return $"DLT698TcpNet[{IpAddress}:{Port}]";
		}

		private static byte GetDayOfWeek(DayOfWeek dayOfWeek)
		{
			return dayOfWeek switch
			{
				DayOfWeek.Monday => 1,
				DayOfWeek.Tuesday => 2,
				DayOfWeek.Wednesday => 3,
				DayOfWeek.Thursday => 4,
				DayOfWeek.Friday => 5,
				DayOfWeek.Saturday => 6,
				_ => 7,
			};
		}

		internal static byte[] CreateLoginApdu(byte services = 1, byte piid = 0, byte type = 0)
		{
			byte[] array = new byte[15]
			{
				services, piid, type, 0, 132, 0, 0, 0, 0, 0,
				0, 0, 0, 0, 0
			};
			DateTime now = DateTime.Now;
			array[5] = BitConverter.GetBytes(now.Year)[1];
			array[6] = BitConverter.GetBytes(now.Year)[0];
			array[7] = BitConverter.GetBytes(now.Month)[0];
			array[8] = BitConverter.GetBytes(now.Day)[0];
			array[9] = GetDayOfWeek(now.DayOfWeek);
			array[10] = (byte)now.Hour;
			array[11] = (byte)now.Minute;
			array[12] = (byte)now.Second;
			array[13] = BitConverter.GetBytes(now.Millisecond)[1];
			array[14] = BitConverter.GetBytes(now.Millisecond)[0];
			return array;
		}

		internal static byte[] CreateConnectApdu()
		{
			return "02 00 00 10 FF FF FF FF FF FF FF FF FF FF FF FF FF FF FF FF FF FF FF FF FF FF FF FF 04 00 04 00 01 04 00 00 00 00 64 00 00".ToHexBytes();
		}
	}
}
