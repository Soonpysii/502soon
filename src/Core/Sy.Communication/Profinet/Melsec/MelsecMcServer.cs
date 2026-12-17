using System;
using System.IO;
using System.Linq;
using System.Text;
using Sy.Communication.BasicFramework;
using Sy.Communication.Core;
using Sy.Communication.Core.Address;
using Sy.Communication.Core.Device;
using Sy.Communication.Core.IMessage;
using Sy.Communication.Core.Net;
using Sy.Communication.Profinet.Melsec.Helper;
using Sy.Communication.Reflection;

namespace Sy.Communication.Profinet.Melsec
{
	public class MelsecMcServer : DeviceServer
	{
		private SoftBuffer xBuffer;

		private SoftBuffer yBuffer;

		private SoftBuffer mBuffer;

		private SoftBuffer lBuffer;

		private SoftBuffer dBuffer;

		private SoftBuffer wBuffer;

		private SoftBuffer bBuffer;

		private SoftBuffer sBuffer;

		private SoftBuffer fBuffer;

		private SoftBuffer rBuffer;

		private SoftBuffer zrBuffer;

		private const int DataPoolLength = 65536;

		private bool isBinary = true;

		public bool IsBinary
		{
			get
			{
				return isBinary;
			}
			set
			{
				isBinary = value;
			}
		}

		public MelsecMcServer(bool isBinary = true)
		{
			xBuffer = new SoftBuffer(65536);
			yBuffer = new SoftBuffer(65536);
			mBuffer = new SoftBuffer(65536);
			lBuffer = new SoftBuffer(65536);
			dBuffer = new SoftBuffer(262144);
			wBuffer = new SoftBuffer(131072);
			bBuffer = new SoftBuffer(65536);
			rBuffer = new SoftBuffer(131072);
			zrBuffer = new SoftBuffer(262144);
			sBuffer = new SoftBuffer(65536);
			fBuffer = new SoftBuffer(65536);
			base.WordLength = 1;
			base.ByteTransform = new RegularByteTransform();
			this.isBinary = isBinary;
			LogMsgFormatBinary = isBinary;
		}

		[SyMqttApi("ReadByteArray", "")]
		public override OperateResult<byte[]> Read(string address, ushort length)
		{
			OperateResult<McAddressData> operateResult = McAddressData.ParseMelsecFrom(address, length, isBit: false);
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(operateResult);
			}
			if (operateResult.Content.McDataType.DataType == 1)
			{
				OperateResult<SoftBuffer> boolSoftBufferByDataCode = GetBoolSoftBufferByDataCode(operateResult.Content.McDataType.DataCode);
				if (!boolSoftBufferByDataCode.IsSuccess)
				{
					return OperateResult.CreateFailedResult<byte[]>(boolSoftBufferByDataCode);
				}
				bool[] array = (from m in boolSoftBufferByDataCode.Content.GetBytes(operateResult.Content.AddressStart, length * 16)
					select m != 0).ToArray();
				return OperateResult.CreateSuccessResult(SoftBasic.BoolArrayToByte(array));
			}
			OperateResult<SoftBuffer> wordSoftBufferByDataCode = GetWordSoftBufferByDataCode(operateResult.Content.McDataType.DataCode);
			if (!wordSoftBufferByDataCode.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(wordSoftBufferByDataCode);
			}
			return OperateResult.CreateSuccessResult(wordSoftBufferByDataCode.Content.GetBytes(operateResult.Content.AddressStart * 2, length * 2));
		}

		[SyMqttApi("WriteByteArray", "")]
		public override OperateResult Write(string address, byte[] value)
		{
			OperateResult<McAddressData> operateResult = McAddressData.ParseMelsecFrom(address, 0, isBit: false);
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<byte[]>(operateResult);
			}
			if (operateResult.Content.McDataType.DataType == 1)
			{
				OperateResult<SoftBuffer> boolSoftBufferByDataCode = GetBoolSoftBufferByDataCode(operateResult.Content.McDataType.DataCode);
				if (!boolSoftBufferByDataCode.IsSuccess)
				{
					return boolSoftBufferByDataCode;
				}
				byte[] data = (from m in SoftBasic.ByteToBoolArray(value)
					select (byte)(m ? 1 : 0)).ToArray();
				boolSoftBufferByDataCode.Content.SetBytes(data, operateResult.Content.AddressStart);
				return OperateResult.CreateSuccessResult();
			}
			OperateResult<SoftBuffer> wordSoftBufferByDataCode = GetWordSoftBufferByDataCode(operateResult.Content.McDataType.DataCode);
			if (!wordSoftBufferByDataCode.IsSuccess)
			{
				return wordSoftBufferByDataCode;
			}
			wordSoftBufferByDataCode.Content.SetBytes(value, operateResult.Content.AddressStart * 2);
			return OperateResult.CreateSuccessResult();
		}

		private OperateResult<SoftBuffer> GetBoolSoftBufferByDataCode(ushort dataCode)
		{
			if (dataCode == MelsecMcDataType.M.DataCode)
			{
				return OperateResult.CreateSuccessResult(mBuffer);
			}
			if (dataCode == MelsecMcDataType.X.DataCode)
			{
				return OperateResult.CreateSuccessResult(xBuffer);
			}
			if (dataCode == MelsecMcDataType.Y.DataCode)
			{
				return OperateResult.CreateSuccessResult(yBuffer);
			}
			if (dataCode == MelsecMcDataType.L.DataCode)
			{
				return OperateResult.CreateSuccessResult(lBuffer);
			}
			if (dataCode == MelsecMcDataType.B.DataCode)
			{
				return OperateResult.CreateSuccessResult(bBuffer);
			}
			if (dataCode == MelsecMcDataType.S.DataCode)
			{
				return OperateResult.CreateSuccessResult(sBuffer);
			}
			if (dataCode == MelsecMcDataType.F.DataCode)
			{
				return OperateResult.CreateSuccessResult(fBuffer);
			}
			return new OperateResult<SoftBuffer>(StringResources.Language.NotSupportedDataType);
		}

		private OperateResult<SoftBuffer> GetWordSoftBufferByDataCode(ushort dataCode)
		{
			if (dataCode == MelsecMcDataType.D.DataCode)
			{
				return OperateResult.CreateSuccessResult(dBuffer);
			}
			if (dataCode == MelsecMcDataType.W.DataCode)
			{
				return OperateResult.CreateSuccessResult(wBuffer);
			}
			if (dataCode == MelsecMcDataType.R.DataCode)
			{
				return OperateResult.CreateSuccessResult(rBuffer);
			}
			if (dataCode == MelsecMcDataType.ZR.DataCode)
			{
				return OperateResult.CreateSuccessResult(zrBuffer);
			}
			return new OperateResult<SoftBuffer>(StringResources.Language.NotSupportedDataType);
		}

		[SyMqttApi("ReadBoolArray", "")]
		public override OperateResult<bool[]> ReadBool(string address, ushort length)
		{
			if (address.Contains("."))
			{
				return SyHelper.ReadBool(this, address, length);
			}
			OperateResult<McAddressData> operateResult = McAddressData.ParseMelsecFrom(address, 0, isBit: true);
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<bool[]>(operateResult);
			}
			if (operateResult.Content.McDataType.DataType == 0)
			{
				return new OperateResult<bool[]>(StringResources.Language.MelsecCurrentTypeNotSupportedWordOperate);
			}
			OperateResult<SoftBuffer> boolSoftBufferByDataCode = GetBoolSoftBufferByDataCode(operateResult.Content.McDataType.DataCode);
			if (!boolSoftBufferByDataCode.IsSuccess)
			{
				return OperateResult.CreateFailedResult<bool[]>(boolSoftBufferByDataCode);
			}
			return OperateResult.CreateSuccessResult((from m in boolSoftBufferByDataCode.Content.GetBytes(operateResult.Content.AddressStart, length)
				select m != 0).ToArray());
		}

		[SyMqttApi("WriteBoolArray", "")]
		public override OperateResult Write(string address, bool[] value)
		{
			int num = -1;
			if (address.Contains("."))
			{
				num = SyHelper.CalculateBitStartIndex(address.Substring(address.IndexOf('.') + 1));
				address = address.Substring(0, address.IndexOf('.'));
			}
			OperateResult<McAddressData> operateResult = McAddressData.ParseMelsecFrom(address, 0, isBit: true);
			if (!operateResult.IsSuccess)
			{
				return OperateResult.CreateFailedResult<bool[]>(operateResult);
			}
			if (num >= 0)
			{
				if (operateResult.Content.McDataType.DataType == 1)
				{
					return new OperateResult<bool[]>(StringResources.Language.MelsecCurrentTypeNotSupportedBitOperate);
				}
				OperateResult<SoftBuffer> wordSoftBufferByDataCode = GetWordSoftBufferByDataCode(operateResult.Content.McDataType.DataCode);
				if (!wordSoftBufferByDataCode.IsSuccess)
				{
					return OperateResult.CreateFailedResult<bool[]>(wordSoftBufferByDataCode);
				}
				wordSoftBufferByDataCode.Content.SetBool(value, operateResult.Content.AddressStart * 16 + num);
			}
			else
			{
				if (operateResult.Content.McDataType.DataType == 0)
				{
					return new OperateResult<bool[]>(StringResources.Language.MelsecCurrentTypeNotSupportedWordOperate);
				}
				OperateResult<SoftBuffer> boolSoftBufferByDataCode = GetBoolSoftBufferByDataCode(operateResult.Content.McDataType.DataCode);
				if (!boolSoftBufferByDataCode.IsSuccess)
				{
					return OperateResult.CreateFailedResult<bool[]>(boolSoftBufferByDataCode);
				}
				boolSoftBufferByDataCode.Content.SetBytes(value.Select((bool m) => (byte)(m ? 1 : 0)).ToArray(), operateResult.Content.AddressStart);
			}
			return OperateResult.CreateSuccessResult();
		}

		protected override INetMessage GetNewNetMessage()
		{
			if (isBinary)
			{
				return new MelsecQnA3EBinaryMessage();
			}
			return new MelsecQnA3EAsciiMessage();
		}

		protected override OperateResult<byte[]> ReadFromCoreServer(PipeSession session, byte[] receive)
		{
			if (isBinary)
			{
				return OperateResult.CreateSuccessResult(ReadFromMcCore(receive.RemoveBegin(11)));
			}
			return OperateResult.CreateSuccessResult(ReadFromMcAsciiCore(receive.RemoveBegin(22)));
		}

		protected virtual byte[] ReadFromMcCore(byte[] mcCore)
		{
			if (mcCore[0] == 1 && mcCore[1] == 4)
			{
				return ReadByCommand(mcCore);
			}
			if (mcCore[0] == 3 && mcCore[1] == 4)
			{
				return ReadRandomByCommand(mcCore);
			}
			if (mcCore[0] == 6 && mcCore[1] == 4)
			{
				return ReadBlockByCommand(mcCore);
			}
			if (mcCore[0] == 1 && mcCore[1] == 20)
			{
				if (!base.EnableWrite)
				{
					return PackCommand(49250, null);
				}
				return PackCommand(0, WriteByMessage(mcCore));
			}
			return null;
		}

		protected virtual byte[] ReadFromMcAsciiCore(byte[] mcCore)
		{
			if (mcCore[0] == 48 && mcCore[1] == 52 && mcCore[2] == 48 && mcCore[3] == 49)
			{
				return ReadAsciiByCommand(mcCore);
			}
			if (mcCore[0] == 49 && mcCore[1] == 52 && mcCore[2] == 48 && mcCore[3] == 49)
			{
				if (!base.EnableWrite)
				{
					return PackCommand(49250, null);
				}
				return PackCommand(0, WriteAsciiByMessage(mcCore));
			}
			return null;
		}

		protected virtual byte[] PackCommand(ushort status, byte[] data)
		{
			if (data == null)
			{
				data = new byte[0];
			}
			if (isBinary)
			{
				byte[] array = new byte[11 + data.Length];
				SoftBasic.HexStringToBytes("D0 00 00 FF FF 03 00 00 00 00 00").CopyTo(array, 0);
				if (data.Length != 0)
				{
					data.CopyTo(array, 11);
				}
				BitConverter.GetBytes((short)(data.Length + 2)).CopyTo(array, 7);
				BitConverter.GetBytes(status).CopyTo(array, 9);
				return array;
			}
			byte[] array2 = new byte[22 + data.Length];
			Encoding.ASCII.GetBytes("D00000FF03FF0000000000").CopyTo(array2, 0);
			if (data.Length != 0)
			{
				data.CopyTo(array2, 22);
			}
			Encoding.ASCII.GetBytes((data.Length + 4).ToString("X4")).CopyTo(array2, 14);
			Encoding.ASCII.GetBytes(status.ToString("X4")).CopyTo(array2, 18);
			return array2;
		}

		private byte[] ReadByCommand(byte[] command)
		{
			ushort num = base.ByteTransform.TransUInt16(command, 8);
			int num2 = command[6] * 65536 + command[5] * 256 + command[4];
			if (command[2] == 1)
			{
				if (num > 7168)
				{
					return PackCommand(49233, null);
				}
				OperateResult<SoftBuffer> boolSoftBufferByDataCode = GetBoolSoftBufferByDataCode(command[7]);
				if (!boolSoftBufferByDataCode.IsSuccess)
				{
					return PackCommand(49242, null);
				}
				return PackCommand(0, MelsecHelper.TransBoolArrayToByteData(boolSoftBufferByDataCode.Content.GetBytes(num2, num)));
			}
			if (num > 960)
			{
				return PackCommand(49233, null);
			}
			OperateResult<SoftBuffer> boolSoftBufferByDataCode2 = GetBoolSoftBufferByDataCode(command[7]);
			if (boolSoftBufferByDataCode2.IsSuccess)
			{
				return PackCommand(0, (from m in boolSoftBufferByDataCode2.Content.GetBytes(num2, num * 16)
					select m != 0).ToArray().ToByteArray());
			}
			boolSoftBufferByDataCode2 = GetWordSoftBufferByDataCode(command[7]);
			if (boolSoftBufferByDataCode2.IsSuccess)
			{
				return PackCommand(0, boolSoftBufferByDataCode2.Content.GetBytes(num2 * 2, num * 2));
			}
			return PackCommand(49242, null);
		}

		private byte[] ReadRandomByCommand(byte[] command)
		{
			int num = command[4];
			byte[] array = new byte[num * 2];
			for (int i = 0; i < num; i++)
			{
				int num2 = command[8 + 4 * i] * 65536 + command[7 + 4 * i] * 256 + command[6 + 4 * i];
				if (command[9 + 4 * i] == MelsecMcDataType.M.DataCode)
				{
					(from m in mBuffer.GetBytes(num2, 16)
						select m != 0).ToArray().ToByteArray().CopyTo(array, i * 2);
				}
				else if (command[9 + 4 * i] == MelsecMcDataType.X.DataCode)
				{
					(from m in xBuffer.GetBytes(num2, 16)
						select m != 0).ToArray().ToByteArray().CopyTo(array, i * 2);
				}
				else if (command[9 + 4 * i] == MelsecMcDataType.Y.DataCode)
				{
					(from m in yBuffer.GetBytes(num2, 16)
						select m != 0).ToArray().ToByteArray().CopyTo(array, i * 2);
				}
				else if (command[9 + 4 * i] == MelsecMcDataType.B.DataCode)
				{
					(from m in bBuffer.GetBytes(num2, 16)
						select m != 0).ToArray().ToByteArray().CopyTo(array, i * 2);
				}
				else if (command[9 + 4 * i] == MelsecMcDataType.L.DataCode)
				{
					(from m in lBuffer.GetBytes(num2, 16)
						select m != 0).ToArray().ToByteArray().CopyTo(array, i * 2);
				}
				else if (command[9 + 4 * i] == MelsecMcDataType.S.DataCode)
				{
					(from m in sBuffer.GetBytes(num2, 16)
						select m != 0).ToArray().ToByteArray().CopyTo(array, i * 2);
				}
				else if (command[9 + 4 * i] == MelsecMcDataType.F.DataCode)
				{
					(from m in fBuffer.GetBytes(num2, 16)
						select m != 0).ToArray().ToByteArray().CopyTo(array, i * 2);
				}
				else if (command[9 + 4 * i] == MelsecMcDataType.D.DataCode)
				{
					dBuffer.GetBytes(num2 * 2, 2).CopyTo(array, i * 2);
				}
				else if (command[9 + 4 * i] == MelsecMcDataType.W.DataCode)
				{
					wBuffer.GetBytes(num2 * 2, 2).CopyTo(array, i * 2);
				}
				else if (command[9 + 4 * i] == MelsecMcDataType.R.DataCode)
				{
					rBuffer.GetBytes(num2 * 2, 2).CopyTo(array, i * 2);
				}
				else if (command[9 + 4 * i] == MelsecMcDataType.ZR.DataCode)
				{
					zrBuffer.GetBytes(num2 * 2, 2).CopyTo(array, i * 2);
				}
			}
			return PackCommand(0, array);
		}

		private byte[] ReadBlockByCommand(byte[] command)
		{
			int num = command[4];
			MemoryStream memoryStream = new MemoryStream();
			for (int i = 0; i < num; i++)
			{
				int num2 = command[8 + 6 * i] * 65536 + command[7 + 6 * i] * 256 + command[6 + 6 * i];
				ushort num3 = base.ByteTransform.TransUInt16(command, 10 + 6 * i);
				if (command[9 + 6 * i] == MelsecMcDataType.M.DataCode)
				{
					memoryStream.Write((from m in mBuffer.GetBytes(num2, num3 * 16)
						select m != 0).ToArray().ToByteArray());
				}
				else if (command[9 + 6 * i] == MelsecMcDataType.X.DataCode)
				{
					memoryStream.Write((from m in xBuffer.GetBytes(num2, num3 * 16)
						select m != 0).ToArray().ToByteArray());
				}
				else if (command[9 + 6 * i] == MelsecMcDataType.Y.DataCode)
				{
					memoryStream.Write((from m in yBuffer.GetBytes(num2, num3 * 16)
						select m != 0).ToArray().ToByteArray());
				}
				else if (command[9 + 6 * i] == MelsecMcDataType.B.DataCode)
				{
					memoryStream.Write((from m in bBuffer.GetBytes(num2, num3 * 16)
						select m != 0).ToArray().ToByteArray());
				}
				else if (command[9 + 6 * i] == MelsecMcDataType.L.DataCode)
				{
					memoryStream.Write((from m in lBuffer.GetBytes(num2, num3 * 16)
						select m != 0).ToArray().ToByteArray());
				}
				else if (command[9 + 6 * i] == MelsecMcDataType.S.DataCode)
				{
					memoryStream.Write((from m in sBuffer.GetBytes(num2, num3 * 16)
						select m != 0).ToArray().ToByteArray());
				}
				else if (command[9 + 6 * i] == MelsecMcDataType.F.DataCode)
				{
					memoryStream.Write((from m in fBuffer.GetBytes(num2, num3 * 16)
						select m != 0).ToArray().ToByteArray());
				}
				else if (command[9 + 6 * i] == MelsecMcDataType.D.DataCode)
				{
					memoryStream.Write(dBuffer.GetBytes(num2 * 2, num3 * 2));
				}
				else if (command[9 + 6 * i] == MelsecMcDataType.W.DataCode)
				{
					memoryStream.Write(wBuffer.GetBytes(num2 * 2, num3 * 2));
				}
				else if (command[9 + 6 * i] == MelsecMcDataType.R.DataCode)
				{
					memoryStream.Write(rBuffer.GetBytes(num2 * 2, num3 * 2));
				}
				else if (command[9 + 6 * i] == MelsecMcDataType.ZR.DataCode)
				{
					memoryStream.Write(zrBuffer.GetBytes(num2 * 2, num3 * 2));
				}
			}
			return PackCommand(0, memoryStream.ToArray());
		}

		private byte[] ReadAsciiPackCommand(SoftBuffer softBuffer, int startIndex, ushort length, bool isBool)
		{
			if (isBool)
			{
				bool[] array = (from m in softBuffer.GetBytes(startIndex, length * 16)
					select m != 0).ToArray();
				return PackCommand(0, MelsecHelper.TransByteArrayToAsciiByteArray(SoftBasic.BoolArrayToByte(array)));
			}
			return PackCommand(0, MelsecHelper.TransByteArrayToAsciiByteArray(softBuffer.GetBytes(startIndex * 2, length * 2)));
		}

		private byte[] ReadAsciiByCommand(byte[] command)
		{
			ushort num = Convert.ToUInt16(Encoding.ASCII.GetString(command, 16, 4), 16);
			string @string = Encoding.ASCII.GetString(command, 8, 2);
			int num2 = 0;
			num2 = ((!(@string == MelsecMcDataType.X.AsciiCode) && !(@string == MelsecMcDataType.Y.AsciiCode) && !(@string == MelsecMcDataType.W.AsciiCode) && !(@string == MelsecMcDataType.B.AsciiCode) && !(@string == MelsecMcDataType.L.AsciiCode)) ? Convert.ToInt32(Encoding.ASCII.GetString(command, 10, 6)) : Convert.ToInt32(Encoding.ASCII.GetString(command, 10, 6), 16));
			if (command[7] == 49)
			{
				if (num > 3584)
				{
					return PackCommand(49233, null);
				}
				if (@string == MelsecMcDataType.M.AsciiCode)
				{
					return PackCommand(0, (from m in mBuffer.GetBytes(num2, num)
						select (byte)((m != 0) ? 49 : 48)).ToArray());
				}
				if (@string == MelsecMcDataType.X.AsciiCode)
				{
					return PackCommand(0, (from m in xBuffer.GetBytes(num2, num)
						select (byte)((m != 0) ? 49 : 48)).ToArray());
				}
				if (@string == MelsecMcDataType.Y.AsciiCode)
				{
					return PackCommand(0, (from m in yBuffer.GetBytes(num2, num)
						select (byte)((m != 0) ? 49 : 48)).ToArray());
				}
				if (@string == MelsecMcDataType.B.AsciiCode)
				{
					return PackCommand(0, (from m in bBuffer.GetBytes(num2, num)
						select (byte)((m != 0) ? 49 : 48)).ToArray());
				}
				if (@string == MelsecMcDataType.L.AsciiCode)
				{
					return PackCommand(0, (from m in lBuffer.GetBytes(num2, num)
						select (byte)((m != 0) ? 49 : 48)).ToArray());
				}
				if (@string == MelsecMcDataType.S.AsciiCode)
				{
					return PackCommand(0, (from m in sBuffer.GetBytes(num2, num)
						select (byte)((m != 0) ? 49 : 48)).ToArray());
				}
				if (@string == MelsecMcDataType.F.AsciiCode)
				{
					return PackCommand(0, (from m in fBuffer.GetBytes(num2, num)
						select (byte)((m != 0) ? 49 : 48)).ToArray());
				}
				return PackCommand(49242, null);
			}
			if (num > 960)
			{
				return PackCommand(49233, null);
			}
			if (@string == MelsecMcDataType.M.AsciiCode)
			{
				return ReadAsciiPackCommand(mBuffer, num2, num, isBool: true);
			}
			if (@string == MelsecMcDataType.X.AsciiCode)
			{
				return ReadAsciiPackCommand(xBuffer, num2, num, isBool: true);
			}
			if (@string == MelsecMcDataType.Y.AsciiCode)
			{
				return ReadAsciiPackCommand(yBuffer, num2, num, isBool: true);
			}
			if (@string == MelsecMcDataType.B.AsciiCode)
			{
				return ReadAsciiPackCommand(bBuffer, num2, num, isBool: true);
			}
			if (@string == MelsecMcDataType.L.AsciiCode)
			{
				return ReadAsciiPackCommand(lBuffer, num2, num, isBool: true);
			}
			if (@string == MelsecMcDataType.S.AsciiCode)
			{
				return ReadAsciiPackCommand(sBuffer, num2, num, isBool: true);
			}
			if (@string == MelsecMcDataType.F.AsciiCode)
			{
				return ReadAsciiPackCommand(fBuffer, num2, num, isBool: true);
			}
			if (@string == MelsecMcDataType.D.AsciiCode)
			{
				return ReadAsciiPackCommand(dBuffer, num2, num, isBool: false);
			}
			if (@string == MelsecMcDataType.W.AsciiCode)
			{
				return ReadAsciiPackCommand(wBuffer, num2, num, isBool: false);
			}
			if (@string == MelsecMcDataType.R.AsciiCode)
			{
				return ReadAsciiPackCommand(rBuffer, num2, num, isBool: false);
			}
			if (@string == MelsecMcDataType.ZR.AsciiCode)
			{
				return ReadAsciiPackCommand(zrBuffer, num2, num, isBool: false);
			}
			return PackCommand(49242, null);
		}

		private byte[] WriteByMessage(byte[] command)
		{
			if (!base.EnableWrite)
			{
				return null;
			}
			ushort count = base.ByteTransform.TransUInt16(command, 8);
			int num = command[6] * 65536 + command[5] * 256 + command[4];
			if (command[2] == 1)
			{
				byte[] source = McBinaryHelper.ExtractActualDataHelper(command.RemoveBegin(10), isBit: true);
				if (command[7] == MelsecMcDataType.M.DataCode)
				{
					mBuffer.SetBytes(source.Take(count).ToArray(), num);
				}
				else if (command[7] == MelsecMcDataType.X.DataCode)
				{
					xBuffer.SetBytes(source.Take(count).ToArray(), num);
				}
				else if (command[7] == MelsecMcDataType.Y.DataCode)
				{
					yBuffer.SetBytes(source.Take(count).ToArray(), num);
				}
				else if (command[7] == MelsecMcDataType.B.DataCode)
				{
					bBuffer.SetBytes(source.Take(count).ToArray(), num);
				}
				else if (command[7] == MelsecMcDataType.L.DataCode)
				{
					lBuffer.SetBytes(source.Take(count).ToArray(), num);
				}
				else if (command[7] == MelsecMcDataType.S.DataCode)
				{
					sBuffer.SetBytes(source.Take(count).ToArray(), num);
				}
				else
				{
					if (command[7] != MelsecMcDataType.F.DataCode)
					{
						throw new Exception(StringResources.Language.NotSupportedDataType);
					}
					fBuffer.SetBytes(source.Take(count).ToArray(), num);
				}
				return new byte[0];
			}
			if (command[7] == MelsecMcDataType.M.DataCode)
			{
				byte[] data = (from m in SoftBasic.ByteToBoolArray(SoftBasic.ArrayRemoveBegin(command, 10))
					select (byte)(m ? 1 : 0)).ToArray();
				mBuffer.SetBytes(data, num);
				return new byte[0];
			}
			if (command[7] == MelsecMcDataType.X.DataCode)
			{
				byte[] data2 = (from m in SoftBasic.ByteToBoolArray(SoftBasic.ArrayRemoveBegin(command, 10))
					select (byte)(m ? 1 : 0)).ToArray();
				xBuffer.SetBytes(data2, num);
				return new byte[0];
			}
			if (command[7] == MelsecMcDataType.Y.DataCode)
			{
				byte[] data3 = (from m in SoftBasic.ByteToBoolArray(SoftBasic.ArrayRemoveBegin(command, 10))
					select (byte)(m ? 1 : 0)).ToArray();
				yBuffer.SetBytes(data3, num);
				return new byte[0];
			}
			if (command[7] == MelsecMcDataType.B.DataCode)
			{
				byte[] data4 = (from m in SoftBasic.ByteToBoolArray(SoftBasic.ArrayRemoveBegin(command, 10))
					select (byte)(m ? 1 : 0)).ToArray();
				bBuffer.SetBytes(data4, num);
				return new byte[0];
			}
			if (command[7] == MelsecMcDataType.L.DataCode)
			{
				byte[] data5 = (from m in SoftBasic.ByteToBoolArray(SoftBasic.ArrayRemoveBegin(command, 10))
					select (byte)(m ? 1 : 0)).ToArray();
				lBuffer.SetBytes(data5, num);
				return new byte[0];
			}
			if (command[7] == MelsecMcDataType.S.DataCode)
			{
				byte[] data6 = (from m in SoftBasic.ByteToBoolArray(SoftBasic.ArrayRemoveBegin(command, 10))
					select (byte)(m ? 1 : 0)).ToArray();
				sBuffer.SetBytes(data6, num);
				return new byte[0];
			}
			if (command[7] == MelsecMcDataType.F.DataCode)
			{
				byte[] data7 = (from m in SoftBasic.ByteToBoolArray(SoftBasic.ArrayRemoveBegin(command, 10))
					select (byte)(m ? 1 : 0)).ToArray();
				fBuffer.SetBytes(data7, num);
				return new byte[0];
			}
			if (command[7] == MelsecMcDataType.D.DataCode)
			{
				dBuffer.SetBytes(SoftBasic.ArrayRemoveBegin(command, 10), num * 2);
				return new byte[0];
			}
			if (command[7] == MelsecMcDataType.W.DataCode)
			{
				wBuffer.SetBytes(SoftBasic.ArrayRemoveBegin(command, 10), num * 2);
				return new byte[0];
			}
			if (command[7] == MelsecMcDataType.R.DataCode)
			{
				rBuffer.SetBytes(SoftBasic.ArrayRemoveBegin(command, 10), num * 2);
				return new byte[0];
			}
			if (command[7] == MelsecMcDataType.ZR.DataCode)
			{
				zrBuffer.SetBytes(SoftBasic.ArrayRemoveBegin(command, 10), num * 2);
				return new byte[0];
			}
			throw new Exception(StringResources.Language.NotSupportedDataType);
		}

		private byte[] WriteAsciiByMessage(byte[] command)
		{
			ushort count = Convert.ToUInt16(Encoding.ASCII.GetString(command, 16, 4), 16);
			string @string = Encoding.ASCII.GetString(command, 8, 2);
			int num = 0;
			num = ((!(@string == MelsecMcDataType.X.AsciiCode) && !(@string == MelsecMcDataType.Y.AsciiCode) && !(@string == MelsecMcDataType.W.AsciiCode) && !(@string == MelsecMcDataType.B.AsciiCode) && !(@string == MelsecMcDataType.L.AsciiCode)) ? Convert.ToInt32(Encoding.ASCII.GetString(command, 10, 6)) : Convert.ToInt32(Encoding.ASCII.GetString(command, 10, 6), 16));
			if (command[7] == 49)
			{
				byte[] source = (from m in command.RemoveBegin(20)
					select (byte)((m == 49) ? 1 : 0)).ToArray();
				if (@string == MelsecMcDataType.M.AsciiCode)
				{
					mBuffer.SetBytes(source.Take(count).ToArray(), num);
				}
				else if (@string == MelsecMcDataType.X.AsciiCode)
				{
					xBuffer.SetBytes(source.Take(count).ToArray(), num);
				}
				else if (@string == MelsecMcDataType.Y.AsciiCode)
				{
					yBuffer.SetBytes(source.Take(count).ToArray(), num);
				}
				else if (@string == MelsecMcDataType.B.AsciiCode)
				{
					bBuffer.SetBytes(source.Take(count).ToArray(), num);
				}
				else if (@string == MelsecMcDataType.L.AsciiCode)
				{
					lBuffer.SetBytes(source.Take(count).ToArray(), num);
				}
				else if (@string == MelsecMcDataType.S.AsciiCode)
				{
					sBuffer.SetBytes(source.Take(count).ToArray(), num);
				}
				else
				{
					if (!(@string == MelsecMcDataType.F.AsciiCode))
					{
						throw new Exception(StringResources.Language.NotSupportedDataType);
					}
					fBuffer.SetBytes(source.Take(count).ToArray(), num);
				}
				return new byte[0];
			}
			if (@string == MelsecMcDataType.M.AsciiCode)
			{
				byte[] data = (from m in SoftBasic.ByteToBoolArray(MelsecHelper.TransAsciiByteArrayToByteArray(command.RemoveBegin(20)))
					select (byte)(m ? 1 : 0)).ToArray();
				mBuffer.SetBytes(data, num);
				return new byte[0];
			}
			if (@string == MelsecMcDataType.X.AsciiCode)
			{
				byte[] data2 = (from m in SoftBasic.ByteToBoolArray(MelsecHelper.TransAsciiByteArrayToByteArray(command.RemoveBegin(20)))
					select (byte)(m ? 1 : 0)).ToArray();
				xBuffer.SetBytes(data2, num);
				return new byte[0];
			}
			if (@string == MelsecMcDataType.Y.AsciiCode)
			{
				byte[] data3 = (from m in SoftBasic.ByteToBoolArray(MelsecHelper.TransAsciiByteArrayToByteArray(command.RemoveBegin(20)))
					select (byte)(m ? 1 : 0)).ToArray();
				yBuffer.SetBytes(data3, num);
				return new byte[0];
			}
			if (@string == MelsecMcDataType.B.AsciiCode)
			{
				byte[] data4 = (from m in SoftBasic.ByteToBoolArray(MelsecHelper.TransAsciiByteArrayToByteArray(command.RemoveBegin(20)))
					select (byte)(m ? 1 : 0)).ToArray();
				bBuffer.SetBytes(data4, num);
				return new byte[0];
			}
			if (@string == MelsecMcDataType.L.AsciiCode)
			{
				byte[] data5 = (from m in SoftBasic.ByteToBoolArray(MelsecHelper.TransAsciiByteArrayToByteArray(command.RemoveBegin(20)))
					select (byte)(m ? 1 : 0)).ToArray();
				lBuffer.SetBytes(data5, num);
				return new byte[0];
			}
			if (@string == MelsecMcDataType.S.AsciiCode)
			{
				byte[] data6 = (from m in SoftBasic.ByteToBoolArray(MelsecHelper.TransAsciiByteArrayToByteArray(command.RemoveBegin(20)))
					select (byte)(m ? 1 : 0)).ToArray();
				sBuffer.SetBytes(data6, num);
				return new byte[0];
			}
			if (@string == MelsecMcDataType.F.AsciiCode)
			{
				byte[] data7 = (from m in SoftBasic.ByteToBoolArray(MelsecHelper.TransAsciiByteArrayToByteArray(command.RemoveBegin(20)))
					select (byte)(m ? 1 : 0)).ToArray();
				fBuffer.SetBytes(data7, num);
				return new byte[0];
			}
			if (@string == MelsecMcDataType.D.AsciiCode)
			{
				dBuffer.SetBytes(MelsecHelper.TransAsciiByteArrayToByteArray(command.RemoveBegin(20)), num * 2);
				return new byte[0];
			}
			if (@string == MelsecMcDataType.W.AsciiCode)
			{
				wBuffer.SetBytes(MelsecHelper.TransAsciiByteArrayToByteArray(command.RemoveBegin(20)), num * 2);
				return new byte[0];
			}
			if (@string == MelsecMcDataType.R.AsciiCode)
			{
				rBuffer.SetBytes(MelsecHelper.TransAsciiByteArrayToByteArray(command.RemoveBegin(20)), num * 2);
				return new byte[0];
			}
			if (@string == MelsecMcDataType.ZR.AsciiCode)
			{
				zrBuffer.SetBytes(MelsecHelper.TransAsciiByteArrayToByteArray(command.RemoveBegin(20)), num * 2);
				return new byte[0];
			}
			throw new Exception(StringResources.Language.NotSupportedDataType);
		}

		protected override void LoadFromBytes(byte[] content)
		{
			if (content.Length < 458752)
			{
				throw new Exception("File is not correct");
			}
			mBuffer.SetBytes(content, 0, 0, 65536);
			xBuffer.SetBytes(content, 65536, 0, 65536);
			yBuffer.SetBytes(content, 131072, 0, 65536);
			dBuffer.SetBytes(content, 196608, 0, 131072);
			wBuffer.SetBytes(content, 327680, 0, 131072);
			if (content.Length >= 12)
			{
				bBuffer.SetBytes(content, 458752, 0, 65536);
				rBuffer.SetBytes(content, 524288, 0, 131072);
				zrBuffer.SetBytes(content, 655360, 0, 131072);
			}
			if (content.Length >= 15)
			{
				dBuffer.SetBytes(content, 786432, 131072, 131072);
				lBuffer.SetBytes(content, 917504, 0, 65536);
			}
		}

		[SyMqttApi]
		protected override byte[] SaveToBytes()
		{
			byte[] array = new byte[983040];
			Array.Copy(mBuffer.GetBytes(), 0, array, 0, 65536);
			Array.Copy(xBuffer.GetBytes(), 0, array, 65536, 65536);
			Array.Copy(yBuffer.GetBytes(), 0, array, 131072, 65536);
			Array.Copy(dBuffer.GetBytes(), 0, array, 196608, 131072);
			Array.Copy(wBuffer.GetBytes(), 0, array, 327680, 131072);
			Array.Copy(bBuffer.GetBytes(), 0, array, 458752, 65536);
			Array.Copy(rBuffer.GetBytes(), 0, array, 524288, 131072);
			Array.Copy(zrBuffer.GetBytes(), 0, array, 655360, 131072);
			Array.Copy(dBuffer.GetBytes(), 131072, array, 786432, 131072);
			Array.Copy(lBuffer.GetBytes(), 0, array, 917504, 65536);
			return array;
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				xBuffer?.Dispose();
				yBuffer?.Dispose();
				mBuffer?.Dispose();
				dBuffer?.Dispose();
				wBuffer?.Dispose();
			}
			base.Dispose(disposing);
		}

		public override string ToString()
		{
			return $"MelsecMcServer[{base.Port}]";
		}
	}
}
