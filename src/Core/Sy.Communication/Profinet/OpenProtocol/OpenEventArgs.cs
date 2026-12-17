using System;

namespace Sy.Communication.Profinet.OpenProtocol
{
	public class OpenEventArgs : EventArgs
	{
		public string Content { get; set; }

		public OpenEventArgs()
		{
		}

		public OpenEventArgs(string content)
		{
			Content = content;
		}
	}
}
