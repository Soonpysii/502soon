using System;

namespace Sy.Communication.Reflection
{
	[AttributeUsage(AttributeTargets.Method | AttributeTargets.Property, AllowMultiple = false)]
	public class SyMqttApiAttribute : Attribute
	{
		public string ApiTopic { get; set; }

		public string Description { get; set; }

		public bool PropertyUnfold { get; set; } = false;

		public string HttpMethod { get; set; } = "POST";

		public SyMqttApiAttribute(string description)
		{
			Description = description;
		}

		public SyMqttApiAttribute(string apiTopic, string description)
		{
			ApiTopic = apiTopic;
			Description = description;
		}

		public SyMqttApiAttribute()
		{
		}
	}
}
