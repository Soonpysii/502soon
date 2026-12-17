using System;
using System.Threading.Tasks;
using Sy.Communication.Core.Address;
using Sy.Communication.Profinet.Melsec;
using Sy.Communication.Profinet.Melsec.Helper;

namespace Sy.Communication.Profinet.Keyence
{
	public class KeyenceMcNet : MelsecMcNet
	{
		public KeyenceMcNet()
		{
		}

		public KeyenceMcNet(string ipAddress, int port)
			: base(ipAddress, port)
		{
		}

		public override OperateResult<McAddressData> McAnalysisAddress(string address, ushort length, bool isBit)
		{
			return McAddressData.ParseKeyenceFrom(address, length, isBit);
		}

		internal static bool CheckKeyenceBoolAddress(string address)
		{
			if (address.StartsWith("MR", StringComparison.OrdinalIgnoreCase) || address.StartsWith("CR", StringComparison.OrdinalIgnoreCase) || address.StartsWith("LR", StringComparison.OrdinalIgnoreCase) || address.StartsWith("R", StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
			return false;
		}

		public override OperateResult<bool[]> ReadBool(string address, ushort length)
		{
			if (CheckKeyenceBoolAddress(address))
			{
				return McHelper.ReadBool(this, address, length, supportWordAdd: false);
			}
			return base.ReadBool(address, length);
		}

		public override OperateResult Write(string address, bool[] values)
		{
			if (CheckKeyenceBoolAddress(address))
			{
				return McHelper.Write(this, address, values, supportWordAdd: false);
			}
			return base.Write(address, values);
		}

		public override async Task<OperateResult<bool[]>> ReadBoolAsync(string address, ushort length)
		{
			if (CheckKeyenceBoolAddress(address))
			{
				return await McHelper.ReadBoolAsync(this, address, length, supportWordAdd: false).ConfigureAwait(continueOnCapturedContext: false);
			}
			return await base.ReadBoolAsync(address, length).ConfigureAwait(continueOnCapturedContext: false);
		}

		public override async Task<OperateResult> WriteAsync(string address, bool[] values)
		{
			if (CheckKeyenceBoolAddress(address))
			{
				return await McHelper.WriteAsync(this, address, values, supportWordAdd: false).ConfigureAwait(continueOnCapturedContext: false);
			}
			return await base.WriteAsync(address, values).ConfigureAwait(continueOnCapturedContext: false);
		}

		public override string ToString()
		{
			return $"KeyenceMcNet[{IpAddress}:{Port}]";
		}
	}
}
