using System.Reflection;

namespace Sy.Communication.Reflection
{
	public class SyAddressProperty
	{
		public SyDeviceAddressAttribute DeviceAddressAttribute { get; set; }

		public PropertyInfo PropertyInfo { get; set; }

		public int ByteOffset { get; set; }

		public int ByteLength { get; set; }

		public byte[] Buffer { get; set; }
	}
}
