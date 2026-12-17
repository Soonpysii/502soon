using System;

namespace Sy.Communication.Reflection
{
	[AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
	public class SyRedisKeyAttribute : Attribute
	{
		public string KeyName { get; set; }

		public SyRedisKeyAttribute(string key)
		{
			KeyName = key;
		}
	}
}
