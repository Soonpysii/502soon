using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Sy.Communication.Core;
using Sy.Communication.Enthernet.Redis;
using Newtonsoft.Json.Linq;

namespace Sy.Communication.Reflection
{
	public class SyReflectionHelper
	{
		public static SyDeviceAddressAttribute GetSyDeviceAddressAttribute(Type deviceType, PropertyInfo property)
		{
			object[] customAttributes = property.GetCustomAttributes(typeof(SyDeviceAddressAttribute), inherit: false);
			if (customAttributes == null)
			{
				return null;
			}
			SyDeviceAddressAttribute syDeviceAddressAttribute = null;
			for (int i = 0; i < customAttributes.Length; i++)
			{
				SyDeviceAddressAttribute syDeviceAddressAttribute2 = (SyDeviceAddressAttribute)customAttributes[i];
				if (syDeviceAddressAttribute2.DeviceType != null && syDeviceAddressAttribute2.DeviceType == deviceType)
				{
					syDeviceAddressAttribute = syDeviceAddressAttribute2;
					break;
				}
			}
			if (syDeviceAddressAttribute == null)
			{
				for (int j = 0; j < customAttributes.Length; j++)
				{
					SyDeviceAddressAttribute syDeviceAddressAttribute3 = (SyDeviceAddressAttribute)customAttributes[j];
					if (syDeviceAddressAttribute3.DeviceType == null)
					{
						syDeviceAddressAttribute = syDeviceAddressAttribute3;
						break;
					}
				}
			}
			return syDeviceAddressAttribute;
		}

		public static SyDeviceAddressAttribute[] GetSyDeviceAddressAttributeArray(Type deviceType, PropertyInfo property)
		{
			object[] customAttributes = property.GetCustomAttributes(typeof(SyDeviceAddressAttribute), inherit: false);
			if (customAttributes == null)
			{
				return null;
			}
			List<SyDeviceAddressAttribute> list = new List<SyDeviceAddressAttribute>();
			for (int i = 0; i < customAttributes.Length; i++)
			{
				SyDeviceAddressAttribute syDeviceAddressAttribute = (SyDeviceAddressAttribute)customAttributes[i];
				if (syDeviceAddressAttribute.DeviceType != null && syDeviceAddressAttribute.DeviceType == deviceType)
				{
					list.Add(syDeviceAddressAttribute);
				}
			}
			if (list.Count == 0)
			{
				for (int j = 0; j < customAttributes.Length; j++)
				{
					SyDeviceAddressAttribute syDeviceAddressAttribute2 = (SyDeviceAddressAttribute)customAttributes[j];
					if (syDeviceAddressAttribute2.DeviceType == null)
					{
						list.Add(syDeviceAddressAttribute2);
					}
				}
			}
			return list.ToArray();
		}

		public static OperateResult<T> Read<T>(IReadWriteNet readWrite) where T : class, new()
		{
			Type typeFromHandle = typeof(T);
			object obj = typeFromHandle.Assembly.CreateInstance(typeFromHandle.FullName);
			PropertyInfo[] properties = typeFromHandle.GetProperties(BindingFlags.Instance | BindingFlags.Public);
			PropertyInfo[] array = properties;
			foreach (PropertyInfo propertyInfo in array)
			{
				Type propertyType = propertyInfo.PropertyType;
				if (propertyType == typeof(string[]))
				{
					SyDeviceAddressAttribute[] syDeviceAddressAttributeArray = GetSyDeviceAddressAttributeArray(readWrite.GetType(), propertyInfo);
					if (syDeviceAddressAttributeArray == null || syDeviceAddressAttributeArray.Length == 0)
					{
						continue;
					}
					string[] array2 = new string[syDeviceAddressAttributeArray.Length];
					for (int j = 0; j < syDeviceAddressAttributeArray.Length; j++)
					{
						OperateResult<string> operateResult = readWrite.ReadString(syDeviceAddressAttributeArray[j].Address, (ushort)((syDeviceAddressAttributeArray[j].Length < 0) ? 1u : ((uint)syDeviceAddressAttributeArray[j].Length)), syDeviceAddressAttributeArray[j].GetEncoding());
						if (!operateResult.IsSuccess)
						{
							return OperateResult.CreateFailedResult<T>(operateResult);
						}
						array2[j] = operateResult.Content;
					}
					propertyInfo.SetValue(obj, array2, null);
					continue;
				}
				SyDeviceAddressAttribute syDeviceAddressAttribute = GetSyDeviceAddressAttribute(readWrite.GetType(), propertyInfo);
				if (syDeviceAddressAttribute == null)
				{
					continue;
				}
				if (propertyType == typeof(byte))
				{
					MethodInfo method = readWrite.GetType().GetMethod("ReadByte", new Type[1] { typeof(string) });
					if (method == null)
					{
						return new OperateResult<T>(readWrite.GetType().Name + " not support read byte value. ");
					}
					OperateResult<byte> operateResult2 = (OperateResult<byte>)method.Invoke(readWrite, new object[1] { syDeviceAddressAttribute.Address });
					if (!operateResult2.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult2);
					}
					propertyInfo.SetValue(obj, operateResult2.Content, null);
				}
				else if (propertyType == typeof(short))
				{
					OperateResult<short> operateResult3 = readWrite.ReadInt16(syDeviceAddressAttribute.Address);
					if (!operateResult3.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult3);
					}
					propertyInfo.SetValue(obj, operateResult3.Content, null);
				}
				else if (propertyType == typeof(short[]))
				{
					OperateResult<short[]> operateResult4 = readWrite.ReadInt16(syDeviceAddressAttribute.Address, (ushort)((syDeviceAddressAttribute.Length < 0) ? 1u : ((uint)syDeviceAddressAttribute.Length)));
					if (!operateResult4.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult4);
					}
					propertyInfo.SetValue(obj, operateResult4.Content, null);
				}
				else if (propertyType == typeof(ushort))
				{
					OperateResult<ushort> operateResult5 = readWrite.ReadUInt16(syDeviceAddressAttribute.Address);
					if (!operateResult5.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult5);
					}
					propertyInfo.SetValue(obj, operateResult5.Content, null);
				}
				else if (propertyType == typeof(ushort[]))
				{
					OperateResult<ushort[]> operateResult6 = readWrite.ReadUInt16(syDeviceAddressAttribute.Address, (ushort)((syDeviceAddressAttribute.Length < 0) ? 1u : ((uint)syDeviceAddressAttribute.Length)));
					if (!operateResult6.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult6);
					}
					propertyInfo.SetValue(obj, operateResult6.Content, null);
				}
				else if (propertyType == typeof(int))
				{
					OperateResult<int> operateResult7 = readWrite.ReadInt32(syDeviceAddressAttribute.Address);
					if (!operateResult7.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult7);
					}
					propertyInfo.SetValue(obj, operateResult7.Content, null);
				}
				else if (propertyType == typeof(int[]))
				{
					OperateResult<int[]> operateResult8 = readWrite.ReadInt32(syDeviceAddressAttribute.Address, (ushort)((syDeviceAddressAttribute.Length < 0) ? 1u : ((uint)syDeviceAddressAttribute.Length)));
					if (!operateResult8.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult8);
					}
					propertyInfo.SetValue(obj, operateResult8.Content, null);
				}
				else if (propertyType == typeof(uint))
				{
					OperateResult<uint> operateResult9 = readWrite.ReadUInt32(syDeviceAddressAttribute.Address);
					if (!operateResult9.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult9);
					}
					propertyInfo.SetValue(obj, operateResult9.Content, null);
				}
				else if (propertyType == typeof(uint[]))
				{
					OperateResult<uint[]> operateResult10 = readWrite.ReadUInt32(syDeviceAddressAttribute.Address, (ushort)((syDeviceAddressAttribute.Length < 0) ? 1u : ((uint)syDeviceAddressAttribute.Length)));
					if (!operateResult10.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult10);
					}
					propertyInfo.SetValue(obj, operateResult10.Content, null);
				}
				else if (propertyType == typeof(long))
				{
					OperateResult<long> operateResult11 = readWrite.ReadInt64(syDeviceAddressAttribute.Address);
					if (!operateResult11.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult11);
					}
					propertyInfo.SetValue(obj, operateResult11.Content, null);
				}
				else if (propertyType == typeof(long[]))
				{
					OperateResult<long[]> operateResult12 = readWrite.ReadInt64(syDeviceAddressAttribute.Address, (ushort)((syDeviceAddressAttribute.Length < 0) ? 1u : ((uint)syDeviceAddressAttribute.Length)));
					if (!operateResult12.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult12);
					}
					propertyInfo.SetValue(obj, operateResult12.Content, null);
				}
				else if (propertyType == typeof(ulong))
				{
					OperateResult<ulong> operateResult13 = readWrite.ReadUInt64(syDeviceAddressAttribute.Address);
					if (!operateResult13.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult13);
					}
					propertyInfo.SetValue(obj, operateResult13.Content, null);
				}
				else if (propertyType == typeof(ulong[]))
				{
					OperateResult<ulong[]> operateResult14 = readWrite.ReadUInt64(syDeviceAddressAttribute.Address, (ushort)((syDeviceAddressAttribute.Length < 0) ? 1u : ((uint)syDeviceAddressAttribute.Length)));
					if (!operateResult14.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult14);
					}
					propertyInfo.SetValue(obj, operateResult14.Content, null);
				}
				else if (propertyType == typeof(float))
				{
					OperateResult<float> operateResult15 = readWrite.ReadFloat(syDeviceAddressAttribute.Address);
					if (!operateResult15.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult15);
					}
					propertyInfo.SetValue(obj, operateResult15.Content, null);
				}
				else if (propertyType == typeof(float[]))
				{
					OperateResult<float[]> operateResult16 = readWrite.ReadFloat(syDeviceAddressAttribute.Address, (ushort)((syDeviceAddressAttribute.Length < 0) ? 1u : ((uint)syDeviceAddressAttribute.Length)));
					if (!operateResult16.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult16);
					}
					propertyInfo.SetValue(obj, operateResult16.Content, null);
				}
				else if (propertyType == typeof(double))
				{
					OperateResult<double> operateResult17 = readWrite.ReadDouble(syDeviceAddressAttribute.Address);
					if (!operateResult17.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult17);
					}
					propertyInfo.SetValue(obj, operateResult17.Content, null);
				}
				else if (propertyType == typeof(double[]))
				{
					OperateResult<double[]> operateResult18 = readWrite.ReadDouble(syDeviceAddressAttribute.Address, (ushort)((syDeviceAddressAttribute.Length < 0) ? 1u : ((uint)syDeviceAddressAttribute.Length)));
					if (!operateResult18.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult18);
					}
					propertyInfo.SetValue(obj, operateResult18.Content, null);
				}
				else if (propertyType == typeof(string))
				{
					OperateResult<string> operateResult19 = readWrite.ReadString(syDeviceAddressAttribute.Address, (ushort)((syDeviceAddressAttribute.Length < 0) ? 1u : ((uint)syDeviceAddressAttribute.Length)), syDeviceAddressAttribute.GetEncoding());
					if (!operateResult19.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult19);
					}
					propertyInfo.SetValue(obj, operateResult19.Content, null);
				}
				else if (propertyType == typeof(byte[]))
				{
					OperateResult<byte[]> operateResult20 = readWrite.Read(syDeviceAddressAttribute.Address, (ushort)((syDeviceAddressAttribute.Length < 0) ? 1u : ((uint)syDeviceAddressAttribute.Length)));
					if (!operateResult20.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult20);
					}
					propertyInfo.SetValue(obj, operateResult20.Content, null);
				}
				else if (propertyType == typeof(bool))
				{
					OperateResult<bool> operateResult21 = readWrite.ReadBool(syDeviceAddressAttribute.Address);
					if (!operateResult21.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult21);
					}
					propertyInfo.SetValue(obj, operateResult21.Content, null);
				}
				else if (propertyType == typeof(bool[]))
				{
					OperateResult<bool[]> operateResult22 = readWrite.ReadBool(syDeviceAddressAttribute.Address, (ushort)((syDeviceAddressAttribute.Length < 0) ? 1u : ((uint)syDeviceAddressAttribute.Length)));
					if (!operateResult22.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult22);
					}
					propertyInfo.SetValue(obj, operateResult22.Content, null);
				}
			}
			return OperateResult.CreateSuccessResult((T)obj);
		}

		public static OperateResult Write<T>(T data, IReadWriteNet readWrite) where T : class, new()
		{
			if (data == null)
			{
				throw new ArgumentNullException("data");
			}
			Type typeFromHandle = typeof(T);
			PropertyInfo[] properties = typeFromHandle.GetProperties(BindingFlags.Instance | BindingFlags.Public);
			PropertyInfo[] array = properties;
			foreach (PropertyInfo propertyInfo in array)
			{
				Type propertyType = propertyInfo.PropertyType;
				if (propertyType == typeof(string[]))
				{
					SyDeviceAddressAttribute[] syDeviceAddressAttributeArray = GetSyDeviceAddressAttributeArray(readWrite.GetType(), propertyInfo);
					if (syDeviceAddressAttributeArray == null || syDeviceAddressAttributeArray.Length == 0)
					{
						continue;
					}
					string[] array2 = (string[])propertyInfo.GetValue(data, null);
					for (int j = 0; j < syDeviceAddressAttributeArray.Length; j++)
					{
						OperateResult operateResult = readWrite.Write(syDeviceAddressAttributeArray[j].Address, array2[j], syDeviceAddressAttributeArray[j].GetEncoding());
						if (!operateResult.IsSuccess)
						{
							return operateResult;
						}
					}
					continue;
				}
				SyDeviceAddressAttribute syDeviceAddressAttribute = GetSyDeviceAddressAttribute(readWrite.GetType(), propertyInfo);
				if (syDeviceAddressAttribute == null)
				{
					continue;
				}
				if (propertyType == typeof(byte))
				{
					MethodInfo method = readWrite.GetType().GetMethod("Write", new Type[2]
					{
						typeof(string),
						typeof(byte)
					});
					if (method == null)
					{
						return new OperateResult<T>(readWrite.GetType().Name + " not support write byte value. ");
					}
					byte b = (byte)propertyInfo.GetValue(data, null);
					OperateResult operateResult2 = (OperateResult)method.Invoke(readWrite, new object[2] { syDeviceAddressAttribute.Address, b });
					if (!operateResult2.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult2);
					}
				}
				else if (propertyType == typeof(short))
				{
					short value = (short)propertyInfo.GetValue(data, null);
					OperateResult operateResult3 = readWrite.Write(syDeviceAddressAttribute.Address, value);
					if (!operateResult3.IsSuccess)
					{
						return operateResult3;
					}
				}
				else if (propertyType == typeof(short[]))
				{
					short[] values = (short[])propertyInfo.GetValue(data, null);
					OperateResult operateResult4 = readWrite.Write(syDeviceAddressAttribute.Address, values);
					if (!operateResult4.IsSuccess)
					{
						return operateResult4;
					}
				}
				else if (propertyType == typeof(ushort))
				{
					ushort value2 = (ushort)propertyInfo.GetValue(data, null);
					OperateResult operateResult5 = readWrite.Write(syDeviceAddressAttribute.Address, value2);
					if (!operateResult5.IsSuccess)
					{
						return operateResult5;
					}
				}
				else if (propertyType == typeof(ushort[]))
				{
					ushort[] values2 = (ushort[])propertyInfo.GetValue(data, null);
					OperateResult operateResult6 = readWrite.Write(syDeviceAddressAttribute.Address, values2);
					if (!operateResult6.IsSuccess)
					{
						return operateResult6;
					}
				}
				else if (propertyType == typeof(int))
				{
					int value3 = (int)propertyInfo.GetValue(data, null);
					OperateResult operateResult7 = readWrite.Write(syDeviceAddressAttribute.Address, value3);
					if (!operateResult7.IsSuccess)
					{
						return operateResult7;
					}
				}
				else if (propertyType == typeof(int[]))
				{
					int[] values3 = (int[])propertyInfo.GetValue(data, null);
					OperateResult operateResult8 = readWrite.Write(syDeviceAddressAttribute.Address, values3);
					if (!operateResult8.IsSuccess)
					{
						return operateResult8;
					}
				}
				else if (propertyType == typeof(uint))
				{
					uint value4 = (uint)propertyInfo.GetValue(data, null);
					OperateResult operateResult9 = readWrite.Write(syDeviceAddressAttribute.Address, value4);
					if (!operateResult9.IsSuccess)
					{
						return operateResult9;
					}
				}
				else if (propertyType == typeof(uint[]))
				{
					uint[] values4 = (uint[])propertyInfo.GetValue(data, null);
					OperateResult operateResult10 = readWrite.Write(syDeviceAddressAttribute.Address, values4);
					if (!operateResult10.IsSuccess)
					{
						return operateResult10;
					}
				}
				else if (propertyType == typeof(long))
				{
					long value5 = (long)propertyInfo.GetValue(data, null);
					OperateResult operateResult11 = readWrite.Write(syDeviceAddressAttribute.Address, value5);
					if (!operateResult11.IsSuccess)
					{
						return operateResult11;
					}
				}
				else if (propertyType == typeof(long[]))
				{
					long[] values5 = (long[])propertyInfo.GetValue(data, null);
					OperateResult operateResult12 = readWrite.Write(syDeviceAddressAttribute.Address, values5);
					if (!operateResult12.IsSuccess)
					{
						return operateResult12;
					}
				}
				else if (propertyType == typeof(ulong))
				{
					ulong value6 = (ulong)propertyInfo.GetValue(data, null);
					OperateResult operateResult13 = readWrite.Write(syDeviceAddressAttribute.Address, value6);
					if (!operateResult13.IsSuccess)
					{
						return operateResult13;
					}
				}
				else if (propertyType == typeof(ulong[]))
				{
					ulong[] values6 = (ulong[])propertyInfo.GetValue(data, null);
					OperateResult operateResult14 = readWrite.Write(syDeviceAddressAttribute.Address, values6);
					if (!operateResult14.IsSuccess)
					{
						return operateResult14;
					}
				}
				else if (propertyType == typeof(float))
				{
					float value7 = (float)propertyInfo.GetValue(data, null);
					OperateResult operateResult15 = readWrite.Write(syDeviceAddressAttribute.Address, value7);
					if (!operateResult15.IsSuccess)
					{
						return operateResult15;
					}
				}
				else if (propertyType == typeof(float[]))
				{
					float[] values7 = (float[])propertyInfo.GetValue(data, null);
					OperateResult operateResult16 = readWrite.Write(syDeviceAddressAttribute.Address, values7);
					if (!operateResult16.IsSuccess)
					{
						return operateResult16;
					}
				}
				else if (propertyType == typeof(double))
				{
					double value8 = (double)propertyInfo.GetValue(data, null);
					OperateResult operateResult17 = readWrite.Write(syDeviceAddressAttribute.Address, value8);
					if (!operateResult17.IsSuccess)
					{
						return operateResult17;
					}
				}
				else if (propertyType == typeof(double[]))
				{
					double[] values8 = (double[])propertyInfo.GetValue(data, null);
					OperateResult operateResult18 = readWrite.Write(syDeviceAddressAttribute.Address, values8);
					if (!operateResult18.IsSuccess)
					{
						return operateResult18;
					}
				}
				else if (propertyType == typeof(string))
				{
					string value9 = (string)propertyInfo.GetValue(data, null);
					OperateResult operateResult19 = readWrite.Write(syDeviceAddressAttribute.Address, value9, syDeviceAddressAttribute.GetEncoding());
					if (!operateResult19.IsSuccess)
					{
						return operateResult19;
					}
				}
				else if (propertyType == typeof(byte[]))
				{
					byte[] value10 = (byte[])propertyInfo.GetValue(data, null);
					OperateResult operateResult20 = readWrite.Write(syDeviceAddressAttribute.Address, value10);
					if (!operateResult20.IsSuccess)
					{
						return operateResult20;
					}
				}
				else if (propertyType == typeof(bool))
				{
					bool value11 = (bool)propertyInfo.GetValue(data, null);
					OperateResult operateResult21 = readWrite.Write(syDeviceAddressAttribute.Address, value11);
					if (!operateResult21.IsSuccess)
					{
						return operateResult21;
					}
				}
				else if (propertyType == typeof(bool[]))
				{
					bool[] value12 = (bool[])propertyInfo.GetValue(data, null);
					OperateResult operateResult22 = readWrite.Write(syDeviceAddressAttribute.Address, value12);
					if (!operateResult22.IsSuccess)
					{
						return operateResult22;
					}
				}
			}
			return OperateResult.CreateSuccessResult(data);
		}

		public static T PraseStructContent<T>(byte[] buffer, int startIndex, IByteTransform byteTransform) where T : class, new()
		{
			Type typeFromHandle = typeof(T);
			object obj = typeFromHandle.Assembly.CreateInstance(typeFromHandle.FullName);
			PraseStructContent(obj, buffer, startIndex, byteTransform);
			return (T)obj;
		}

		public static void PraseStructContent(object obj, byte[] buffer, int startIndex, IByteTransform byteTransform)
		{
			PropertyInfo[] properties = obj.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public);
			PropertyInfo[] array = properties;
			foreach (PropertyInfo propertyInfo in array)
			{
				object[] customAttributes = propertyInfo.GetCustomAttributes(typeof(SyStructAttribute), inherit: false);
				if (customAttributes == null)
				{
					continue;
				}
				SyStructAttribute syStructAttribute = ((customAttributes.Length != 0) ? ((SyStructAttribute)customAttributes[0]) : null);
				if (syStructAttribute == null)
				{
					continue;
				}
				Type propertyType = propertyInfo.PropertyType;
				if (propertyType == typeof(byte))
				{
					propertyInfo.SetValue(obj, buffer[startIndex + syStructAttribute.Index], null);
				}
				else if (propertyType == typeof(byte[]))
				{
					propertyInfo.SetValue(obj, buffer.SelectMiddle(startIndex + syStructAttribute.Index, syStructAttribute.Length), null);
				}
				else if (propertyType == typeof(short))
				{
					propertyInfo.SetValue(obj, byteTransform.TransInt16(buffer, startIndex + syStructAttribute.Index), null);
				}
				else if (propertyType == typeof(short[]))
				{
					propertyInfo.SetValue(obj, byteTransform.TransInt16(buffer, startIndex + syStructAttribute.Index, syStructAttribute.Length), null);
				}
				else if (propertyType == typeof(ushort))
				{
					propertyInfo.SetValue(obj, byteTransform.TransUInt16(buffer, startIndex + syStructAttribute.Index), null);
				}
				else if (propertyType == typeof(ushort[]))
				{
					propertyInfo.SetValue(obj, byteTransform.TransUInt16(buffer, startIndex + syStructAttribute.Index, syStructAttribute.Length), null);
				}
				else if (propertyType == typeof(int))
				{
					propertyInfo.SetValue(obj, byteTransform.TransInt32(buffer, startIndex + syStructAttribute.Index), null);
				}
				else if (propertyType == typeof(int[]))
				{
					propertyInfo.SetValue(obj, byteTransform.TransInt32(buffer, startIndex + syStructAttribute.Index, syStructAttribute.Length), null);
				}
				else if (propertyType == typeof(uint))
				{
					propertyInfo.SetValue(obj, byteTransform.TransUInt32(buffer, startIndex + syStructAttribute.Index), null);
				}
				else if (propertyType == typeof(uint[]))
				{
					propertyInfo.SetValue(obj, byteTransform.TransUInt32(buffer, startIndex + syStructAttribute.Index, syStructAttribute.Length), null);
				}
				else if (propertyType == typeof(long))
				{
					propertyInfo.SetValue(obj, byteTransform.TransInt64(buffer, startIndex + syStructAttribute.Index), null);
				}
				else if (propertyType == typeof(long[]))
				{
					propertyInfo.SetValue(obj, byteTransform.TransInt64(buffer, startIndex + syStructAttribute.Index, syStructAttribute.Length), null);
				}
				else if (propertyType == typeof(ulong))
				{
					propertyInfo.SetValue(obj, byteTransform.TransUInt64(buffer, startIndex + syStructAttribute.Index), null);
				}
				else if (propertyType == typeof(ulong[]))
				{
					propertyInfo.SetValue(obj, byteTransform.TransUInt64(buffer, startIndex + syStructAttribute.Index, syStructAttribute.Length), null);
				}
				else if (propertyType == typeof(float))
				{
					propertyInfo.SetValue(obj, byteTransform.TransSingle(buffer, startIndex + syStructAttribute.Index), null);
				}
				else if (propertyType == typeof(float[]))
				{
					propertyInfo.SetValue(obj, byteTransform.TransSingle(buffer, startIndex + syStructAttribute.Index, syStructAttribute.Length), null);
				}
				else if (propertyType == typeof(double))
				{
					propertyInfo.SetValue(obj, byteTransform.TransDouble(buffer, startIndex + syStructAttribute.Index), null);
				}
				else if (propertyType == typeof(double[]))
				{
					propertyInfo.SetValue(obj, byteTransform.TransDouble(buffer, startIndex + syStructAttribute.Index, syStructAttribute.Length), null);
				}
				else if (propertyType == typeof(string))
				{
					Encoding uTF = Encoding.UTF8;
					propertyInfo.SetValue(obj, byteTransform.TransString(encoding: syStructAttribute.Encoding.Equals("ASCII", StringComparison.OrdinalIgnoreCase) ? Encoding.ASCII : (syStructAttribute.Encoding.Equals("UNICODE", StringComparison.OrdinalIgnoreCase) ? Encoding.Unicode : (syStructAttribute.Encoding.Equals("ANSI", StringComparison.OrdinalIgnoreCase) ? Encoding.Default : (syStructAttribute.Encoding.Equals("UTF8", StringComparison.OrdinalIgnoreCase) ? Encoding.UTF8 : (syStructAttribute.Encoding.Equals("BIG-UNICODE", StringComparison.OrdinalIgnoreCase) ? Encoding.BigEndianUnicode : ((!syStructAttribute.Encoding.Equals("GB2312", StringComparison.OrdinalIgnoreCase)) ? Encoding.GetEncoding(syStructAttribute.Encoding) : Encoding.GetEncoding("GB2312")))))), buffer: buffer, index: startIndex + syStructAttribute.Index, length: syStructAttribute.Length), null);
				}
				else if (propertyType == typeof(bool))
				{
					propertyInfo.SetValue(obj, buffer.GetBoolByIndex(startIndex * 8 + syStructAttribute.Index), null);
				}
				else if (propertyType == typeof(bool[]))
				{
					bool[] array2 = new bool[syStructAttribute.Length];
					for (int j = 0; j < array2.Length; j++)
					{
						array2[j] = buffer.GetBoolByIndex(startIndex * 8 + syStructAttribute.Index + j);
					}
					propertyInfo.SetValue(obj, array2, null);
				}
			}
		}

		public static void SetPropertyExp<T, K>(PropertyInfo propertyInfo, T obj, K objValue)
		{
			ParameterExpression parameterExpression = Expression.Parameter(typeof(T), "obj");
			ParameterExpression parameterExpression2 = Expression.Parameter(propertyInfo.PropertyType, "objValue");
			MethodCallExpression body = Expression.Call(parameterExpression, propertyInfo.GetSetMethod(), parameterExpression2);
			Expression<Action<T, K>> expression = Expression.Lambda<Action<T, K>>(body, new ParameterExpression[2] { parameterExpression, parameterExpression2 });
			expression.Compile()(obj, objValue);
		}

		public static async Task<OperateResult<T>> ReadAsync<T>(IReadWriteNet readWrite) where T : class, new()
		{
			Type type = typeof(T);
			object obj = type.Assembly.CreateInstance(type.FullName);
			PropertyInfo[] properties = type.GetProperties(BindingFlags.Instance | BindingFlags.Public);
			PropertyInfo[] array = properties;
			foreach (PropertyInfo property in array)
			{
				Type propertyType = property.PropertyType;
				if (propertyType == typeof(string[]))
				{
					SyDeviceAddressAttribute[] syAttributes = GetSyDeviceAddressAttributeArray(readWrite.GetType(), property);
					if (syAttributes == null || syAttributes.Length == 0)
					{
						continue;
					}
					string[] strings = new string[syAttributes.Length];
					for (int i = 0; i < syAttributes.Length; i++)
					{
						OperateResult<string> valueResult8 = await readWrite.ReadStringAsync(syAttributes[i].Address, (ushort)((syAttributes[i].Length < 0) ? 1u : ((uint)syAttributes[i].Length)), syAttributes[i].GetEncoding());
						if (!valueResult8.IsSuccess)
						{
							return OperateResult.CreateFailedResult<T>(valueResult8);
						}
						strings[i] = valueResult8.Content;
					}
					property.SetValue(obj, strings, null);
					continue;
				}
				object[] attribute = property.GetCustomAttributes(typeof(SyDeviceAddressAttribute), inherit: false);
				if (attribute == null)
				{
					continue;
				}
				SyDeviceAddressAttribute syAttribute = GetSyDeviceAddressAttribute(readWrite.GetType(), property);
				if (syAttribute == null)
				{
					continue;
				}
				if (propertyType == typeof(byte))
				{
					MethodInfo readByteMethod = readWrite.GetType().GetMethod("ReadByteAsync", new Type[1] { typeof(string) });
					if (readByteMethod == null)
					{
						return new OperateResult<T>(readWrite.GetType().Name + " not support read byte value. ");
					}
					Task readByteTask = readByteMethod.Invoke(readWrite, new object[1] { syAttribute.Address }) as Task;
					if (readByteTask == null)
					{
						return new OperateResult<T>(readWrite.GetType().Name + " not task type result. ");
					}
					await readByteTask;
					OperateResult<byte> valueResult11 = readByteTask.GetType().GetProperty("Result").GetValue(readByteTask, null) as OperateResult<byte>;
					if (!valueResult11.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(valueResult11);
					}
					property.SetValue(obj, valueResult11.Content, null);
				}
				else if (propertyType == typeof(short))
				{
					OperateResult<short> valueResult14 = await readWrite.ReadInt16Async(syAttribute.Address);
					if (!valueResult14.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(valueResult14);
					}
					property.SetValue(obj, valueResult14.Content, null);
				}
				else if (propertyType == typeof(short[]))
				{
					OperateResult<short[]> valueResult15 = await readWrite.ReadInt16Async(syAttribute.Address, (ushort)((syAttribute.Length < 0) ? 1u : ((uint)syAttribute.Length)));
					if (!valueResult15.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(valueResult15);
					}
					property.SetValue(obj, valueResult15.Content, null);
				}
				else if (propertyType == typeof(ushort))
				{
					OperateResult<ushort> valueResult16 = await readWrite.ReadUInt16Async(syAttribute.Address);
					if (!valueResult16.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(valueResult16);
					}
					property.SetValue(obj, valueResult16.Content, null);
				}
				else if (propertyType == typeof(ushort[]))
				{
					OperateResult<ushort[]> valueResult19 = await readWrite.ReadUInt16Async(syAttribute.Address, (ushort)((syAttribute.Length < 0) ? 1u : ((uint)syAttribute.Length)));
					if (!valueResult19.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(valueResult19);
					}
					property.SetValue(obj, valueResult19.Content, null);
				}
				else if (propertyType == typeof(int))
				{
					OperateResult<int> valueResult20 = await readWrite.ReadInt32Async(syAttribute.Address);
					if (!valueResult20.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(valueResult20);
					}
					property.SetValue(obj, valueResult20.Content, null);
				}
				else if (propertyType == typeof(int[]))
				{
					OperateResult<int[]> valueResult21 = await readWrite.ReadInt32Async(syAttribute.Address, (ushort)((syAttribute.Length < 0) ? 1u : ((uint)syAttribute.Length)));
					if (!valueResult21.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(valueResult21);
					}
					property.SetValue(obj, valueResult21.Content, null);
				}
				else if (propertyType == typeof(uint))
				{
					OperateResult<uint> valueResult22 = await readWrite.ReadUInt32Async(syAttribute.Address);
					if (!valueResult22.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(valueResult22);
					}
					property.SetValue(obj, valueResult22.Content, null);
				}
				else if (propertyType == typeof(uint[]))
				{
					OperateResult<uint[]> valueResult18 = await readWrite.ReadUInt32Async(syAttribute.Address, (ushort)((syAttribute.Length < 0) ? 1u : ((uint)syAttribute.Length)));
					if (!valueResult18.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(valueResult18);
					}
					property.SetValue(obj, valueResult18.Content, null);
				}
				else if (propertyType == typeof(long))
				{
					OperateResult<long> valueResult17 = await readWrite.ReadInt64Async(syAttribute.Address);
					if (!valueResult17.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(valueResult17);
					}
					property.SetValue(obj, valueResult17.Content, null);
				}
				else if (propertyType == typeof(long[]))
				{
					OperateResult<long[]> valueResult13 = await readWrite.ReadInt64Async(syAttribute.Address, (ushort)((syAttribute.Length < 0) ? 1u : ((uint)syAttribute.Length)));
					if (!valueResult13.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(valueResult13);
					}
					property.SetValue(obj, valueResult13.Content, null);
				}
				else if (propertyType == typeof(ulong))
				{
					OperateResult<ulong> valueResult12 = await readWrite.ReadUInt64Async(syAttribute.Address);
					if (!valueResult12.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(valueResult12);
					}
					property.SetValue(obj, valueResult12.Content, null);
				}
				else if (propertyType == typeof(ulong[]))
				{
					OperateResult<ulong[]> valueResult10 = await readWrite.ReadUInt64Async(syAttribute.Address, (ushort)((syAttribute.Length < 0) ? 1u : ((uint)syAttribute.Length)));
					if (!valueResult10.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(valueResult10);
					}
					property.SetValue(obj, valueResult10.Content, null);
				}
				else if (propertyType == typeof(float))
				{
					OperateResult<float> valueResult9 = await readWrite.ReadFloatAsync(syAttribute.Address);
					if (!valueResult9.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(valueResult9);
					}
					property.SetValue(obj, valueResult9.Content, null);
				}
				else if (propertyType == typeof(float[]))
				{
					OperateResult<float[]> valueResult7 = await readWrite.ReadFloatAsync(syAttribute.Address, (ushort)((syAttribute.Length < 0) ? 1u : ((uint)syAttribute.Length)));
					if (!valueResult7.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(valueResult7);
					}
					property.SetValue(obj, valueResult7.Content, null);
				}
				else if (propertyType == typeof(double))
				{
					OperateResult<double> valueResult6 = await readWrite.ReadDoubleAsync(syAttribute.Address);
					if (!valueResult6.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(valueResult6);
					}
					property.SetValue(obj, valueResult6.Content, null);
				}
				else if (propertyType == typeof(double[]))
				{
					OperateResult<double[]> valueResult5 = await readWrite.ReadDoubleAsync(syAttribute.Address, (ushort)((syAttribute.Length < 0) ? 1u : ((uint)syAttribute.Length)));
					if (!valueResult5.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(valueResult5);
					}
					property.SetValue(obj, valueResult5.Content, null);
				}
				else if (propertyType == typeof(string))
				{
					OperateResult<string> valueResult4 = await readWrite.ReadStringAsync(syAttribute.Address, (ushort)((syAttribute.Length < 0) ? 1u : ((uint)syAttribute.Length)), syAttribute.GetEncoding());
					if (!valueResult4.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(valueResult4);
					}
					property.SetValue(obj, valueResult4.Content, null);
				}
				else if (propertyType == typeof(byte[]))
				{
					OperateResult<byte[]> valueResult3 = await readWrite.ReadAsync(syAttribute.Address, (ushort)((syAttribute.Length < 0) ? 1u : ((uint)syAttribute.Length)));
					if (!valueResult3.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(valueResult3);
					}
					property.SetValue(obj, valueResult3.Content, null);
				}
				else if (propertyType == typeof(bool))
				{
					OperateResult<bool> valueResult2 = await readWrite.ReadBoolAsync(syAttribute.Address);
					if (!valueResult2.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(valueResult2);
					}
					property.SetValue(obj, valueResult2.Content, null);
				}
				else if (propertyType == typeof(bool[]))
				{
					OperateResult<bool[]> valueResult = await readWrite.ReadBoolAsync(syAttribute.Address, (ushort)((syAttribute.Length < 0) ? 1u : ((uint)syAttribute.Length)));
					if (!valueResult.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(valueResult);
					}
					property.SetValue(obj, valueResult.Content, null);
				}
			}
			return OperateResult.CreateSuccessResult((T)obj);
		}

		public static async Task<OperateResult> WriteAsync<T>(T data, IReadWriteNet readWrite) where T : class, new()
		{
			if (data == null)
			{
				throw new ArgumentNullException("data");
			}
			Type type = typeof(T);
			PropertyInfo[] properties = type.GetProperties(BindingFlags.Instance | BindingFlags.Public);
			PropertyInfo[] array = properties;
			foreach (PropertyInfo property in array)
			{
				Type propertyType = property.PropertyType;
				if (propertyType == typeof(string[]))
				{
					SyDeviceAddressAttribute[] syAttributes = GetSyDeviceAddressAttributeArray(readWrite.GetType(), property);
					if (syAttributes == null || syAttributes.Length == 0)
					{
						continue;
					}
					string[] strings = (string[])property.GetValue(data, null);
					for (int i = 0; i < syAttributes.Length; i++)
					{
						OperateResult writeResult21 = await readWrite.WriteAsync(syAttributes[i].Address, strings[i], syAttributes[i].GetEncoding());
						if (!writeResult21.IsSuccess)
						{
							return writeResult21;
						}
					}
					continue;
				}
				object[] attribute = property.GetCustomAttributes(typeof(SyDeviceAddressAttribute), inherit: false);
				if (attribute == null)
				{
					continue;
				}
				SyDeviceAddressAttribute syAttribute = GetSyDeviceAddressAttribute(readWrite.GetType(), property);
				if (syAttribute == null)
				{
					continue;
				}
				if (propertyType == typeof(byte))
				{
					MethodInfo method = readWrite.GetType().GetMethod("WriteAsync", new Type[2]
					{
						typeof(string),
						typeof(byte)
					});
					if (method == null)
					{
						return new OperateResult<T>(readWrite.GetType().Name + " not support write byte value. ");
					}
					byte value = (byte)property.GetValue(data, null);
					Task writeTask = method.Invoke(readWrite, new object[2] { syAttribute.Address, value }) as Task;
					if (writeTask == null)
					{
						return new OperateResult(readWrite.GetType().Name + " not task type result. ");
					}
					await writeTask;
					OperateResult valueResult = writeTask.GetType().GetProperty("Result").GetValue(writeTask, null) as OperateResult;
					if (!valueResult.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(valueResult);
					}
				}
				else if (propertyType == typeof(short))
				{
					OperateResult writeResult20 = await readWrite.WriteAsync(value: (short)property.GetValue(data, null), address: syAttribute.Address);
					if (!writeResult20.IsSuccess)
					{
						return writeResult20;
					}
				}
				else if (propertyType == typeof(short[]))
				{
					OperateResult writeResult19 = await readWrite.WriteAsync(values: (short[])property.GetValue(data, null), address: syAttribute.Address);
					if (!writeResult19.IsSuccess)
					{
						return writeResult19;
					}
				}
				else if (propertyType == typeof(ushort))
				{
					OperateResult writeResult18 = await readWrite.WriteAsync(value: (ushort)property.GetValue(data, null), address: syAttribute.Address);
					if (!writeResult18.IsSuccess)
					{
						return writeResult18;
					}
				}
				else if (propertyType == typeof(ushort[]))
				{
					OperateResult writeResult17 = await readWrite.WriteAsync(values: (ushort[])property.GetValue(data, null), address: syAttribute.Address);
					if (!writeResult17.IsSuccess)
					{
						return writeResult17;
					}
				}
				else if (propertyType == typeof(int))
				{
					OperateResult writeResult16 = await readWrite.WriteAsync(value: (int)property.GetValue(data, null), address: syAttribute.Address);
					if (!writeResult16.IsSuccess)
					{
						return writeResult16;
					}
				}
				else if (propertyType == typeof(int[]))
				{
					OperateResult writeResult15 = await readWrite.WriteAsync(values: (int[])property.GetValue(data, null), address: syAttribute.Address);
					if (!writeResult15.IsSuccess)
					{
						return writeResult15;
					}
				}
				else if (propertyType == typeof(uint))
				{
					OperateResult writeResult14 = await readWrite.WriteAsync(value: (uint)property.GetValue(data, null), address: syAttribute.Address);
					if (!writeResult14.IsSuccess)
					{
						return writeResult14;
					}
				}
				else if (propertyType == typeof(uint[]))
				{
					OperateResult writeResult13 = await readWrite.WriteAsync(values: (uint[])property.GetValue(data, null), address: syAttribute.Address);
					if (!writeResult13.IsSuccess)
					{
						return writeResult13;
					}
				}
				else if (propertyType == typeof(long))
				{
					OperateResult writeResult12 = await readWrite.WriteAsync(value: (long)property.GetValue(data, null), address: syAttribute.Address);
					if (!writeResult12.IsSuccess)
					{
						return writeResult12;
					}
				}
				else if (propertyType == typeof(long[]))
				{
					OperateResult writeResult11 = await readWrite.WriteAsync(values: (long[])property.GetValue(data, null), address: syAttribute.Address);
					if (!writeResult11.IsSuccess)
					{
						return writeResult11;
					}
				}
				else if (propertyType == typeof(ulong))
				{
					OperateResult writeResult10 = await readWrite.WriteAsync(value: (ulong)property.GetValue(data, null), address: syAttribute.Address);
					if (!writeResult10.IsSuccess)
					{
						return writeResult10;
					}
				}
				else if (propertyType == typeof(ulong[]))
				{
					OperateResult writeResult9 = await readWrite.WriteAsync(values: (ulong[])property.GetValue(data, null), address: syAttribute.Address);
					if (!writeResult9.IsSuccess)
					{
						return writeResult9;
					}
				}
				else if (propertyType == typeof(float))
				{
					OperateResult writeResult8 = await readWrite.WriteAsync(value: (float)property.GetValue(data, null), address: syAttribute.Address);
					if (!writeResult8.IsSuccess)
					{
						return writeResult8;
					}
				}
				else if (propertyType == typeof(float[]))
				{
					OperateResult writeResult7 = await readWrite.WriteAsync(values: (float[])property.GetValue(data, null), address: syAttribute.Address);
					if (!writeResult7.IsSuccess)
					{
						return writeResult7;
					}
				}
				else if (propertyType == typeof(double))
				{
					OperateResult writeResult6 = await readWrite.WriteAsync(value: (double)property.GetValue(data, null), address: syAttribute.Address);
					if (!writeResult6.IsSuccess)
					{
						return writeResult6;
					}
				}
				else if (propertyType == typeof(double[]))
				{
					OperateResult writeResult5 = await readWrite.WriteAsync(values: (double[])property.GetValue(data, null), address: syAttribute.Address);
					if (!writeResult5.IsSuccess)
					{
						return writeResult5;
					}
				}
				else if (propertyType == typeof(string))
				{
					OperateResult writeResult4 = await readWrite.WriteAsync(value: (string)property.GetValue(data, null), address: syAttribute.Address, encoding: syAttribute.GetEncoding());
					if (!writeResult4.IsSuccess)
					{
						return writeResult4;
					}
				}
				else if (propertyType == typeof(byte[]))
				{
					OperateResult writeResult3 = await readWrite.WriteAsync(value: (byte[])property.GetValue(data, null), address: syAttribute.Address);
					if (!writeResult3.IsSuccess)
					{
						return writeResult3;
					}
				}
				else if (propertyType == typeof(bool))
				{
					OperateResult writeResult2 = await readWrite.WriteAsync(value: (bool)property.GetValue(data, null), address: syAttribute.Address);
					if (!writeResult2.IsSuccess)
					{
						return writeResult2;
					}
				}
				else if (propertyType == typeof(bool[]))
				{
					OperateResult writeResult = await readWrite.WriteAsync(value: (bool[])property.GetValue(data, null), address: syAttribute.Address);
					if (!writeResult.IsSuccess)
					{
						return writeResult;
					}
				}
			}
			return OperateResult.CreateSuccessResult(data);
		}

		internal static void SetPropertyObjectValue(PropertyInfo property, object obj, string value)
		{
			Type propertyType = property.PropertyType;
			if (propertyType == typeof(short))
			{
				property.SetValue(obj, short.Parse(value), null);
			}
			else if (propertyType == typeof(ushort))
			{
				property.SetValue(obj, ushort.Parse(value), null);
			}
			else if (propertyType == typeof(int))
			{
				property.SetValue(obj, int.Parse(value), null);
			}
			else if (propertyType == typeof(uint))
			{
				property.SetValue(obj, uint.Parse(value), null);
			}
			else if (propertyType == typeof(long))
			{
				property.SetValue(obj, long.Parse(value), null);
			}
			else if (propertyType == typeof(ulong))
			{
				property.SetValue(obj, ulong.Parse(value), null);
			}
			else if (propertyType == typeof(float))
			{
				property.SetValue(obj, float.Parse(value), null);
			}
			else if (propertyType == typeof(double))
			{
				property.SetValue(obj, double.Parse(value), null);
			}
			else if (propertyType == typeof(string))
			{
				property.SetValue(obj, value, null);
			}
			else if (propertyType == typeof(byte))
			{
				property.SetValue(obj, byte.Parse(value), null);
			}
			else if (propertyType == typeof(bool))
			{
				property.SetValue(obj, bool.Parse(value), null);
			}
			else
			{
				property.SetValue(obj, value, null);
			}
		}

		internal static void SetPropertyObjectValueArray(PropertyInfo property, object obj, string[] values)
		{
			Type propertyType = property.PropertyType;
			if (propertyType == typeof(short[]))
			{
				property.SetValue(obj, values.Select((string m) => short.Parse(m)).ToArray(), null);
			}
			else if (propertyType == typeof(List<short>))
			{
				property.SetValue(obj, values.Select((string m) => short.Parse(m)).ToList(), null);
			}
			else if (propertyType == typeof(ushort[]))
			{
				property.SetValue(obj, values.Select((string m) => ushort.Parse(m)).ToArray(), null);
			}
			else if (propertyType == typeof(List<ushort>))
			{
				property.SetValue(obj, values.Select((string m) => ushort.Parse(m)).ToList(), null);
			}
			else if (propertyType == typeof(int[]))
			{
				property.SetValue(obj, values.Select((string m) => int.Parse(m)).ToArray(), null);
			}
			else if (propertyType == typeof(List<int>))
			{
				property.SetValue(obj, values.Select((string m) => int.Parse(m)).ToList(), null);
			}
			else if (propertyType == typeof(uint[]))
			{
				property.SetValue(obj, values.Select((string m) => uint.Parse(m)).ToArray(), null);
			}
			else if (propertyType == typeof(List<uint>))
			{
				property.SetValue(obj, values.Select((string m) => uint.Parse(m)).ToList(), null);
			}
			else if (propertyType == typeof(long[]))
			{
				property.SetValue(obj, values.Select((string m) => long.Parse(m)).ToArray(), null);
			}
			else if (propertyType == typeof(List<long>))
			{
				property.SetValue(obj, values.Select((string m) => long.Parse(m)).ToList(), null);
			}
			else if (propertyType == typeof(ulong[]))
			{
				property.SetValue(obj, values.Select((string m) => ulong.Parse(m)).ToArray(), null);
			}
			else if (propertyType == typeof(List<ulong>))
			{
				property.SetValue(obj, values.Select((string m) => ulong.Parse(m)).ToList(), null);
			}
			else if (propertyType == typeof(float[]))
			{
				property.SetValue(obj, values.Select((string m) => float.Parse(m)).ToArray(), null);
			}
			else if (propertyType == typeof(List<float>))
			{
				property.SetValue(obj, values.Select((string m) => float.Parse(m)).ToList(), null);
			}
			else if (propertyType == typeof(double[]))
			{
				property.SetValue(obj, values.Select((string m) => double.Parse(m)).ToArray(), null);
			}
			else if (propertyType == typeof(double[]))
			{
				property.SetValue(obj, values.Select((string m) => double.Parse(m)).ToList(), null);
			}
			else if (propertyType == typeof(string[]))
			{
				property.SetValue(obj, values, null);
			}
			else if (propertyType == typeof(List<string>))
			{
				property.SetValue(obj, new List<string>(values), null);
			}
			else if (propertyType == typeof(byte[]))
			{
				property.SetValue(obj, values.Select((string m) => byte.Parse(m)).ToArray(), null);
			}
			else if (propertyType == typeof(List<byte>))
			{
				property.SetValue(obj, values.Select((string m) => byte.Parse(m)).ToList(), null);
			}
			else if (propertyType == typeof(bool[]))
			{
				property.SetValue(obj, values.Select((string m) => bool.Parse(m)).ToArray(), null);
			}
			else if (propertyType == typeof(List<bool>))
			{
				property.SetValue(obj, values.Select((string m) => bool.Parse(m)).ToList(), null);
			}
			else
			{
				property.SetValue(obj, values, null);
			}
		}

		public static OperateResult<T> Read<T>(RedisClient redis) where T : class, new()
		{
			Type typeFromHandle = typeof(T);
			object obj = typeFromHandle.Assembly.CreateInstance(typeFromHandle.FullName);
			PropertyInfo[] properties = typeFromHandle.GetProperties(BindingFlags.Instance | BindingFlags.Public);
			List<PropertyInfoKeyName> list = new List<PropertyInfoKeyName>();
			List<PropertyInfoHashKeyName> list2 = new List<PropertyInfoHashKeyName>();
			PropertyInfo[] array = properties;
			foreach (PropertyInfo propertyInfo in array)
			{
				object[] customAttributes = propertyInfo.GetCustomAttributes(typeof(SyRedisKeyAttribute), inherit: false);
				if (customAttributes != null && customAttributes.Length != 0)
				{
					SyRedisKeyAttribute syRedisKeyAttribute = (SyRedisKeyAttribute)customAttributes[0];
					list.Add(new PropertyInfoKeyName(propertyInfo, syRedisKeyAttribute.KeyName));
					continue;
				}
				customAttributes = propertyInfo.GetCustomAttributes(typeof(SyRedisListItemAttribute), inherit: false);
				if (customAttributes != null && customAttributes.Length != 0)
				{
					SyRedisListItemAttribute syRedisListItemAttribute = (SyRedisListItemAttribute)customAttributes[0];
					OperateResult<string> operateResult = redis.ReadListByIndex(syRedisListItemAttribute.ListKey, syRedisListItemAttribute.Index);
					if (!operateResult.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult);
					}
					SetPropertyObjectValue(propertyInfo, obj, operateResult.Content);
					continue;
				}
				customAttributes = propertyInfo.GetCustomAttributes(typeof(SyRedisListAttribute), inherit: false);
				if (customAttributes != null && customAttributes.Length != 0)
				{
					SyRedisListAttribute syRedisListAttribute = (SyRedisListAttribute)customAttributes[0];
					OperateResult<string[]> operateResult2 = redis.ListRange(syRedisListAttribute.ListKey, syRedisListAttribute.StartIndex, syRedisListAttribute.EndIndex);
					if (!operateResult2.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult2);
					}
					SetPropertyObjectValueArray(propertyInfo, obj, operateResult2.Content);
				}
				else
				{
					customAttributes = propertyInfo.GetCustomAttributes(typeof(SyRedisHashFieldAttribute), inherit: false);
					if (customAttributes != null && customAttributes.Length != 0)
					{
						SyRedisHashFieldAttribute syRedisHashFieldAttribute = (SyRedisHashFieldAttribute)customAttributes[0];
						list2.Add(new PropertyInfoHashKeyName(propertyInfo, syRedisHashFieldAttribute.HaskKey, syRedisHashFieldAttribute.Field));
					}
				}
			}
			if (list.Count > 0)
			{
				OperateResult<string[]> operateResult3 = redis.ReadKey(list.Select((PropertyInfoKeyName m) => m.KeyName).ToArray());
				if (!operateResult3.IsSuccess)
				{
					return OperateResult.CreateFailedResult<T>(operateResult3);
				}
				for (int j = 0; j < list.Count; j++)
				{
					SetPropertyObjectValue(list[j].PropertyInfo, obj, operateResult3.Content[j]);
				}
			}
			if (list2.Count > 0)
			{
				var enumerable = from m in list2
					group m by m.KeyName into g
					select new
					{
						Key = g.Key,
						Values = g.ToArray()
					};
				foreach (var item in enumerable)
				{
					if (item.Values.Length == 1)
					{
						OperateResult<string> operateResult4 = redis.ReadHashKey(item.Key, item.Values[0].Field);
						if (!operateResult4.IsSuccess)
						{
							return OperateResult.CreateFailedResult<T>(operateResult4);
						}
						SetPropertyObjectValue(item.Values[0].PropertyInfo, obj, operateResult4.Content);
						continue;
					}
					OperateResult<string[]> operateResult5 = redis.ReadHashKey(item.Key, item.Values.Select((PropertyInfoHashKeyName m) => m.Field).ToArray());
					if (!operateResult5.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(operateResult5);
					}
					for (int k = 0; k < item.Values.Length; k++)
					{
						SetPropertyObjectValue(item.Values[k].PropertyInfo, obj, operateResult5.Content[k]);
					}
				}
			}
			return OperateResult.CreateSuccessResult((T)obj);
		}

		public static OperateResult Write<T>(T data, RedisClient redis) where T : class, new()
		{
			Type typeFromHandle = typeof(T);
			PropertyInfo[] properties = typeFromHandle.GetProperties(BindingFlags.Instance | BindingFlags.Public);
			List<PropertyInfoKeyName> list = new List<PropertyInfoKeyName>();
			List<PropertyInfoHashKeyName> list2 = new List<PropertyInfoHashKeyName>();
			PropertyInfo[] array = properties;
			foreach (PropertyInfo propertyInfo in array)
			{
				object[] customAttributes = propertyInfo.GetCustomAttributes(typeof(SyRedisKeyAttribute), inherit: false);
				if (customAttributes != null && customAttributes.Length != 0)
				{
					SyRedisKeyAttribute syRedisKeyAttribute = (SyRedisKeyAttribute)customAttributes[0];
					list.Add(new PropertyInfoKeyName(propertyInfo, syRedisKeyAttribute.KeyName, propertyInfo.GetValue(data, null).ToString()));
					continue;
				}
				customAttributes = propertyInfo.GetCustomAttributes(typeof(SyRedisHashFieldAttribute), inherit: false);
				if (customAttributes != null && customAttributes.Length != 0)
				{
					SyRedisHashFieldAttribute syRedisHashFieldAttribute = (SyRedisHashFieldAttribute)customAttributes[0];
					list2.Add(new PropertyInfoHashKeyName(propertyInfo, syRedisHashFieldAttribute.HaskKey, syRedisHashFieldAttribute.Field, propertyInfo.GetValue(data, null).ToString()));
				}
			}
			if (list.Count > 0)
			{
				OperateResult operateResult = redis.WriteKey(list.Select((PropertyInfoKeyName m) => m.KeyName).ToArray(), list.Select((PropertyInfoKeyName m) => m.Value).ToArray());
				if (!operateResult.IsSuccess)
				{
					return operateResult;
				}
			}
			if (list2.Count > 0)
			{
				var enumerable = from m in list2
					group m by m.KeyName into g
					select new
					{
						Key = g.Key,
						Values = g.ToArray()
					};
				foreach (var item in enumerable)
				{
					if (item.Values.Length == 1)
					{
						OperateResult operateResult2 = redis.WriteHashKey(item.Key, item.Values[0].Field, item.Values[0].Value);
						if (!operateResult2.IsSuccess)
						{
							return operateResult2;
						}
						continue;
					}
					OperateResult operateResult3 = redis.WriteHashKey(item.Key, item.Values.Select((PropertyInfoHashKeyName m) => m.Field).ToArray(), item.Values.Select((PropertyInfoHashKeyName m) => m.Value).ToArray());
					if (operateResult3.IsSuccess)
					{
						continue;
					}
					return operateResult3;
				}
			}
			return OperateResult.CreateSuccessResult();
		}

		public static async Task<OperateResult<T>> ReadAsync<T>(RedisClient redis) where T : class, new()
		{
			Type type = typeof(T);
			object obj = type.Assembly.CreateInstance(type.FullName);
			PropertyInfo[] properties = type.GetProperties(BindingFlags.Instance | BindingFlags.Public);
			List<PropertyInfoKeyName> keyPropertyInfos = new List<PropertyInfoKeyName>();
			List<PropertyInfoHashKeyName> propertyInfoHashKeys = new List<PropertyInfoHashKeyName>();
			PropertyInfo[] array = properties;
			foreach (PropertyInfo property in array)
			{
				object[] attributes4 = property.GetCustomAttributes(typeof(SyRedisKeyAttribute), inherit: false);
				object[] array2 = attributes4;
				if (array2 != null && array2.Length != 0)
				{
					SyRedisKeyAttribute attribute4 = (SyRedisKeyAttribute)attributes4[0];
					keyPropertyInfos.Add(new PropertyInfoKeyName(property, attribute4.KeyName));
					continue;
				}
				attributes4 = property.GetCustomAttributes(typeof(SyRedisListItemAttribute), inherit: false);
				object[] array3 = attributes4;
				if (array3 != null && array3.Length != 0)
				{
					SyRedisListItemAttribute attribute3 = (SyRedisListItemAttribute)attributes4[0];
					OperateResult<string> read2 = await redis.ReadListByIndexAsync(attribute3.ListKey, attribute3.Index);
					if (!read2.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(read2);
					}
					SetPropertyObjectValue(property, obj, read2.Content);
					continue;
				}
				attributes4 = property.GetCustomAttributes(typeof(SyRedisListAttribute), inherit: false);
				object[] array4 = attributes4;
				if (array4 != null && array4.Length != 0)
				{
					SyRedisListAttribute attribute2 = (SyRedisListAttribute)attributes4[0];
					OperateResult<string[]> read = await redis.ListRangeAsync(attribute2.ListKey, attribute2.StartIndex, attribute2.EndIndex);
					if (!read.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(read);
					}
					SetPropertyObjectValueArray(property, obj, read.Content);
				}
				else
				{
					attributes4 = property.GetCustomAttributes(typeof(SyRedisHashFieldAttribute), inherit: false);
					object[] array5 = attributes4;
					if (array5 != null && array5.Length != 0)
					{
						SyRedisHashFieldAttribute attribute = (SyRedisHashFieldAttribute)attributes4[0];
						propertyInfoHashKeys.Add(new PropertyInfoHashKeyName(property, attribute.HaskKey, attribute.Field));
					}
				}
			}
			if (keyPropertyInfos.Count > 0)
			{
				OperateResult<string[]> readKeys2 = await redis.ReadKeyAsync(keyPropertyInfos.Select((PropertyInfoKeyName m) => m.KeyName).ToArray());
				if (!readKeys2.IsSuccess)
				{
					return OperateResult.CreateFailedResult<T>(readKeys2);
				}
				for (int j = 0; j < keyPropertyInfos.Count; j++)
				{
					SetPropertyObjectValue(keyPropertyInfos[j].PropertyInfo, obj, readKeys2.Content[j]);
				}
			}
			if (propertyInfoHashKeys.Count > 0)
			{
				var tmp = from m in propertyInfoHashKeys
					group m by m.KeyName into g
					select new
					{
						Key = g.Key,
						Values = g.ToArray()
					};
				foreach (var item in tmp)
				{
					if (item.Values.Length == 1)
					{
						OperateResult<string> readKey = await redis.ReadHashKeyAsync(item.Key, item.Values[0].Field);
						if (!readKey.IsSuccess)
						{
							return OperateResult.CreateFailedResult<T>(readKey);
						}
						SetPropertyObjectValue(item.Values[0].PropertyInfo, obj, readKey.Content);
						continue;
					}
					OperateResult<string[]> readKeys = await redis.ReadHashKeyAsync(item.Key, item.Values.Select((PropertyInfoHashKeyName m) => m.Field).ToArray());
					if (!readKeys.IsSuccess)
					{
						return OperateResult.CreateFailedResult<T>(readKeys);
					}
					for (int i = 0; i < item.Values.Length; i++)
					{
						SetPropertyObjectValue(item.Values[i].PropertyInfo, obj, readKeys.Content[i]);
					}
				}
			}
			return OperateResult.CreateSuccessResult((T)obj);
		}

		public static async Task<OperateResult> WriteAsync<T>(T data, RedisClient redis) where T : class, new()
		{
			Type type = typeof(T);
			PropertyInfo[] properties = type.GetProperties(BindingFlags.Instance | BindingFlags.Public);
			List<PropertyInfoKeyName> keyPropertyInfos = new List<PropertyInfoKeyName>();
			List<PropertyInfoHashKeyName> propertyInfoHashKeys = new List<PropertyInfoHashKeyName>();
			PropertyInfo[] array = properties;
			foreach (PropertyInfo property in array)
			{
				object[] attributes2 = property.GetCustomAttributes(typeof(SyRedisKeyAttribute), inherit: false);
				object[] array2 = attributes2;
				if (array2 != null && array2.Length != 0)
				{
					SyRedisKeyAttribute attribute2 = (SyRedisKeyAttribute)attributes2[0];
					keyPropertyInfos.Add(new PropertyInfoKeyName(property, attribute2.KeyName, property.GetValue(data, null).ToString()));
					continue;
				}
				attributes2 = property.GetCustomAttributes(typeof(SyRedisHashFieldAttribute), inherit: false);
				object[] array3 = attributes2;
				if (array3 != null && array3.Length != 0)
				{
					SyRedisHashFieldAttribute attribute = (SyRedisHashFieldAttribute)attributes2[0];
					propertyInfoHashKeys.Add(new PropertyInfoHashKeyName(property, attribute.HaskKey, attribute.Field, property.GetValue(data, null).ToString()));
				}
			}
			if (keyPropertyInfos.Count > 0)
			{
				OperateResult writeResult2 = await redis.WriteKeyAsync(keyPropertyInfos.Select((PropertyInfoKeyName m) => m.KeyName).ToArray(), keyPropertyInfos.Select((PropertyInfoKeyName m) => m.Value).ToArray());
				if (!writeResult2.IsSuccess)
				{
					return writeResult2;
				}
			}
			if (propertyInfoHashKeys.Count > 0)
			{
				var tmp = from m in propertyInfoHashKeys
					group m by m.KeyName into g
					select new
					{
						Key = g.Key,
						Values = g.ToArray()
					};
				foreach (var item in tmp)
				{
					if (item.Values.Length == 1)
					{
						OperateResult writeResult3 = await redis.WriteHashKeyAsync(item.Key, item.Values[0].Field, item.Values[0].Value);
						if (!writeResult3.IsSuccess)
						{
							return writeResult3;
						}
						continue;
					}
					OperateResult writeResult = await redis.WriteHashKeyAsync(item.Key, item.Values.Select((PropertyInfoHashKeyName m) => m.Field).ToArray(), item.Values.Select((PropertyInfoHashKeyName m) => m.Value).ToArray());
					if (writeResult.IsSuccess)
					{
						continue;
					}
					return writeResult;
				}
			}
			return OperateResult.CreateSuccessResult();
		}

		public static object[] GetParametersFromJson(ISessionContext context, HttpListenerRequest request, ParameterInfo[] parameters, string json)
		{
			JObject jObject = (string.IsNullOrEmpty(json) ? new JObject() : JObject.Parse(json));
			object[] array = new object[parameters.Length];
			for (int i = 0; i < parameters.Length; i++)
			{
				string text = parameters[i].Name;
				if (!jObject.ContainsKey(text))
				{
					if (text == "value" && jObject.ContainsKey("values"))
					{
						text = "values";
					}
					else if (text == "values" && jObject.ContainsKey("value"))
					{
						text = "value";
					}
				}
				if (parameters[i].ParameterType == typeof(byte))
				{
					array[i] = jObject.Value<byte>(text);
				}
				else if (parameters[i].ParameterType == typeof(short))
				{
					array[i] = jObject.Value<short>(text);
				}
				else if (parameters[i].ParameterType == typeof(ushort))
				{
					array[i] = jObject.Value<ushort>(text);
				}
				else if (parameters[i].ParameterType == typeof(int))
				{
					array[i] = jObject.Value<int>(text);
				}
				else if (parameters[i].ParameterType == typeof(uint))
				{
					array[i] = jObject.Value<uint>(text);
				}
				else if (parameters[i].ParameterType == typeof(long))
				{
					array[i] = jObject.Value<long>(text);
				}
				else if (parameters[i].ParameterType == typeof(ulong))
				{
					array[i] = jObject.Value<ulong>(text);
				}
				else if (parameters[i].ParameterType == typeof(double))
				{
					array[i] = jObject.Value<double>(text);
				}
				else if (parameters[i].ParameterType == typeof(float))
				{
					array[i] = jObject.Value<float>(text);
				}
				else if (parameters[i].ParameterType == typeof(bool))
				{
					array[i] = (jObject.Value<bool>(text) ? ((byte)1) : ((byte)0)) != 0;
				}
				else if (parameters[i].ParameterType == typeof(string))
				{
					array[i] = jObject.Value<string>(text);
				}
				else if (parameters[i].ParameterType == typeof(DateTime))
				{
					array[i] = jObject.Value<DateTime>(text);
				}
				else if (parameters[i].ParameterType == typeof(byte[]))
				{
					array[i] = jObject.Value<string>(text).ToHexBytes();
				}
				else if (parameters[i].ParameterType == typeof(short[]))
				{
					array[i] = (from m in jObject[text].ToArray()
						select m.Value<short>()).ToArray();
				}
				else if (parameters[i].ParameterType == typeof(ushort[]))
				{
					array[i] = (from m in jObject[text].ToArray()
						select m.Value<ushort>()).ToArray();
				}
				else if (parameters[i].ParameterType == typeof(int[]))
				{
					array[i] = (from m in jObject[text].ToArray()
						select m.Value<int>()).ToArray();
				}
				else if (parameters[i].ParameterType == typeof(uint[]))
				{
					array[i] = (from m in jObject[text].ToArray()
						select m.Value<uint>()).ToArray();
				}
				else if (parameters[i].ParameterType == typeof(long[]))
				{
					array[i] = (from m in jObject[text].ToArray()
						select m.Value<long>()).ToArray();
				}
				else if (parameters[i].ParameterType == typeof(ulong[]))
				{
					array[i] = (from m in jObject[text].ToArray()
						select m.Value<ulong>()).ToArray();
				}
				else if (parameters[i].ParameterType == typeof(float[]))
				{
					array[i] = (from m in jObject[text].ToArray()
						select m.Value<float>()).ToArray();
				}
				else if (parameters[i].ParameterType == typeof(double[]))
				{
					array[i] = (from m in jObject[text].ToArray()
						select m.Value<double>()).ToArray();
				}
				else if (parameters[i].ParameterType == typeof(bool[]))
				{
					array[i] = (from m in jObject[text].ToArray()
						select (m.Value<bool>() ? ((byte)1) : ((byte)0)) != 0).ToArray();
				}
				else if (parameters[i].ParameterType == typeof(string[]))
				{
					array[i] = (from m in jObject[text].ToArray()
						select m.Value<string>()).ToArray();
				}
				else if (parameters[i].ParameterType == typeof(DateTime[]))
				{
					array[i] = (from m in jObject[text].ToArray()
						select m.Value<DateTime>()).ToArray();
				}
				else if (parameters[i].ParameterType == typeof(ISessionContext))
				{
					array[i] = context;
				}
				else if (parameters[i].ParameterType == typeof(HttpListenerRequest))
				{
					array[i] = request;
				}
				else if (parameters[i].ParameterType.IsArray)
				{
					array[i] = ((JArray)jObject[text]).ToObject(parameters[i].ParameterType);
				}
				else if (parameters[i].ParameterType == typeof(JObject))
				{
					try
					{
						array[i] = (JObject)jObject[text];
					}
					catch
					{
						array[i] = JObject.Parse(jObject.Value<string>(text));
					}
				}
				else
				{
					try
					{
						array[i] = jObject[text]!.ToObject(parameters[i].ParameterType);
					}
					catch
					{
						array[i] = JObject.Parse(jObject.Value<string>(text)).ToObject(parameters[i].ParameterType);
					}
				}
			}
			return array;
		}

		public static object[] GetParametersFromUrl(ISessionContext context, HttpListenerRequest request, ParameterInfo[] parameters, string url)
		{
			if (url.IndexOf('?') > 0)
			{
				url = url.Substring(url.IndexOf('?') + 1);
			}
			string[] array = url.Split(new char[1] { '&' }, StringSplitOptions.RemoveEmptyEntries);
			Dictionary<string, string> dictionary = new Dictionary<string, string>(array.Length);
			for (int i = 0; i < array.Length; i++)
			{
				if (!string.IsNullOrEmpty(array[i]) && array[i].IndexOf('=') > 0)
				{
					dictionary.Add(array[i].Substring(0, array[i].IndexOf('=')).Trim(' '), array[i].Substring(array[i].IndexOf('=') + 1));
				}
			}
			object[] array2 = new object[parameters.Length];
			for (int j = 0; j < parameters.Length; j++)
			{
				if (parameters[j].ParameterType == typeof(byte))
				{
					array2[j] = byte.Parse(dictionary[parameters[j].Name]);
				}
				else if (parameters[j].ParameterType == typeof(short))
				{
					array2[j] = short.Parse(dictionary[parameters[j].Name]);
				}
				else if (parameters[j].ParameterType == typeof(ushort))
				{
					array2[j] = ushort.Parse(dictionary[parameters[j].Name]);
				}
				else if (parameters[j].ParameterType == typeof(int))
				{
					array2[j] = int.Parse(dictionary[parameters[j].Name]);
				}
				else if (parameters[j].ParameterType == typeof(uint))
				{
					array2[j] = uint.Parse(dictionary[parameters[j].Name]);
				}
				else if (parameters[j].ParameterType == typeof(long))
				{
					array2[j] = long.Parse(dictionary[parameters[j].Name]);
				}
				else if (parameters[j].ParameterType == typeof(ulong))
				{
					array2[j] = ulong.Parse(dictionary[parameters[j].Name]);
				}
				else if (parameters[j].ParameterType == typeof(double))
				{
					array2[j] = double.Parse(dictionary[parameters[j].Name]);
				}
				else if (parameters[j].ParameterType == typeof(float))
				{
					array2[j] = float.Parse(dictionary[parameters[j].Name]);
				}
				else if (parameters[j].ParameterType == typeof(bool))
				{
					array2[j] = bool.Parse(dictionary[parameters[j].Name]);
				}
				else if (parameters[j].ParameterType == typeof(string))
				{
					array2[j] = dictionary[parameters[j].Name];
				}
				else if (parameters[j].ParameterType == typeof(DateTime))
				{
					array2[j] = DateTime.Parse(dictionary[parameters[j].Name]);
				}
				else if (parameters[j].ParameterType == typeof(byte[]))
				{
					array2[j] = dictionary[parameters[j].Name].ToHexBytes();
				}
				else if (parameters[j].ParameterType == typeof(short[]))
				{
					array2[j] = dictionary[parameters[j].Name].ToStringArray<short>();
				}
				else if (parameters[j].ParameterType == typeof(ushort[]))
				{
					array2[j] = dictionary[parameters[j].Name].ToStringArray<ushort>();
				}
				else if (parameters[j].ParameterType == typeof(int[]))
				{
					array2[j] = dictionary[parameters[j].Name].ToStringArray<int>();
				}
				else if (parameters[j].ParameterType == typeof(uint[]))
				{
					array2[j] = dictionary[parameters[j].Name].ToStringArray<uint>();
				}
				else if (parameters[j].ParameterType == typeof(long[]))
				{
					array2[j] = dictionary[parameters[j].Name].ToStringArray<long>();
				}
				else if (parameters[j].ParameterType == typeof(ulong[]))
				{
					array2[j] = dictionary[parameters[j].Name].ToStringArray<ulong>();
				}
				else if (parameters[j].ParameterType == typeof(float[]))
				{
					array2[j] = dictionary[parameters[j].Name].ToStringArray<float>();
				}
				else if (parameters[j].ParameterType == typeof(double[]))
				{
					array2[j] = dictionary[parameters[j].Name].ToStringArray<double>();
				}
				else if (parameters[j].ParameterType == typeof(bool[]))
				{
					array2[j] = dictionary[parameters[j].Name].ToStringArray<bool>();
				}
				else if (parameters[j].ParameterType == typeof(string[]))
				{
					array2[j] = dictionary[parameters[j].Name].ToStringArray<string>();
				}
				else if (parameters[j].ParameterType == typeof(DateTime[]))
				{
					array2[j] = dictionary[parameters[j].Name].ToStringArray<DateTime>();
				}
				else if (parameters[j].ParameterType == typeof(ISessionContext))
				{
					array2[j] = context;
				}
				else if (parameters[j].ParameterType == typeof(HttpListenerRequest))
				{
					array2[j] = request;
				}
				else
				{
					array2[j] = JToken.Parse(dictionary[parameters[j].Name]).ToObject(parameters[j].ParameterType);
				}
			}
			return array2;
		}

		public static JObject GetParametersFromJson(MethodInfo method, ParameterInfo[] parameters)
		{
			JObject jObject = new JObject();
			for (int i = 0; i < parameters.Length; i++)
			{
				if (parameters[i].ParameterType == typeof(byte))
				{
					jObject.Add(parameters[i].Name, new JValue((uint)(parameters[i].HasDefaultValue ? ((byte)parameters[i].DefaultValue) : 0)));
				}
				else if (parameters[i].ParameterType == typeof(short))
				{
					jObject.Add(parameters[i].Name, new JValue(parameters[i].HasDefaultValue ? ((short)parameters[i].DefaultValue) : 0));
				}
				else if (parameters[i].ParameterType == typeof(ushort))
				{
					jObject.Add(parameters[i].Name, new JValue((uint)(parameters[i].HasDefaultValue ? ((ushort)parameters[i].DefaultValue) : 0)));
				}
				else if (parameters[i].ParameterType == typeof(int))
				{
					jObject.Add(parameters[i].Name, new JValue(parameters[i].HasDefaultValue ? ((int)parameters[i].DefaultValue) : 0));
				}
				else if (parameters[i].ParameterType == typeof(uint))
				{
					jObject.Add(parameters[i].Name, new JValue(parameters[i].HasDefaultValue ? ((uint)parameters[i].DefaultValue) : 0));
				}
				else if (parameters[i].ParameterType == typeof(long))
				{
					jObject.Add(parameters[i].Name, new JValue(parameters[i].HasDefaultValue ? ((long)parameters[i].DefaultValue) : 0));
				}
				else if (parameters[i].ParameterType == typeof(ulong))
				{
					jObject.Add(parameters[i].Name, new JValue(parameters[i].HasDefaultValue ? ((ulong)parameters[i].DefaultValue) : 0));
				}
				else if (parameters[i].ParameterType == typeof(double))
				{
					jObject.Add(parameters[i].Name, new JValue(parameters[i].HasDefaultValue ? ((double)parameters[i].DefaultValue) : 0.0));
				}
				else if (parameters[i].ParameterType == typeof(float))
				{
					jObject.Add(parameters[i].Name, new JValue(parameters[i].HasDefaultValue ? ((float)parameters[i].DefaultValue) : 0f));
				}
				else if (parameters[i].ParameterType == typeof(bool))
				{
					jObject.Add(parameters[i].Name, new JValue(parameters[i].HasDefaultValue && (bool)parameters[i].DefaultValue));
				}
				else if (parameters[i].ParameterType == typeof(string))
				{
					jObject.Add(parameters[i].Name, new JValue(parameters[i].HasDefaultValue ? ((string)parameters[i].DefaultValue) : ""));
				}
				else if (parameters[i].ParameterType == typeof(DateTime))
				{
					jObject.Add(parameters[i].Name, new JValue(parameters[i].HasDefaultValue ? ((DateTime)parameters[i].DefaultValue).ToString("yyyy-MM-dd HH:mm:ss") : DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")));
				}
				else if (parameters[i].ParameterType == typeof(byte[]))
				{
					jObject.Add(parameters[i].Name, new JValue(parameters[i].HasDefaultValue ? ((byte[])parameters[i].DefaultValue).ToHexString() : "00 1A 2B 3C 4D"));
				}
				else if (parameters[i].ParameterType == typeof(short[]))
				{
					jObject.Add(parameters[i].Name, new JArray(parameters[i].HasDefaultValue ? ((short[])parameters[i].DefaultValue) : new short[3] { 1, 2, 3 }));
				}
				else if (parameters[i].ParameterType == typeof(ushort[]))
				{
					jObject.Add(parameters[i].Name, new JArray(parameters[i].HasDefaultValue ? ((ushort[])parameters[i].DefaultValue) : new ushort[3] { 1, 2, 3 }));
				}
				else if (parameters[i].ParameterType == typeof(int[]))
				{
					jObject.Add(parameters[i].Name, new JArray(parameters[i].HasDefaultValue ? ((int[])parameters[i].DefaultValue) : new int[3] { 1, 2, 3 }));
				}
				else if (parameters[i].ParameterType == typeof(uint[]))
				{
					jObject.Add(parameters[i].Name, new JArray(parameters[i].HasDefaultValue ? ((uint[])parameters[i].DefaultValue) : new uint[3] { 1u, 2u, 3u }));
				}
				else if (parameters[i].ParameterType == typeof(long[]))
				{
					jObject.Add(parameters[i].Name, new JArray(parameters[i].HasDefaultValue ? ((long[])parameters[i].DefaultValue) : new long[3] { 1L, 2L, 3L }));
				}
				else if (parameters[i].ParameterType == typeof(ulong[]))
				{
					jObject.Add(parameters[i].Name, new JArray(parameters[i].HasDefaultValue ? ((ulong[])parameters[i].DefaultValue) : new ulong[3] { 1uL, 2uL, 3uL }));
				}
				else if (parameters[i].ParameterType == typeof(float[]))
				{
					jObject.Add(parameters[i].Name, new JArray(parameters[i].HasDefaultValue ? ((float[])parameters[i].DefaultValue) : new float[3] { 1f, 2f, 3f }));
				}
				else if (parameters[i].ParameterType == typeof(double[]))
				{
					jObject.Add(parameters[i].Name, new JArray(parameters[i].HasDefaultValue ? ((double[])parameters[i].DefaultValue) : new double[3] { 1.0, 2.0, 3.0 }));
				}
				else if (parameters[i].ParameterType == typeof(bool[]))
				{
					jObject.Add(parameters[i].Name, new JArray(parameters[i].HasDefaultValue ? ((bool[])parameters[i].DefaultValue) : new bool[3] { true, false, false }));
				}
				else if (parameters[i].ParameterType == typeof(string[]))
				{
					string name = parameters[i].Name;
					object[] content = (parameters[i].HasDefaultValue ? ((string[])parameters[i].DefaultValue) : new string[3] { "1", "2", "3" });
					jObject.Add(name, new JArray(content));
				}
				else if (parameters[i].ParameterType == typeof(DateTime[]))
				{
					string name2 = parameters[i].Name;
					object[] content = (parameters[i].HasDefaultValue ? ((DateTime[])parameters[i].DefaultValue).Select((DateTime m) => m.ToString("yyyy-MM-dd HH:mm:ss")).ToArray() : new string[1] { DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") });
					jObject.Add(name2, new JArray(content));
				}
				else if (!(parameters[i].ParameterType == typeof(ISessionContext)) && !(parameters[i].ParameterType == typeof(HttpListenerRequest)))
				{
					if (parameters[i].ParameterType.IsArray)
					{
						jObject.Add(parameters[i].Name, parameters[i].HasDefaultValue ? JToken.FromObject(parameters[i].DefaultValue) : JToken.FromObject(GetObjFromArrayParameterType(parameters[i].ParameterType)));
					}
					else
					{
						jObject.Add(parameters[i].Name, JToken.FromObject(parameters[i].HasDefaultValue ? parameters[i].DefaultValue : Activator.CreateInstance(parameters[i].ParameterType)));
					}
				}
			}
			return jObject;
		}

		private static object GetObjFromArrayParameterType(Type parameterType)
		{
			Type type = null;
			Type[] genericArguments = parameterType.GetGenericArguments();
			type = ((genericArguments.Length == 0) ? parameterType.GetElementType() : genericArguments[0]);
			Array array = Array.CreateInstance(type, 3);
			for (int i = 0; i < 3; i++)
			{
				array.SetValue(Activator.CreateInstance(type), i);
			}
			return array;
		}

		public static OperateResult<string> GetOperateResultJsonFromObj(object obj)
		{
			OperateResult operateResult = obj as OperateResult;
			if (operateResult != null)
			{
				OperateResult<string> operateResult2 = new OperateResult<string>();
				operateResult2.IsSuccess = operateResult.IsSuccess;
				operateResult2.ErrorCode = operateResult.ErrorCode;
				operateResult2.Message = operateResult.Message;
				if (operateResult.IsSuccess)
				{
					PropertyInfo property = obj.GetType().GetProperty("Content");
					if (property != null)
					{
						object value = property.GetValue(obj, null);
						if (value != null)
						{
							operateResult2.Content = value.ToJsonString();
						}
						return operateResult2;
					}
					PropertyInfo property2 = obj.GetType().GetProperty("Content1");
					if (property2 == null)
					{
						return operateResult2;
					}
					PropertyInfo property3 = obj.GetType().GetProperty("Content2");
					if (property3 == null)
					{
						operateResult2.Content = new
						{
							Content1 = property2.GetValue(obj, null)
						}.ToJsonString();
						return operateResult2;
					}
					PropertyInfo property4 = obj.GetType().GetProperty("Content3");
					if (property4 == null)
					{
						operateResult2.Content = new
						{
							Content1 = property2.GetValue(obj, null),
							Content2 = property3.GetValue(obj, null)
						}.ToJsonString();
						return operateResult2;
					}
					PropertyInfo property5 = obj.GetType().GetProperty("Content4");
					if (property5 == null)
					{
						operateResult2.Content = new
						{
							Content1 = property2.GetValue(obj, null),
							Content2 = property3.GetValue(obj, null),
							Content3 = property4.GetValue(obj, null)
						}.ToJsonString();
						return operateResult2;
					}
					PropertyInfo property6 = obj.GetType().GetProperty("Content5");
					if (property6 == null)
					{
						operateResult2.Content = new
						{
							Content1 = property2.GetValue(obj, null),
							Content2 = property3.GetValue(obj, null),
							Content3 = property4.GetValue(obj, null),
							Content4 = property5.GetValue(obj, null)
						}.ToJsonString();
						return operateResult2;
					}
					PropertyInfo property7 = obj.GetType().GetProperty("Content6");
					if (property7 == null)
					{
						operateResult2.Content = new
						{
							Content1 = property2.GetValue(obj, null),
							Content2 = property3.GetValue(obj, null),
							Content3 = property4.GetValue(obj, null),
							Content4 = property5.GetValue(obj, null),
							Content5 = property6.GetValue(obj, null)
						}.ToJsonString();
						return operateResult2;
					}
					PropertyInfo property8 = obj.GetType().GetProperty("Content7");
					if (property8 == null)
					{
						operateResult2.Content = new
						{
							Content1 = property2.GetValue(obj, null),
							Content2 = property3.GetValue(obj, null),
							Content3 = property4.GetValue(obj, null),
							Content4 = property5.GetValue(obj, null),
							Content5 = property6.GetValue(obj, null),
							Content6 = property7.GetValue(obj, null)
						}.ToJsonString();
						return operateResult2;
					}
					PropertyInfo property9 = obj.GetType().GetProperty("Content8");
					if (property9 == null)
					{
						operateResult2.Content = new
						{
							Content1 = property2.GetValue(obj, null),
							Content2 = property3.GetValue(obj, null),
							Content3 = property4.GetValue(obj, null),
							Content4 = property5.GetValue(obj, null),
							Content5 = property6.GetValue(obj, null),
							Content6 = property7.GetValue(obj, null),
							Content7 = property8.GetValue(obj, null)
						}.ToJsonString();
						return operateResult2;
					}
					PropertyInfo property10 = obj.GetType().GetProperty("Content9");
					if (property10 == null)
					{
						operateResult2.Content = new
						{
							Content1 = property2.GetValue(obj, null),
							Content2 = property3.GetValue(obj, null),
							Content3 = property4.GetValue(obj, null),
							Content4 = property5.GetValue(obj, null),
							Content5 = property6.GetValue(obj, null),
							Content6 = property7.GetValue(obj, null),
							Content7 = property8.GetValue(obj, null),
							Content8 = property9.GetValue(obj, null)
						}.ToJsonString();
						return operateResult2;
					}
					PropertyInfo property11 = obj.GetType().GetProperty("Content10");
					if (property11 == null)
					{
						operateResult2.Content = new
						{
							Content1 = property2.GetValue(obj, null),
							Content2 = property3.GetValue(obj, null),
							Content3 = property4.GetValue(obj, null),
							Content4 = property5.GetValue(obj, null),
							Content5 = property6.GetValue(obj, null),
							Content6 = property7.GetValue(obj, null),
							Content7 = property8.GetValue(obj, null),
							Content8 = property9.GetValue(obj, null),
							Content9 = property10.GetValue(obj, null)
						}.ToJsonString();
						return operateResult2;
					}
					operateResult2.Content = new
					{
						Content1 = property2.GetValue(obj, null),
						Content2 = property3.GetValue(obj, null),
						Content3 = property4.GetValue(obj, null),
						Content4 = property5.GetValue(obj, null),
						Content5 = property6.GetValue(obj, null),
						Content6 = property7.GetValue(obj, null),
						Content7 = property8.GetValue(obj, null),
						Content8 = property9.GetValue(obj, null),
						Content9 = property10.GetValue(obj, null),
						Content10 = property11.GetValue(obj, null)
					}.ToJsonString();
					return operateResult2;
				}
				return operateResult2;
			}
			return OperateResult.CreateSuccessResult((obj == null) ? string.Empty : obj.ToJsonString());
		}

		public static List<SyAddressProperty> GetSyPropertyInfos(Type valueType, Type deviceType, object obj, IByteTransform byteTransform)
		{
			List<SyAddressProperty> list = new List<SyAddressProperty>();
			PropertyInfo[] properties = valueType.GetProperties(BindingFlags.Instance | BindingFlags.Public);
			int num = 0;
			PropertyInfo[] array = properties;
			foreach (PropertyInfo propertyInfo in array)
			{
				SyDeviceAddressAttribute syDeviceAddressAttribute = GetSyDeviceAddressAttribute(deviceType, propertyInfo);
				if (syDeviceAddressAttribute == null)
				{
					continue;
				}
				SyAddressProperty syAddressProperty = new SyAddressProperty();
				syAddressProperty.PropertyInfo = propertyInfo;
				syAddressProperty.DeviceAddressAttribute = syDeviceAddressAttribute;
				syAddressProperty.ByteOffset = num;
				Type propertyType = propertyInfo.PropertyType;
				if (propertyType == typeof(byte))
				{
					num++;
					if (obj != null)
					{
						syAddressProperty.Buffer = new byte[1] { (byte)propertyInfo.GetValue(obj, null) };
					}
				}
				else if (propertyType == typeof(short))
				{
					num += 2;
					if (obj != null)
					{
						syAddressProperty.Buffer = byteTransform.TransByte((short)propertyInfo.GetValue(obj, null));
					}
				}
				else if (propertyType == typeof(short[]))
				{
					num += 2 * ((syDeviceAddressAttribute.Length <= 0) ? 1 : syDeviceAddressAttribute.Length);
					if (obj != null)
					{
						syAddressProperty.Buffer = byteTransform.TransByte((short[])propertyInfo.GetValue(obj, null));
					}
				}
				else if (propertyType == typeof(ushort))
				{
					num += 2;
					if (obj != null)
					{
						syAddressProperty.Buffer = byteTransform.TransByte((ushort)propertyInfo.GetValue(obj, null));
					}
				}
				else if (propertyType == typeof(ushort[]))
				{
					num += 2 * ((syDeviceAddressAttribute.Length <= 0) ? 1 : syDeviceAddressAttribute.Length);
					if (obj != null)
					{
						syAddressProperty.Buffer = byteTransform.TransByte((ushort[])propertyInfo.GetValue(obj, null));
					}
				}
				else if (propertyType == typeof(int))
				{
					num += 4;
					if (obj != null)
					{
						syAddressProperty.Buffer = byteTransform.TransByte((int)propertyInfo.GetValue(obj, null));
					}
				}
				else if (propertyType == typeof(int[]))
				{
					num += 4 * ((syDeviceAddressAttribute.Length <= 0) ? 1 : syDeviceAddressAttribute.Length);
					if (obj != null)
					{
						syAddressProperty.Buffer = byteTransform.TransByte((int[])propertyInfo.GetValue(obj, null));
					}
				}
				else if (propertyType == typeof(uint))
				{
					num += 4;
					if (obj != null)
					{
						syAddressProperty.Buffer = byteTransform.TransByte((uint)propertyInfo.GetValue(obj, null));
					}
				}
				else if (propertyType == typeof(uint[]))
				{
					num += 4 * ((syDeviceAddressAttribute.Length <= 0) ? 1 : syDeviceAddressAttribute.Length);
					if (obj != null)
					{
						syAddressProperty.Buffer = byteTransform.TransByte((uint[])propertyInfo.GetValue(obj, null));
					}
				}
				else if (propertyType == typeof(long))
				{
					num += 8;
					if (obj != null)
					{
						syAddressProperty.Buffer = byteTransform.TransByte((long)propertyInfo.GetValue(obj, null));
					}
				}
				else if (propertyType == typeof(long[]))
				{
					num += 8 * ((syDeviceAddressAttribute.Length <= 0) ? 1 : syDeviceAddressAttribute.Length);
					if (obj != null)
					{
						syAddressProperty.Buffer = byteTransform.TransByte((long[])propertyInfo.GetValue(obj, null));
					}
				}
				else if (propertyType == typeof(ulong))
				{
					num += 8;
					if (obj != null)
					{
						syAddressProperty.Buffer = byteTransform.TransByte((ulong)propertyInfo.GetValue(obj, null));
					}
				}
				else if (propertyType == typeof(ulong[]))
				{
					num += 8 * ((syDeviceAddressAttribute.Length <= 0) ? 1 : syDeviceAddressAttribute.Length);
					if (obj != null)
					{
						syAddressProperty.Buffer = byteTransform.TransByte((ulong[])propertyInfo.GetValue(obj, null));
					}
				}
				else if (propertyType == typeof(float))
				{
					num += 4;
					if (obj != null)
					{
						syAddressProperty.Buffer = byteTransform.TransByte((float)propertyInfo.GetValue(obj, null));
					}
				}
				else if (propertyType == typeof(float[]))
				{
					num += 4 * ((syDeviceAddressAttribute.Length <= 0) ? 1 : syDeviceAddressAttribute.Length);
					if (obj != null)
					{
						syAddressProperty.Buffer = byteTransform.TransByte((float[])propertyInfo.GetValue(obj, null));
					}
				}
				else if (propertyType == typeof(double))
				{
					num += 8;
					if (obj != null)
					{
						syAddressProperty.Buffer = byteTransform.TransByte((double)propertyInfo.GetValue(obj, null));
					}
				}
				else if (propertyType == typeof(double[]))
				{
					num += 8 * ((syDeviceAddressAttribute.Length <= 0) ? 1 : syDeviceAddressAttribute.Length);
					if (obj != null)
					{
						syAddressProperty.Buffer = byteTransform.TransByte((double[])propertyInfo.GetValue(obj, null));
					}
				}
				else if (propertyType == typeof(string))
				{
					num += ((syDeviceAddressAttribute.Length <= 0) ? 1 : syDeviceAddressAttribute.Length);
					if (obj != null)
					{
						syAddressProperty.Buffer = byteTransform.TransByte((string)propertyInfo.GetValue(obj, null), Encoding.ASCII);
					}
				}
				else if (propertyType == typeof(byte[]))
				{
					num += ((syDeviceAddressAttribute.Length <= 0) ? 1 : syDeviceAddressAttribute.Length);
					if (obj != null)
					{
						syAddressProperty.Buffer = (byte[])propertyInfo.GetValue(obj, null);
					}
				}
				else if (propertyType == typeof(bool))
				{
					num++;
					if (obj != null)
					{
						syAddressProperty.Buffer = ((!(bool)propertyInfo.GetValue(obj, null)) ? new byte[1] : new byte[1] { 1 });
					}
				}
				else if (propertyType == typeof(bool[]))
				{
					num += ((syDeviceAddressAttribute.Length <= 0) ? 1 : syDeviceAddressAttribute.Length);
					if (obj != null)
					{
						syAddressProperty.Buffer = ((bool[])propertyInfo.GetValue(obj, null)).Select((bool m) => (byte)(m ? 1 : 0)).ToArray();
					}
				}
				syAddressProperty.ByteLength = num - syAddressProperty.ByteOffset;
				list.Add(syAddressProperty);
			}
			return list;
		}

		public static void SetPropertyValueFrom(IByteTransform byteTransform, object obj, List<SyAddressProperty> properties, byte[] buffer)
		{
			foreach (SyAddressProperty property in properties)
			{
				Type propertyType = property.PropertyInfo.PropertyType;
				object obj2 = null;
				if (propertyType == typeof(byte))
				{
					obj2 = buffer[property.ByteOffset];
				}
				else if (propertyType == typeof(short))
				{
					obj2 = byteTransform.TransInt16(buffer, property.ByteOffset);
				}
				else if (propertyType == typeof(short[]))
				{
					obj2 = byteTransform.TransInt16(buffer, property.ByteOffset, property.DeviceAddressAttribute.GetDataLength());
				}
				else if (propertyType == typeof(ushort))
				{
					obj2 = byteTransform.TransUInt16(buffer, property.ByteOffset);
				}
				else if (propertyType == typeof(ushort[]))
				{
					obj2 = byteTransform.TransUInt16(buffer, property.ByteOffset, property.DeviceAddressAttribute.GetDataLength());
				}
				else if (propertyType == typeof(int))
				{
					obj2 = byteTransform.TransInt32(buffer, property.ByteOffset);
				}
				else if (propertyType == typeof(int[]))
				{
					obj2 = byteTransform.TransInt32(buffer, property.ByteOffset, property.DeviceAddressAttribute.GetDataLength());
				}
				else if (propertyType == typeof(uint))
				{
					obj2 = byteTransform.TransUInt32(buffer, property.ByteOffset);
				}
				else if (propertyType == typeof(uint[]))
				{
					obj2 = byteTransform.TransUInt32(buffer, property.ByteOffset, property.DeviceAddressAttribute.GetDataLength());
				}
				else if (propertyType == typeof(long))
				{
					obj2 = byteTransform.TransInt64(buffer, property.ByteOffset);
				}
				else if (propertyType == typeof(long[]))
				{
					obj2 = byteTransform.TransInt64(buffer, property.ByteOffset, property.DeviceAddressAttribute.GetDataLength());
				}
				else if (propertyType == typeof(ulong))
				{
					obj2 = byteTransform.TransUInt64(buffer, property.ByteOffset);
				}
				else if (propertyType == typeof(ulong[]))
				{
					obj2 = byteTransform.TransUInt64(buffer, property.ByteOffset, property.DeviceAddressAttribute.GetDataLength());
				}
				else if (propertyType == typeof(float))
				{
					obj2 = byteTransform.TransSingle(buffer, property.ByteOffset);
				}
				else if (propertyType == typeof(float[]))
				{
					obj2 = byteTransform.TransSingle(buffer, property.ByteOffset, property.DeviceAddressAttribute.GetDataLength());
				}
				else if (propertyType == typeof(double))
				{
					obj2 = byteTransform.TransDouble(buffer, property.ByteOffset);
				}
				else if (propertyType == typeof(double[]))
				{
					obj2 = byteTransform.TransDouble(buffer, property.ByteOffset, property.DeviceAddressAttribute.GetDataLength());
				}
				else if (propertyType == typeof(string))
				{
					obj2 = Encoding.ASCII.GetString(buffer, property.ByteOffset, property.DeviceAddressAttribute.GetDataLength());
				}
				else if (propertyType == typeof(byte[]))
				{
					obj2 = buffer.SelectMiddle(property.ByteOffset, property.DeviceAddressAttribute.GetDataLength());
				}
				else if (propertyType == typeof(bool))
				{
					obj2 = buffer[property.ByteOffset] != 0;
				}
				else if (propertyType == typeof(bool[]))
				{
					obj2 = (from m in buffer.SelectMiddle(property.ByteOffset, property.DeviceAddressAttribute.GetDataLength())
						select m != 0).ToArray();
				}
				if (obj2 != null)
				{
					property.PropertyInfo.SetValue(obj, obj2, null);
				}
			}
		}
	}
}
