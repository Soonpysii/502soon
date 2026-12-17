namespace Sy.Communication.Core.Net
{
	public interface IReadWriteDeviceStation : IReadWriteDevice, IReadWriteNet
	{
		byte Station { get; set; }
	}
}
