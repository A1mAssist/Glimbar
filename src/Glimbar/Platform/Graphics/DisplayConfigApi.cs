using System;
using System.Runtime.InteropServices;
using Glimbar.App;
using Glimbar.Core.UiSupport;

namespace Glimbar.Platform.Graphics;

internal static class DisplayConfigApi
{
	public struct NativeLuid
	{
		public uint LowPart;

		public int HighPart;
	}

	private struct DisplayConfigPathInfo
	{
		public DisplayConfigPathInfo() { }

		public NativeLuid SourceAdapterId = default;

		public uint SourceId = default;

		public uint SourceModeInfoIndex = default;

		public uint SourceStatusFlags = default;

		public NativeLuid TargetAdapterId = default;

		public uint TargetId = default;

		public uint TargetModeInfoIndex = default;

		public uint OutputTechnology = default;

		public uint Rotation = default;

		public uint Scaling = default;

		public uint RefreshRateNumerator = default;

		public uint RefreshRateDenominator = default;

		public uint ScanLineOrdering = default;

		public int TargetAvailable = default;

		public uint TargetStatusFlags = default;

		public uint PathFlags = default;
	}

	[StructLayout(LayoutKind.Sequential, Size = 64)]
	private struct DisplayConfigModeInfo
	{
		public uint InfoType;

		public uint Id;

		public NativeLuid AdapterId;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct DisplayConfigSourceDeviceName
	{
		public uint Type;

		public uint Size;

		public NativeLuid AdapterId;

		public uint SourceId;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
		public string ViewGdiDeviceName;
	}

	private const uint QueryOnlyActivePaths = 2u;

	private const uint GetSourceNameRequest = 1u;

	public static string? GetBuiltInDisplayDeviceName()
	{
		try
		{
			if (GetDisplayConfigBufferSizes(2u, out var pathCount, out var modeCount) != 0 || pathCount == 0)
			{
				return null;
			}
			DisplayConfigPathInfo[] paths = new DisplayConfigPathInfo[pathCount];
			DisplayConfigModeInfo[] modes = new DisplayConfigModeInfo[modeCount];
			if (QueryDisplayConfig(2u, ref pathCount, paths, ref modeCount, modes, 0) != 0)
			{
				return null;
			}
			for (int index = 0; index < pathCount; index++)
			{
				if (SwapchainFormatSupport.IsSupportedFormat(paths[index].OutputTechnology))
				{
					DisplayConfigSourceDeviceName sourceName = new DisplayConfigSourceDeviceName
					{
						Type = 1u,
						Size = (uint)Marshal.SizeOf<DisplayConfigSourceDeviceName>(),
						AdapterId = paths[index].SourceAdapterId,
						SourceId = paths[index].SourceId
					};
					if (DisplayConfigGetDeviceInfo(ref sourceName) == 0 && !string.IsNullOrEmpty(sourceName.ViewGdiDeviceName))
					{
						return sourceName.ViewGdiDeviceName;
					}
				}
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Built-in screen: " + exception.Message);
		}
		return null;
	}

	[DllImport("user32.dll", EntryPoint = "GetDisplayConfigBufferSizes")]
	private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

	[DllImport("user32.dll", EntryPoint = "QueryDisplayConfig")]
	private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] DisplayConfigPathInfo[] paths, ref uint modeCount, [Out] DisplayConfigModeInfo[] modes, nint currentTopology);

	[DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")]
	private static extern int DisplayConfigGetDeviceInfo(ref DisplayConfigSourceDeviceName deviceInfo);
}
