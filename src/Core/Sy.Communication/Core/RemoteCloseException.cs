using System;

namespace Sy.Communication.Core
{
	public class RemoteCloseException : Exception
	{
		public RemoteCloseException()
			: base("Remote Closed Exception")
		{
		}
	}
}
