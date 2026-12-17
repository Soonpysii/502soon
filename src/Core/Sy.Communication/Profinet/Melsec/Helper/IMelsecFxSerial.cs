using System.Threading.Tasks;
using Sy.Communication.Core;

namespace Sy.Communication.Profinet.Melsec.Helper
{
	public interface IMelsecFxSerial : IReadWriteNet
	{
		OperateResult ActivePlc();

		Task<OperateResult> ActivePlcAsync();
	}
}
