using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace Glimbar.Platform.Graphics;

internal static class DeviceNodePathResolver
{
	private const int MaxDeviceNodes = 32;

	private const int DeviceIdBufferLength = 201;

	public static IReadOnlyList<string> GetDeviceIdChain(string deviceId)
	{
		List<string> deviceIds = new List<string>();
		if (deviceId.Length == 0 || CmLocateDevNodeW(out var deviceInstance, deviceId, 0u) != 0)
		{
			return deviceIds;
		}
		StringBuilder buffer = new StringBuilder(DeviceIdBufferLength);
		while (CmGetDeviceIdW(deviceInstance, buffer.Clear(), DeviceIdBufferLength, 0u) == 0)
		{
			deviceIds.Add(buffer.ToString());
			if (deviceIds.Count >= MaxDeviceNodes || CmGetParent(out deviceInstance, deviceInstance, 0u) != 0)
			{
				break;
			}
		}
		return deviceIds;
	}

	[DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Locate_DevNodeW", ExactSpelling = true)]
	private static extern int CmLocateDevNodeW(out uint deviceInstance, string deviceId, uint flags);

	[DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Parent", ExactSpelling = true)]
	private static extern int CmGetParent(out uint parentDeviceInstance, uint deviceInstance, uint flags);

	[DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_IDW", ExactSpelling = true)]
	private static extern int CmGetDeviceIdW(uint deviceInstance, StringBuilder buffer, int bufferLength, uint flags);
}
