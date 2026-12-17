using System;

namespace Sy.Communication.BasicFramework
{
	[Serializable]
	public abstract class ExceptionArgs
	{
		public virtual string Message => string.Empty;
	}
}
