using System;

namespace Sy.Communication.Core
{
	public interface ICommunicationLock : IDisposable
	{
		OperateResult EnterLock(int timeout);

		void LeaveLock();
	}
}
