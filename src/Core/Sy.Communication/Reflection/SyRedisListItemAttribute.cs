using System;

namespace Sy.Communication.Reflection
{
	[AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
	public class SyRedisListItemAttribute : Attribute
	{
		public string ListKey { get; set; }

		public long Index { get; set; }

		public SyRedisListItemAttribute(string listKey, long index)
		{
			ListKey = listKey;
			Index = index;
		}
	}
}
