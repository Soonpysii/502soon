using Sy.Communication.Core;

namespace Sy.Communication.Profinet.Delta
{
	public interface IDelta : IReadWriteDevice, IReadWriteNet
	{
		DeltaSeries Series { get; set; }
	}
}
