using System;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;
using Newtonsoft.Json.Linq;

namespace Sy.Communication.BasicFramework
{
	public class SoftAuthorize : SoftFileSaveBase
	{
		private class HWID
		{
			public static string BIOS => GetWMIIdent("Win32_BIOS", "Manufacturer", "SerialNumber", "SMBIOSBIOSVersion", "IdentificationCode");

			public static string CPU => GetWMIIdent("Win32_Processor", "ProcessorId", "UniqueId", "Name");

			public static string HDD => GetWMIIdent("Win32_DiskDrive", "Model", "TotalHeads");

			public static string GPU => GetWMIIdent("Win32_VideoController", "DriverVersion", "Name");

			public static string MAC => GetWMIIdent("Win32_NetworkAdapterConfiguration", "MACAddress");

			public static string OS => GetWMIIdent("Win32_OperatingSystem", "SerialNumber", "Name");

			public static string SCSI => GetWMIIdent("Win32_SCSIController", "DeviceID", "Name");

			public static string BaseBoard => GetWMIIdent("Win32_BaseBoard", "SerialNumber", "PartNumber");

			public static bool IsServer => HDD.Contains("SCSI");
		}

		[StructLayout(LayoutKind.Sequential, Pack = 1)]
		internal struct SendCmdInParams
		{
			public uint cBufferSize;

			public IdeRegs irDriveRegs;

			public byte bDriveNumber;

			[MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)]
			public byte[] bReserved;

			[MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
			public uint[] dwReserved;

			public byte bBuffer;
		}

		[StructLayout(LayoutKind.Sequential, Pack = 1)]
		internal struct DriverStatus
		{
			public byte bDriverError;

			public byte bIDEStatus;

			[MarshalAs(UnmanagedType.ByValArray, SizeConst = 2)]
			public byte[] bReserved;

			[MarshalAs(UnmanagedType.ByValArray, SizeConst = 2)]
			public uint[] dwReserved;
		}

		[StructLayout(LayoutKind.Sequential, Pack = 1)]
		internal struct SendCmdOutParams
		{
			public uint cBufferSize;

			public DriverStatus DriverStatus;

			public IdSector bBuffer;
		}

		[Serializable]
		public struct HardDiskInfo
		{
			public string ModuleNumber;

			public string Firmware;

			public string SerialNumber;

			public uint Capacity;
		}

		[StructLayout(LayoutKind.Sequential, Pack = 1)]
		internal struct GetVersionOutParams
		{
			public byte bVersion;

			public byte bRevision;

			public byte bReserved;

			public byte bIDEDeviceMap;

			public uint fCapabilities;

			[MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
			public uint[] dwReserved;
		}

		[StructLayout(LayoutKind.Sequential, Pack = 1)]
		internal struct IdeRegs
		{
			public byte bFeaturesReg;

			public byte bSectorCountReg;

			public byte bSectorNumberReg;

			public byte bCylLowReg;

			public byte bCylHighReg;

			public byte bDriveHeadReg;

			public byte bCommandReg;

			public byte bReserved;
		}

		[StructLayout(LayoutKind.Sequential, Pack = 1, Size = 512)]
		internal struct IdSector
		{
			public ushort wGenConfig;

			public ushort wNumCyls;

			public ushort wReserved;

			public ushort wNumHeads;

			public ushort wBytesPerTrack;

			public ushort wBytesPerSector;

			public ushort wSectorsPerTrack;

			[MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)]
			public ushort[] wVendorUnique;

			[MarshalAs(UnmanagedType.ByValArray, SizeConst = 20)]
			public byte[] sSerialNumber;

			public ushort wBufferType;

			public ushort wBufferSize;

			public ushort wECCSize;

			[MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
			public byte[] sFirmwareRev;

			[MarshalAs(UnmanagedType.ByValArray, SizeConst = 40)]
			public byte[] sModelNumber;

			public ushort wMoreVendorUnique;

			public ushort wDoubleWordIO;

			public ushort wCapabilities;

			public ushort wReserved1;

			public ushort wPIOTiming;

			public ushort wDMATiming;

			public ushort wBS;

			public ushort wNumCurrentCyls;

			public ushort wNumCurrentHeads;

			public ushort wNumCurrentSectorsPerTrack;

			public uint ulCurrentSectorCapacity;

			public ushort wMultSectorStuff;

			public uint ulTotalAddressableSectors;

			public ushort wSingleWordDMA;

			public ushort wMultiWordDMA;

			[MarshalAs(UnmanagedType.ByValArray, SizeConst = 128)]
			public byte[] bReserved;
		}

		public static readonly string TextCode = "Code";

		private string machine_code = "";

		private const uint DFP_GET_VERSION = 475264u;

		private const uint DFP_SEND_DRIVE_COMMAND = 508036u;

		private const uint DFP_RECEIVE_DRIVE_DATA = 508040u;

		private const uint GENERIC_READ = 2147483648u;

		private const uint GENERIC_WRITE = 1073741824u;

		private const uint FILE_SHARE_READ = 1u;

		private const uint FILE_SHARE_WRITE = 2u;

		private const uint CREATE_NEW = 1u;

		private const uint OPEN_EXISTING = 3u;

		public string FinalCode { get; private set; } = "";

		public bool IsReleaseVersion { get; set; } = false;

		public bool ContainsHardDiskInformation { get; set; } = true;

		private bool HasLoadByFile { get; set; } = false;

		public bool IsSoftTrial { get; set; } = false;

		public SoftAuthorize(bool UseAdmin = false, bool useHDD = true)
		{
			machine_code = GetInfo(UseAdmin, useHDD);
			base.LogHeaderText = "SoftAuthorize";
		}

		public string GetMachineCodeString()
		{
			return machine_code;
		}

		public override string ToSaveString()
		{
			JObject jObject = new JObject {
			{
				TextCode,
				new JValue(FinalCode)
			} };
			return jObject.ToString();
		}

		public override void LoadByString(string content)
		{
			JObject json = JObject.Parse(content);
			FinalCode = SoftBasic.GetValueFromJsonObject(json, TextCode, FinalCode);
			HasLoadByFile = true;
		}

		public override void SaveToFile()
		{
			SaveToFile((string m) => SoftSecurity.MD5Encrypt(m));
		}

		public override void LoadByFile()
		{
			LoadByFile((string m) => SoftSecurity.MD5Decrypt(m));
		}

		public bool CheckAuthorize(string code, Func<string, string> encrypt)
		{
			if (code != encrypt(GetMachineCodeString()))
			{
				return false;
			}
			FinalCode = code;
			SaveToFile();
			return true;
		}

		public bool IsAuthorizeSuccess(Func<string, string> encrypt)
		{
			if (IsReleaseVersion)
			{
				return true;
			}
			if (encrypt(GetMachineCodeString()) == FinalCode)
			{
				return true;
			}
			FinalCode = "";
			SaveToFile();
			return false;
		}

		public static string GetInfo(bool UseAdmin, bool useHDD = true)
		{
			string text = "";
			text = text + HWID.BIOS + "|";
			text = text + HWID.CPU + "|";
			if (useHDD)
			{
				text = text + HWID.HDD + "|";
			}
			text = text + HWID.BaseBoard + "|";
			if (HWID.IsServer)
			{
				text = text + HWID.SCSI + "|";
			}
			string environmentVariable = Environment.GetEnvironmentVariable("systemdrive");
			string text2 = "\"" + environmentVariable + "\"";
			ManagementObject managementObject = new ManagementObject("win32_logicaldisk.deviceid=" + text2);
			managementObject.Get();
			text += managementObject["VolumeSerialNumber"].ToString();
			text += "|";
			ManagementClass managementClass = new ManagementClass("Win32_ComputerSystemProduct");
			ManagementObjectCollection instances = managementClass.GetInstances();
			using (ManagementObjectCollection.ManagementObjectEnumerator managementObjectEnumerator = instances.GetEnumerator())
			{
				if (managementObjectEnumerator.MoveNext())
				{
					ManagementObject managementObject2 = (ManagementObject)managementObjectEnumerator.Current;
					text += (string)managementObject2.Properties["UUID"].Value;
				}
			}
			text += "|";
			if (UseAdmin)
			{
				WindowsIdentity current = WindowsIdentity.GetCurrent();
				WindowsPrincipal windowsPrincipal = new WindowsPrincipal(current);
				if (windowsPrincipal.IsInRole(WindowsBuiltInRole.Administrator))
				{
					text += GetHddInfo(0).SerialNumber;
				}
				else
				{
					ProcessStartInfo processStartInfo = new ProcessStartInfo();
					processStartInfo.FileName = Application.ExecutablePath;
					processStartInfo.Verb = "runas";
					Process.Start(processStartInfo);
					Application.Exit();
				}
			}
			SHA1CryptoServiceProvider sHA1CryptoServiceProvider = new SHA1CryptoServiceProvider();
			string text3 = SoftBasic.ByteToHexString(sHA1CryptoServiceProvider.ComputeHash(Encoding.Unicode.GetBytes(text)));
			return text3.Substring(0, 25);
		}

		private static string GetWMIIdent(string Class, string Property)
		{
			string result = "";
			ManagementObjectCollection instances = new ManagementClass(Class).GetInstances();
			foreach (ManagementBaseObject item in instances)
			{
				if ((result = item.GetPropertyValue(Property) as string) != "")
				{
					break;
				}
			}
			return result;
		}

		private static string GetWMIIdent(string Class, params string[] Propertys)
		{
			string ident = "";
			Array.ForEach(Propertys, delegate(string prop)
			{
				ident = ident + GetWMIIdent(Class, prop) + " ";
			});
			return ident;
		}

		public static HardDiskInfo GetHddInfo(byte driveIndex = 0)
		{
			return Environment.OSVersion.Platform switch
			{
				PlatformID.Win32Windows => GetHddInfoArrayx(driveIndex),
				PlatformID.Win32NT => GetHddInfoNT(driveIndex),
				PlatformID.Win32S => throw new NotSupportedException("Win32s is not supported."),
				PlatformID.WinCE => throw new NotSupportedException("WinCE is not supported."),
				_ => throw new NotSupportedException("Unknown Platform."),
			};
		}

		private static HardDiskInfo GetHardDiskInfo(IdSector phdinfo)
		{
			HardDiskInfo result = default(HardDiskInfo);
			ChangeByteOrder(phdinfo.sModelNumber);
			result.ModuleNumber = Encoding.ASCII.GetString(phdinfo.sModelNumber).Trim();
			ChangeByteOrder(phdinfo.sFirmwareRev);
			result.Firmware = Encoding.ASCII.GetString(phdinfo.sFirmwareRev).Trim();
			ChangeByteOrder(phdinfo.sSerialNumber);
			result.SerialNumber = Encoding.ASCII.GetString(phdinfo.sSerialNumber).Trim();
			result.Capacity = phdinfo.ulTotalAddressableSectors / 2u / 1024u;
			return result;
		}

		private static HardDiskInfo GetHddInfoArrayx(byte driveIndex)
		{
			GetVersionOutParams lpOutBuffer = default(GetVersionOutParams);
			SendCmdInParams lpInBuffer = default(SendCmdInParams);
			SendCmdOutParams lpOutBuffer2 = default(SendCmdOutParams);
			uint lpBytesReturned = 0u;
			IntPtr intPtr = CreateFile("＼＼.＼Smartvsd", FileAccess.ReadWrite, FileShare.ReadWrite, IntPtr.Zero, FileMode.Open, FileAttributes.Normal, IntPtr.Zero);
			if (intPtr == IntPtr.Zero)
			{
				throw new Exception("Open smartvsd.vxd failed.");
			}
			if (DeviceIoControl(intPtr, 475264u, IntPtr.Zero, 0u, ref lpOutBuffer, (uint)Marshal.SizeOf(lpOutBuffer), ref lpBytesReturned, IntPtr.Zero) == 0)
			{
				CloseHandle(intPtr);
				throw new Exception("DeviceIoControl failed:DFP_GET_VERSION");
			}
			if ((lpOutBuffer.fCapabilities & 1) == 0)
			{
				CloseHandle(intPtr);
				throw new Exception("Error: IDE identify command not supported.");
			}
			if (((uint)driveIndex & (true ? 1u : 0u)) != 0)
			{
				lpInBuffer.irDriveRegs.bDriveHeadReg = 176;
			}
			else
			{
				lpInBuffer.irDriveRegs.bDriveHeadReg = 160;
			}
			if ((lpOutBuffer.fCapabilities & (16 >> (int)driveIndex)) != 0)
			{
				CloseHandle(intPtr);
				throw new Exception($"Drive {driveIndex + 1} is a ATAPI device, we don’t detect it");
			}
			lpInBuffer.irDriveRegs.bCommandReg = 236;
			lpInBuffer.bDriveNumber = driveIndex;
			lpInBuffer.irDriveRegs.bSectorCountReg = 1;
			lpInBuffer.irDriveRegs.bSectorNumberReg = 1;
			lpInBuffer.cBufferSize = 512u;
			if (DeviceIoControl(intPtr, 508040u, ref lpInBuffer, (uint)Marshal.SizeOf(lpInBuffer), ref lpOutBuffer2, (uint)Marshal.SizeOf(lpOutBuffer2), ref lpBytesReturned, IntPtr.Zero) == 0)
			{
				CloseHandle(intPtr);
				throw new Exception("DeviceIoControl failed: DFP_RECEIVE_DRIVE_DATA");
			}
			CloseHandle(intPtr);
			return GetHardDiskInfo(lpOutBuffer2.bBuffer);
		}

		private static HardDiskInfo GetHddInfoNT(byte driveIndex)
		{
			GetVersionOutParams lpOutBuffer = default(GetVersionOutParams);
			SendCmdInParams lpInBuffer = default(SendCmdInParams);
			SendCmdOutParams lpOutBuffer2 = default(SendCmdOutParams);
			uint lpBytesReturned = 0u;
			IntPtr intPtr = CreateFile("\\\\.\\PhysicalDrive0", FileAccess.ReadWrite, FileShare.ReadWrite, IntPtr.Zero, FileMode.Open, FileAttributes.Normal, IntPtr.Zero);
			if (intPtr == IntPtr.Zero)
			{
				throw new Exception("CreateFile faild.");
			}
			if (DeviceIoControl(intPtr, 475264u, IntPtr.Zero, 0u, ref lpOutBuffer, (uint)Marshal.SizeOf(lpOutBuffer), ref lpBytesReturned, IntPtr.Zero) == 0)
			{
				CloseHandle(intPtr);
				throw new Exception($"Drive {driveIndex + 1} may not exists.");
			}
			if ((lpOutBuffer.fCapabilities & 1) == 0)
			{
				CloseHandle(intPtr);
				throw new Exception("Error: IDE identify command not supported.");
			}
			if (((uint)driveIndex & (true ? 1u : 0u)) != 0)
			{
				lpInBuffer.irDriveRegs.bDriveHeadReg = 176;
			}
			else
			{
				lpInBuffer.irDriveRegs.bDriveHeadReg = 160;
			}
			if ((lpOutBuffer.fCapabilities & (16 >> (int)driveIndex)) != 0)
			{
				CloseHandle(intPtr);
				throw new Exception($"Drive {driveIndex + 1} is a ATAPI device, we don’t detect it.");
			}
			lpInBuffer.irDriveRegs.bCommandReg = 236;
			lpInBuffer.bDriveNumber = driveIndex;
			lpInBuffer.irDriveRegs.bSectorCountReg = 1;
			lpInBuffer.irDriveRegs.bSectorNumberReg = 1;
			lpInBuffer.cBufferSize = 512u;
			if (DeviceIoControl(intPtr, 508040u, ref lpInBuffer, (uint)Marshal.SizeOf(lpInBuffer), ref lpOutBuffer2, (uint)Marshal.SizeOf(lpOutBuffer2), ref lpBytesReturned, IntPtr.Zero) == 0)
			{
				CloseHandle(intPtr);
				throw new Exception("DeviceIoControl failed: DFP_RECEIVE_DRIVE_DATA");
			}
			CloseHandle(intPtr);
			return GetHardDiskInfo(lpOutBuffer2.bBuffer);
		}

		private static void ChangeByteOrder(byte[] charArray)
		{
			for (int i = 0; i < charArray.Length; i += 2)
			{
				byte b = charArray[i];
				charArray[i] = charArray[i + 1];
				charArray[i + 1] = b;
			}
		}

		[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
		private static extern IntPtr CreateFile(string lpFileName, [MarshalAs(UnmanagedType.U4)] FileAccess dwDesiredAccess, [MarshalAs(UnmanagedType.U4)] FileShare dwShareMode, IntPtr lpSecurityAttributes, [MarshalAs(UnmanagedType.U4)] FileMode dwCreationDisposition, [MarshalAs(UnmanagedType.U4)] FileAttributes dwFlagsAndAttributes, IntPtr hTemplateFile);

		[DllImport("kernel32.dll", SetLastError = true)]
		private static extern int CloseHandle(IntPtr hObject);

		[DllImport("kernel32.dll", SetLastError = true)]
		private static extern int DeviceIoControl(IntPtr hDevice, uint dwIoControlCode, IntPtr lpInBuffer, uint nInBufferSize, ref GetVersionOutParams lpOutBuffer, uint nOutBufferSize, ref uint lpBytesReturned, [Out] IntPtr lpOverlapped);

		[DllImport("kernel32.dll", SetLastError = true)]
		private static extern int DeviceIoControl(IntPtr hDevice, uint dwIoControlCode, ref SendCmdInParams lpInBuffer, uint nInBufferSize, ref SendCmdOutParams lpOutBuffer, uint nOutBufferSize, ref uint lpBytesReturned, [Out] IntPtr lpOverlapped);
	}
}
