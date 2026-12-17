using System;

namespace Sy.Communication.Reflection
{
	[AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
	public class SyRedisListAttribute : Attribute
	{
		public string ListKey { get; set; }

		public long StartIndex { get; set; }

		public long EndIndex { get; set; } = -1L;

		public SyRedisListAttribute(string listKey)
		{
			ListKey = listKey;
		}

		public SyRedisListAttribute(string listKey, long startIndex)
		{
			ListKey = listKey;
			StartIndex = startIndex;
		}

		public SyRedisListAttribute(string listKey, long startIndex, long endIndex)
		{
			ListKey = listKey;
			StartIndex = startIndex;
			EndIndex = endIndex;
		}
	}
}
