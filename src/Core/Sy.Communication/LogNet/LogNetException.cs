using System;

namespace Sy.Communication.LogNet
{
	public class LogNetException : Exception
	{
		public LogNetException(Exception innerException)
			: base(innerException.Message, innerException)
		{
		}
	}
}
