using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Glimbar.Platform.Interop;

internal static class HidDeviceService
{
	private struct DeviceInterfaceData
	{
		public int Size;

		public Guid InterfaceClassGuid;

		public int Flags;

		public nint Reserved;
	}

	private struct HidCapabilities
	{
		public ushort Usage;

		public ushort UsagePage;

		public ushort InputReportByteLength;

		public ushort OutputReportByteLength;

		public ushort FeatureReportByteLength;

		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
		public ushort[] Reserved;

		public ushort LinkCollectionNodes;

		public ushort InputButtonCaps;

		public ushort InputValueCaps;

		public ushort InputDataIndices;

		public ushort OutputButtonCaps;

		public ushort OutputValueCaps;

		public ushort OutputDataIndices;

		public ushort FeatureButtonCaps;

		public ushort FeatureValueCaps;

		public ushort FeatureDataIndices;
	}

	private const int RetryDelayMs = 60;

	private const int PresentDevices = 2;

	private const int DeviceInterfaces = 16;

	private const uint ShareRead = 1u;

	private const uint ShareWrite = 2u;

	private const uint OpenExisting = 3u;

	private const int HidSuccess = 1114112;

	public static List<HidInterface> EnumerateVendorInterfaces(string vendorId)
	{
		List<HidInterface> interfaces = new List<HidInterface>();
		HidDGetHidGuid(out var hidClassGuid);
		nint deviceInfoSet = SetupDiGetClassDevs(ref hidClassGuid, 0, 0, PresentDevices | DeviceInterfaces);
		if (deviceInfoSet == -1)
		{
			return interfaces;
		}
		try
		{
			string vendorPrefix = "vid_" + vendorId.ToLowerInvariant();
			int interfaceIndex = 0;
			while (true)
			{
				DeviceInterfaceData interfaceData = new DeviceInterfaceData
				{
					Size = Marshal.SizeOf<DeviceInterfaceData>()
				};
				if (!SetupDiEnumDeviceInterfaces(deviceInfoSet, 0, ref hidClassGuid, interfaceIndex, ref interfaceData))
				{
					break;
				}
				SetupDiGetDeviceInterfaceDetail(deviceInfoSet, ref interfaceData, 0, 0, out var detailSize, 0);
				if (detailSize > 0)
				{
					nint detailBuffer = Marshal.AllocHGlobal(detailSize);
					try
					{
						Marshal.WriteInt32(detailBuffer, (IntPtr.Size == 8) ? 8 : 6);
						if (SetupDiGetDeviceInterfaceDetail(deviceInfoSet, ref interfaceData, detailBuffer, detailSize, out var _, 0))
						{
							string devicePath = Marshal.PtrToStringUni(detailBuffer + 4) ?? "";
							if (devicePath.Contains(vendorPrefix, StringComparison.OrdinalIgnoreCase) &&
								ReadInterface(devicePath) is HidInterface device)
							{
								interfaces.Add(device);
							}
						}
					}
					finally
					{
						Marshal.FreeHGlobal(detailBuffer);
					}
				}
				interfaceIndex++;
			}
			return interfaces;
		}
		finally
		{
			SetupDiDestroyDeviceInfoList(deviceInfoSet);
		}
	}

	private static HidInterface? ReadInterface(string devicePath)
	{
		using SafeFileHandle safeFileHandle = OpenDevice(devicePath);
		if (safeFileHandle.IsInvalid)
		{
			return null;
		}
		if (!HidDGetPreparsedData(safeFileHandle, out var preparsedData))
		{
			return null;
		}
		try
		{
			if (HidPGetCaps(preparsedData, out var capabilities) != HidSuccess)
			{
				return null;
			}
			char[] productBuffer = new char[127];
			string productName = (HidDGetProductString(safeFileHandle, productBuffer, productBuffer.Length * 2) ? new string(productBuffer).TrimEnd('\0') : "");
			return new HidInterface(devicePath, capabilities.UsagePage, capabilities.Usage, capabilities.FeatureReportByteLength, productName, capabilities.InputReportByteLength);
		}
		finally
		{
			HidDFreePreparsedData(preparsedData);
		}
	}

	public static bool TryExchangeFeatureReport(string devicePath, byte[] requestReport, byte[] responseReport)
	{
		using SafeFileHandle safeFileHandle = OpenDevice(devicePath);
		if (safeFileHandle.IsInvalid)
		{
			return false;
		}
		if (!HidDSetFeature(safeFileHandle, requestReport, requestReport.Length))
		{
			return false;
		}
		Thread.Sleep(RetryDelayMs);
		return HidDGetFeature(safeFileHandle, responseReport, responseReport.Length);
	}

	public static bool TryReadFeatureReport(string devicePath, byte[] report)
	{
		using SafeFileHandle safeFileHandle = OpenDevice(devicePath);
		return !safeFileHandle.IsInvalid && HidDGetFeature(safeFileHandle, report, report.Length);
	}

	private static SafeFileHandle OpenDevice(string devicePath)
	{
		return CreateFileW(devicePath, 0u, ShareRead | ShareWrite, 0, OpenExisting, 0u, 0);
	}

	[DllImport("hid.dll", EntryPoint = "HidD_GetHidGuid")]
	private static extern void HidDGetHidGuid(out Guid guid);

	[DllImport("hid.dll", EntryPoint = "HidD_GetPreparsedData")]
	private static extern bool HidDGetPreparsedData(SafeFileHandle device, out nint preparsedData);

	[DllImport("hid.dll", EntryPoint = "HidD_FreePreparsedData")]
	private static extern bool HidDFreePreparsedData(nint preparsedData);

	[DllImport("hid.dll", EntryPoint = "HidP_GetCaps")]
	private static extern int HidPGetCaps(nint preparsedData, out HidCapabilities capabilities);

	[DllImport("hid.dll", EntryPoint = "HidD_SetFeature", SetLastError = true)]
	private static extern bool HidDSetFeature(SafeFileHandle device, byte[] buffer, int bufferLength);

	[DllImport("hid.dll", EntryPoint = "HidD_GetFeature", SetLastError = true)]
	private static extern bool HidDGetFeature(SafeFileHandle device, byte[] buffer, int bufferLength);

	[DllImport("hid.dll", CharSet = CharSet.Unicode, EntryPoint = "HidD_GetProductString")]
	private static extern bool HidDGetProductString(SafeFileHandle device, char[] buffer, int bufferLength);

	[DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetClassDevs")]
	private static extern nint SetupDiGetClassDevs(ref Guid classGuid, nint enumerator, nint parentHwnd, int flags);

	[DllImport("setupapi.dll", EntryPoint = "SetupDiEnumDeviceInterfaces", SetLastError = true)]
	private static extern bool SetupDiEnumDeviceInterfaces(nint deviceInfoSet, nint deviceInfoData, ref Guid interfaceClassGuid, int memberIndex, ref DeviceInterfaceData interfaceData);

	[DllImport("setupapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetDeviceInterfaceDetail", SetLastError = true)]
	private static extern bool SetupDiGetDeviceInterfaceDetail(nint deviceInfoSet, ref DeviceInterfaceData interfaceData, nint detailData, int detailDataSize, out int requiredSize, nint deviceInfoData);

	[DllImport("setupapi.dll", EntryPoint = "SetupDiDestroyDeviceInfoList")]
	private static extern bool SetupDiDestroyDeviceInfoList(nint deviceInfoSet);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateFileW", SetLastError = true)]
	private static extern SafeFileHandle CreateFileW(string fileName, uint desiredAccess, uint shareMode, nint securityAttributes, uint creationDisposition, uint flagsAndAttributes, nint templateFile);
}
