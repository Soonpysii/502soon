using System;
using Sy.Communication.Core;

namespace Sy.Communication.ModBus
{
	public interface IModbus : IReadWriteDevice, IReadWriteNet
	{
		bool AddressStartWithZero { get; set; }

		byte Station { get; set; }

		DataFormat DataFormat { get; set; }

		bool IsStringReverse { get; set; }

		int BroadcastStation { get; set; }

		bool EnableWriteMaskCode { get; set; }

		OperateResult<string> TranslateToModbusAddress(string address, byte modbusCode);

		void RegisteredAddressMapping(Func<string, byte, OperateResult<string>> mapping);

		OperateResult<byte[]> ReadWrite(string readAddress, ushort length, string writeAddress, byte[] value);
	}
}
