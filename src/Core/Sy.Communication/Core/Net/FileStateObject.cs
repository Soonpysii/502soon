using System.IO;

namespace Sy.Communication.Core.Net
{
	internal class FileStateObject : StateOneBase
	{
		public Stream Stream { get; set; }
	}
}
