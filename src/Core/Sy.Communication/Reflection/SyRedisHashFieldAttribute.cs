using System;

namespace Sy.Communication.Reflection
{
	[AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
	public class SyRedisHashFieldAttribute : Attribute
	{
		public string HaskKey { get; set; }

		public string Field { get; set; }

		public SyRedisHashFieldAttribute(string hashKey, string filed)
		{
			HaskKey = hashKey;
			Field = filed;
		}
	}
}
