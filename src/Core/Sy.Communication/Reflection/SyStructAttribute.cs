using System;

namespace Sy.Communication.Reflection
{
	public class SyStructAttribute : Attribute
	{
		public int Index { get; set; }

		public int Length { get; set; }

		public string Encoding { get; set; }

		public SyStructAttribute(int index)
		{
			Index = index;
		}

		public SyStructAttribute(int index, int length)
			: this(index)
		{
			Length = length;
		}

		public SyStructAttribute(int index, int length, string encoding)
			: this(index, length)
		{
			Encoding = encoding;
		}
	}
}
