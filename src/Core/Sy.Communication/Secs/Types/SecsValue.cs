using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Sy.Communication.Secs.Helper;

namespace Sy.Communication.Secs.Types
{
	public class SecsValue
	{
		private object obj = null;

		private int length = 1;

		public SecsItemType ItemType { get; set; }

		public int Length => length;

		public object Value
		{
			get
			{
				return obj;
			}
			set
			{
				if (ItemType == SecsItemType.None && value != null)
				{
					throw new ArgumentException("Must set ItemType before set value.", "value");
				}
				obj = value;
				length = GetValueLength(this);
			}
		}

		public SecsValue()
		{
			ItemType = SecsItemType.None;
		}

		public SecsValue(string value)
			: this(SecsItemType.ASCII, value)
		{
		}

		public SecsValue(string[] value)
		{
			ItemType = SecsItemType.List;
			List<SecsValue> list = new List<SecsValue>();
			if (value == null)
			{
				value = new string[0];
			}
			string[] array = value;
			foreach (string value2 in array)
			{
				list.Add(new SecsValue(value2));
			}
			Value = list.ToArray();
		}

		public SecsValue(sbyte value)
			: this(SecsItemType.SByte, value)
		{
		}

		public SecsValue(sbyte[] value)
			: this(SecsItemType.SByte, value)
		{
		}

		public SecsValue(byte value)
			: this(SecsItemType.Byte, value)
		{
		}

		public SecsValue(short value)
			: this(SecsItemType.Int16, value)
		{
		}

		public SecsValue(short[] value)
			: this(SecsItemType.Int16, value)
		{
		}

		public SecsValue(ushort value)
			: this(SecsItemType.UInt16, value)
		{
		}

		public SecsValue(ushort[] value)
			: this(SecsItemType.UInt16, value)
		{
		}

		public SecsValue(int value)
			: this(SecsItemType.Int32, value)
		{
		}

		public SecsValue(int[] value)
			: this(SecsItemType.Int32, value)
		{
		}

		public SecsValue(uint value)
			: this(SecsItemType.UInt32, value)
		{
		}

		public SecsValue(uint[] value)
			: this(SecsItemType.UInt32, value)
		{
		}

		public SecsValue(long value)
			: this(SecsItemType.Int64, value)
		{
		}

		public SecsValue(long[] value)
			: this(SecsItemType.Int64, value)
		{
		}

		public SecsValue(ulong value)
			: this(SecsItemType.UInt64, value)
		{
		}

		public SecsValue(ulong[] value)
			: this(SecsItemType.UInt64, value)
		{
		}

		public SecsValue(float value)
			: this(SecsItemType.Single, value)
		{
		}

		public SecsValue(float[] value)
			: this(SecsItemType.Single, value)
		{
		}

		public SecsValue(double value)
			: this(SecsItemType.Double, value)
		{
		}

		public SecsValue(double[] value)
			: this(SecsItemType.Double, value)
		{
		}

		public SecsValue(byte[] value)
		{
			ItemType = SecsItemType.Binary;
			Value = value;
		}

		public SecsValue(bool value)
			: this(SecsItemType.Bool, value)
		{
		}

		public SecsValue(bool[] value)
			: this(SecsItemType.Bool, value)
		{
		}

		public SecsValue(IEnumerable<object> value)
		{
			ItemType = SecsItemType.List;
			List<SecsValue> list = new List<SecsValue>();
			if (value == null)
			{
				value = new object[0];
			}
			foreach (object item in value)
			{
				Type type = item.GetType();
				if (type == typeof(SecsValue))
				{
					list.Add((SecsValue)item);
				}
				if (type == typeof(bool))
				{
					list.Add(new SecsValue((bool)item));
				}
				if (type == typeof(bool[]))
				{
					list.Add(new SecsValue((bool[])item));
				}
				if (type == typeof(sbyte))
				{
					list.Add(new SecsValue((sbyte)item));
				}
				if (type == typeof(sbyte[]))
				{
					list.Add(new SecsValue((sbyte[])item));
				}
				if (type == typeof(byte))
				{
					list.Add(new SecsValue((byte)item));
				}
				if (type == typeof(short))
				{
					list.Add(new SecsValue((short)item));
				}
				if (type == typeof(short[]))
				{
					list.Add(new SecsValue((short[])item));
				}
				if (type == typeof(ushort))
				{
					list.Add(new SecsValue((ushort)item));
				}
				if (type == typeof(ushort[]))
				{
					list.Add(new SecsValue((ushort[])item));
				}
				if (type == typeof(int))
				{
					list.Add(new SecsValue((int)item));
				}
				if (type == typeof(int[]))
				{
					list.Add(new SecsValue((int[])item));
				}
				if (type == typeof(uint))
				{
					list.Add(new SecsValue((uint)item));
				}
				if (type == typeof(uint[]))
				{
					list.Add(new SecsValue((uint[])item));
				}
				if (type == typeof(long))
				{
					list.Add(new SecsValue((long)item));
				}
				if (type == typeof(long[]))
				{
					list.Add(new SecsValue((long[])item));
				}
				if (type == typeof(ulong))
				{
					list.Add(new SecsValue((ulong)item));
				}
				if (type == typeof(ulong[]))
				{
					list.Add(new SecsValue((ulong[])item));
				}
				if (type == typeof(float))
				{
					list.Add(new SecsValue((float)item));
				}
				if (type == typeof(float[]))
				{
					list.Add(new SecsValue((float[])item));
				}
				if (type == typeof(double))
				{
					list.Add(new SecsValue((double)item));
				}
				if (type == typeof(double[]))
				{
					list.Add(new SecsValue((double[])item));
				}
				if (type == typeof(string))
				{
					list.Add(new SecsValue((string)item));
				}
				if (type == typeof(string[]))
				{
					list.Add(new SecsValue((string[])item));
				}
				if (type == typeof(byte[]))
				{
					list.Add(new SecsValue((byte[])item));
				}
				if (type == typeof(object[]))
				{
					list.Add(new SecsValue((object[])item));
				}
				if (type == typeof(List<object>))
				{
					list.Add(new SecsValue((List<object>)item));
				}
			}
			Value = list.ToArray();
		}

		public SecsValue(SecsItemType type, object value)
		{
			ItemType = type;
			Value = value;
		}

		public SecsValue(SecsItemType type, object value, int length)
		{
			ItemType = type;
			Value = value;
			this.length = length;
		}

		public SecsValue(XElement element)
		{
			if (element.Name == "List")
			{
				ItemType = SecsItemType.List;
				List<SecsValue> list = new List<SecsValue>();
				foreach (XElement item in element.Elements())
				{
					SecsValue secsValue = new SecsValue(item);
					if (secsValue != null)
					{
						list.Add(secsValue);
					}
				}
				Value = list.ToArray();
			}
			else if (element.Name == "SByte")
			{
				ItemType = SecsItemType.SByte;
				Value = GetObjectValue(element, sbyte.Parse);
			}
			else if (element.Name == "Byte")
			{
				ItemType = SecsItemType.Byte;
				Value = GetObjectValue(element, byte.Parse);
			}
			else if (element.Name == "Int16")
			{
				ItemType = SecsItemType.Int16;
				Value = GetObjectValue(element, short.Parse);
			}
			else if (element.Name == "UInt16")
			{
				ItemType = SecsItemType.UInt16;
				Value = GetObjectValue(element, ushort.Parse);
			}
			else if (element.Name == "Int32")
			{
				ItemType = SecsItemType.Int32;
				Value = GetObjectValue(element, int.Parse);
			}
			else if (element.Name == "UInt32")
			{
				ItemType = SecsItemType.UInt32;
				Value = GetObjectValue(element, uint.Parse);
			}
			else if (element.Name == "Int64")
			{
				ItemType = SecsItemType.Int64;
				Value = GetObjectValue(element, long.Parse);
			}
			else if (element.Name == "UInt64")
			{
				ItemType = SecsItemType.UInt64;
				Value = GetObjectValue(element, ulong.Parse);
			}
			else if (element.Name == "Single")
			{
				ItemType = SecsItemType.Single;
				Value = GetObjectValue(element, float.Parse);
			}
			else if (element.Name == "Double")
			{
				ItemType = SecsItemType.Double;
				Value = GetObjectValue(element, double.Parse);
			}
			else if (element.Name == "Bool")
			{
				ItemType = SecsItemType.Bool;
				Value = GetObjectValue(element, bool.Parse);
			}
			else if (element.Name == "ASCII")
			{
				ItemType = SecsItemType.ASCII;
				Value = GetAttribute(element, "Value", null, (string m) => m);
			}
			else if (element.Name == "Binary")
			{
				ItemType = SecsItemType.Binary;
				Value = GetAttribute(element, "Value", new byte[0], (string m) => m.ToHexBytes());
			}
			else if (element.Name == "JIS8")
			{
				ItemType = SecsItemType.JIS8;
				Value = GetAttribute(element, "Value", new byte[0], (string m) => m.ToHexBytes());
			}
			else
			{
				if (!(element.Name == "None"))
				{
					throw new ArgumentException("element");
				}
				ItemType = SecsItemType.None;
				Value = GetAttribute(element, "Value", null, (string m) => m);
			}
		}

		public XElement ToXElement()
		{
			if (ItemType == SecsItemType.List)
			{
				XElement xElement = new XElement("List");
				IEnumerable<SecsValue> enumerable = Value as IEnumerable<SecsValue>;
				if (enumerable != null)
				{
					xElement.SetAttributeValue("Length", enumerable.Count());
					foreach (SecsValue item in enumerable)
					{
						xElement.Add(item.ToXElement());
					}
				}
				else
				{
					xElement.SetAttributeValue("Length", 0);
				}
				return xElement;
			}
			XElement xElement2 = new XElement(ItemType.ToString());
			xElement2.SetAttributeValue("Length", Length);
			if (ItemType == SecsItemType.Binary || ItemType == SecsItemType.JIS8)
			{
				xElement2.SetAttributeValue("Value", (Value as byte[]).ToHexString());
			}
			else if (ItemType == SecsItemType.ASCII)
			{
				xElement2.SetAttributeValue("Value", Value);
			}
			else if (ItemType != SecsItemType.None)
			{
				Array array = Value as Array;
				if (array != null)
				{
					StringBuilder stringBuilder = new StringBuilder("[");
					for (int i = 0; i < array.Length; i++)
					{
						stringBuilder.Append(array.GetValue(i).ToString());
						if (i != array.Length - 1)
						{
							stringBuilder.Append(",");
						}
					}
					stringBuilder.Append("]");
					xElement2.SetAttributeValue("Value", stringBuilder.ToString());
				}
				else
				{
					xElement2.SetAttributeValue("Value", Value);
				}
			}
			return xElement2;
		}

		public byte[] ToSourceBytes()
		{
			return ToSourceBytes(Encoding.Default);
		}

		public byte[] ToSourceBytes(Encoding encoding)
		{
			if (ItemType == SecsItemType.None)
			{
				return new byte[0];
			}
			List<byte> list = new List<byte>();
			if (ItemType == SecsItemType.List)
			{
				Secs2.AddCodeAndValueSource(list, this, encoding);
				SecsValue[] array = Value as SecsValue[];
				if (array != null)
				{
					SecsValue[] array2 = array;
					foreach (SecsValue secsValue in array2)
					{
						list.AddRange(secsValue.ToSourceBytes(encoding));
					}
				}
			}
			else
			{
				Secs2.AddCodeAndValueSource(list, this, encoding);
			}
			return list.ToArray();
		}

		private static string getSourceCode(SecsValue secsValue)
		{
			if (secsValue.ItemType == SecsItemType.List)
			{
				StringBuilder stringBuilder = new StringBuilder("new object[]{ ");
				IEnumerable<SecsValue> enumerable = secsValue.Value as IEnumerable<SecsValue>;
				if (enumerable != null)
				{
					foreach (SecsValue item in enumerable)
					{
						stringBuilder.Append(getSourceCode(item));
						stringBuilder.Append(",");
					}
				}
				if (stringBuilder[stringBuilder.Length - 1] == ',')
				{
					stringBuilder.Remove(stringBuilder.Length - 1, 1);
				}
				stringBuilder.Append(" }");
				return stringBuilder.ToString();
			}
			if (secsValue.ItemType == SecsItemType.Binary || secsValue.ItemType == SecsItemType.JIS8)
			{
				return "\"" + (secsValue.Value as byte[]).ToHexString() + "\".ToHexBytes( )";
			}
			if (secsValue.ItemType == SecsItemType.ASCII)
			{
				return $"\"{secsValue.Value}\"";
			}
			if (secsValue.ItemType == SecsItemType.Int16)
			{
				Array array = secsValue.Value as Array;
				if (array != null)
				{
					return "new short[]{ " + getArrayString(array) + " }";
				}
				return $"(short){secsValue.Value}";
			}
			if (secsValue.ItemType == SecsItemType.Bool)
			{
				Array array2 = secsValue.Value as Array;
				if (array2 != null)
				{
					return "new bool[]{ " + getArrayString(array2) + " }";
				}
				return secsValue.Value.ToString().ToLower() ?? "";
			}
			if (secsValue.ItemType == SecsItemType.UInt16)
			{
				Array array3 = secsValue.Value as Array;
				if (array3 != null)
				{
					return "new ushort[]{ " + getArrayString(array3) + " }";
				}
				return $"(ushort){secsValue.Value}";
			}
			if (secsValue.ItemType == SecsItemType.Int32)
			{
				Array array4 = secsValue.Value as Array;
				if (array4 != null)
				{
					return "new int[]{ " + getArrayString(array4) + " }";
				}
				return $"{secsValue.Value}";
			}
			if (secsValue.ItemType == SecsItemType.UInt32)
			{
				Array array5 = secsValue.Value as Array;
				if (array5 != null)
				{
					return "new uint[]{ " + getArrayString(array5) + " }";
				}
				return $"(uint){secsValue.Value}";
			}
			if (secsValue.ItemType == SecsItemType.Int64)
			{
				Array array6 = secsValue.Value as Array;
				if (array6 != null)
				{
					return "new long[]{ " + getArrayString(array6) + " }";
				}
				return $"{secsValue.Value}L";
			}
			if (secsValue.ItemType == SecsItemType.UInt64)
			{
				Array array7 = secsValue.Value as Array;
				if (array7 != null)
				{
					return "new ulong[]{ " + getArrayString(array7) + " }";
				}
				return $"{secsValue.Value}UL";
			}
			if (secsValue.ItemType == SecsItemType.Single)
			{
				Array array8 = secsValue.Value as Array;
				if (array8 != null)
				{
					return "new float[]{ " + getArrayString(array8, "f") + " }";
				}
				return $"{secsValue.Value}f";
			}
			if (secsValue.ItemType == SecsItemType.Double)
			{
				Array array9 = secsValue.Value as Array;
				if (array9 != null)
				{
					return "new double[]{ " + getArrayString(array9, "d") + " }";
				}
				return $"{secsValue.Value}d";
			}
			if (secsValue.ItemType == SecsItemType.Byte)
			{
				Array array10 = secsValue.Value as Array;
				if (array10 != null)
				{
					return "new byte[]{ " + getArrayString(array10) + " }";
				}
				return $"(byte){secsValue.Value}";
			}
			if (secsValue.ItemType == SecsItemType.SByte)
			{
				Array array11 = secsValue.Value as Array;
				if (array11 != null)
				{
					return "new sbyte[]{ " + getArrayString(array11) + " }";
				}
				return $"(sbyte){secsValue.Value}";
			}
			Array array12 = secsValue.Value as Array;
			if (array12 != null)
			{
				return "Unkonw data";
			}
			return secsValue.Value.ToString();
		}

		private static string getArrayString(Array array, string tail = "")
		{
			StringBuilder stringBuilder = new StringBuilder("");
			for (int i = 0; i < array.Length; i++)
			{
				stringBuilder.Append(array.GetValue(i).ToString());
				if (!string.IsNullOrEmpty(tail))
				{
					stringBuilder.Append(tail);
				}
				if (i != array.Length - 1)
				{
					stringBuilder.Append(",");
				}
			}
			return stringBuilder.ToString();
		}

		public string ToSourceCode()
		{
			if (ItemType == SecsItemType.None)
			{
				return "SecsValue.EmptySecsValue( )";
			}
			StringBuilder stringBuilder = new StringBuilder("new SecsValue( ");
			stringBuilder.Append(getSourceCode(this));
			stringBuilder.Append(")");
			return stringBuilder.ToString();
		}

		public override string ToString()
		{
			return ToXElement().ToString();
		}

		public VariableName[] ToVaruableNames()
		{
			TypeHelper.TypeListCheck(this);
			List<VariableName> list = new List<VariableName>();
			SecsValue[] array = Value as SecsValue[];
			if (array != null)
			{
				SecsValue[] array2 = array;
				foreach (SecsValue secsValue in array2)
				{
					TypeHelper.TypeListCheck(secsValue);
					list.Add(secsValue);
				}
			}
			return list.ToArray();
		}

		public static SecsValue CreateListSecsValue(params object[] objs)
		{
			return new SecsValue(objs);
		}

		public static SecsValue ParseFromSource(byte[] source, Encoding encoding)
		{
			return Secs2.ExtraToSecsItemValue(source, encoding);
		}

		public static SecsValue EmptyListValue()
		{
			return new SecsValue(SecsItemType.List, null);
		}

		public static SecsValue EmptySecsValue()
		{
			return new SecsValue(SecsItemType.None, null);
		}

		public static int GetValueLength(SecsValue secsValue)
		{
			if (secsValue.ItemType == SecsItemType.None)
			{
				return 0;
			}
			if (secsValue.ItemType == SecsItemType.List)
			{
				return (secsValue.Value as IEnumerable<SecsValue>)?.Count() ?? 0;
			}
			if (secsValue.Value == null)
			{
				return 0;
			}
			if (secsValue.ItemType == SecsItemType.SByte)
			{
				return (secsValue.Value.GetType() == typeof(sbyte)) ? 1 : (secsValue.Value as Array).Length;
			}
			if (secsValue.ItemType == SecsItemType.Byte)
			{
				return (secsValue.Value.GetType() == typeof(byte)) ? 1 : (secsValue.Value as Array).Length;
			}
			if (secsValue.ItemType == SecsItemType.Int16)
			{
				return (secsValue.Value.GetType() == typeof(short)) ? 1 : (secsValue.Value as Array).Length;
			}
			if (secsValue.ItemType == SecsItemType.UInt16)
			{
				return (secsValue.Value.GetType() == typeof(ushort)) ? 1 : (secsValue.Value as Array).Length;
			}
			if (secsValue.ItemType == SecsItemType.Int32)
			{
				return (secsValue.Value.GetType() == typeof(int)) ? 1 : (secsValue.Value as Array).Length;
			}
			if (secsValue.ItemType == SecsItemType.UInt32)
			{
				return (secsValue.Value.GetType() == typeof(uint)) ? 1 : (secsValue.Value as Array).Length;
			}
			if (secsValue.ItemType == SecsItemType.Int64)
			{
				return (secsValue.Value.GetType() == typeof(long)) ? 1 : (secsValue.Value as Array).Length;
			}
			if (secsValue.ItemType == SecsItemType.UInt64)
			{
				return (secsValue.Value.GetType() == typeof(ulong)) ? 1 : (secsValue.Value as Array).Length;
			}
			if (secsValue.ItemType == SecsItemType.Single)
			{
				return (secsValue.Value.GetType() == typeof(float)) ? 1 : (secsValue.Value as Array).Length;
			}
			if (secsValue.ItemType == SecsItemType.Double)
			{
				return (secsValue.Value.GetType() == typeof(double)) ? 1 : (secsValue.Value as Array).Length;
			}
			if (secsValue.ItemType == SecsItemType.Bool)
			{
				return (secsValue.Value.GetType() == typeof(bool)) ? 1 : (secsValue.Value as Array).Length;
			}
			if (secsValue.ItemType == SecsItemType.Binary)
			{
				return (secsValue.Value as byte[]).Length;
			}
			if (secsValue.ItemType == SecsItemType.JIS8)
			{
				return (secsValue.Value as byte[]).Length;
			}
			if (secsValue.ItemType == SecsItemType.ASCII)
			{
				return secsValue.Value.ToString().Length;
			}
			return 0;
		}

		private static object GetObjectValue<T>(XElement element, Func<string, T> trans)
		{
			string attribute = GetAttribute(element, "Value", "", (string m) => m);
			if (!attribute.Contains(","))
			{
				return trans(attribute);
			}
			return attribute.ToStringArray(trans);
		}

		private static T GetAttribute<T>(XElement element, string name, T defaultValue, Func<string, T> trans)
		{
			XAttribute xAttribute = element.Attribute(name);
			if (xAttribute == null)
			{
				return defaultValue;
			}
			return trans(xAttribute.Value);
		}
	}
}
