using System.Threading.Tasks;

namespace Sy.Communication.Core.Net
{
	internal class StateObjectAsync<T> : StateObject
	{
		public TaskCompletionSource<T> Tcs { get; set; }

		public StateObjectAsync()
		{
		}

		public StateObjectAsync(int length)
			: base(length)
		{
		}
	}
}
