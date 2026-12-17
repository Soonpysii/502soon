using Sy.Communication.Core;

namespace Sy.Communication.Profinet.YASKAWA.Helper
{
	public interface IMemobus : IReadWriteDevice, IReadWriteNet
	{
		byte CpuTo { get; set; }

		byte CpuFrom { get; set; }
	}
}
