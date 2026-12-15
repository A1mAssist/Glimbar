using System;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace Glimbar.Windowing;

internal static class SystemCapabilities
{
	private const int _remoteSessionMetric = 4096;

	private const int _digitizerMetric = 94;

	private const int _maximumTouchesMetric = 95;

	private const int _touchMask = 128;

	public static string DescribeEnvironment()
	{
		Version version = Environment.OSVersion.Version;
		int digitizer = Win32NativeApi.GetSystemMetrics(_digitizerMetric);
		string touchSupport;
		if ((digitizer & _touchMask) != 0)
		{
			touchSupport = $"pen or touch 0x{digitizer:X}, {Win32NativeApi.GetSystemMetrics(_maximumTouchesMetric)} touches";
		}
		else
		{
			touchSupport = "no pen or touch";
		}
		return $"build {version.Build}.{ReadUpdateBuildRevision()}, {touchSupport}{((Win32NativeApi.GetSystemMetrics(_remoteSessionMetric) != 0) ? ", a remote session" : "")}";
	}

	private static int ReadUpdateBuildRevision()
	{
		try
		{
			return (Registry.GetValue("HKEY_LOCAL_MACHINE\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion", "UBR", 0) as int?).GetValueOrDefault();
		}
		catch (Exception exception) when (exception is SecurityException or IOException or UnauthorizedAccessException)
		{
			return 0;
		}
	}
}
