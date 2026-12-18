using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Glimbar.Core.Security;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Platform.Graphics;

internal static class ScreenshotSessionDetector
{
	private const long Topmost = 0x8;
	private const long Layered = 0x80000;
	private const long Caption = 0x00C00000;
	private const long ThickFrame = 0x00040000;
	private const int DwmCloakedAttribute = 14;
	private const uint MonitorDefaultToNearest = 2;
	private const int CoverageTolerance = 2;
	private static readonly long ScanIntervalTicks = Stopwatch.Frequency / 5;
	private static readonly string _windowsDirectoryPrefix =
		Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.Windows)).TrimEnd(Path.DirectorySeparatorChar)
		+ Path.DirectorySeparatorChar;
	private static long _lastScanTicks;
	private static bool _lastActive;
	private static string _lastDescription = "";

	public static bool TryGetActive(bool force, out string description)
	{
		long timestamp = Stopwatch.GetTimestamp();
		if (!force && timestamp - _lastScanTicks < ScanIntervalTicks)
		{
			description = _lastDescription;
			return _lastActive;
		}
		_lastScanTicks = timestamp;
		_lastActive = TryFindActive(out _lastDescription);
		description = _lastDescription;
		return _lastActive;
	}

	private static bool TryFindActive(out string description)
	{
		nint foregroundWindow = Win32NativeApi.GetForegroundWindow();
		if (foregroundWindow == 0)
		{
			description = "";
			return false;
		}
		string foregroundProcess = ProcessNameForWindow(foregroundWindow);
		string foundDescription = "";
		Win32NativeApi.EnumWindows((nint hwnd, nint _) =>
		{
			if (!IsOverlayCandidate(hwnd, out long extendedStyle, out uint processId))
			{
				return true;
			}
			string processName = ProcessNameForProcess(processId);
			if (processName.Length == 0)
			{
				return true;
			}
			bool foregroundProcessMatch = hwnd == foregroundWindow
				|| (foregroundProcess.Length > 0 && string.Equals(processName, foregroundProcess, StringComparison.OrdinalIgnoreCase));
			if (!foregroundProcessMatch)
			{
				return true;
			}
			string imagePath = GameProcessDetector.QueryProcessImagePath((int)processId);
			bool knownTool = ScreenshotToolDetector.IsCaptureOverlayProcess(processName);
			if (!knownTool && ((extendedStyle & Layered) == 0 || IsWindowsSystemPath(imagePath)))
			{
				return true;
			}
			Win32NativeApi.GetWindowRect(hwnd, out NativeRect bounds);
			foundDescription = $"{processName} (PID {processId}) class {ReadClassName(hwnd)} at " +
				$"({bounds.Left},{bounds.Top})-({bounds.Right},{bounds.Bottom})";
			return false;
		}, 0);
		description = foundDescription;
		return foundDescription.Length > 0;
	}

	private static bool IsOverlayCandidate(nint hwnd, out long extendedStyle, out uint processId)
	{
		extendedStyle = 0;
		processId = 0;
		if (hwnd == 0 || !Win32NativeApi.IsWindowVisible(hwnd) || Win32NativeApi.IsIconic(hwnd))
		{
			return false;
		}
		extendedStyle = (long)Win32NativeApi.GetWindowLongPtr(hwnd, -20);
		if ((extendedStyle & Topmost) == 0)
		{
			return false;
		}
		long windowStyle = (long)Win32NativeApi.GetWindowLongPtr(hwnd, -16);
		if ((windowStyle & (Caption | ThickFrame)) != 0)
		{
			return false;
		}
		if (Win32NativeApi.DwmGetWindowAttribute(hwnd, DwmCloakedAttribute, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
		{
			return false;
		}
		Win32NativeApi.GetWindowThreadProcessId(hwnd, out processId);
		if (processId == 0 || processId == (uint)Environment.ProcessId)
		{
			return false;
		}
		return Win32NativeApi.GetWindowRect(hwnd, out NativeRect bounds)
			&& bounds.Width > 0 && bounds.Height > 0 && CoversMonitor(hwnd, in bounds);
	}

	private static bool CoversMonitor(nint hwnd, in NativeRect bounds)
	{
		nint monitor = Win32NativeApi.MonitorFromWindow(hwnd, MonitorDefaultToNearest);
		if (monitor == 0)
		{
			return false;
		}
		MonitorInfo info = new()
		{
			Size = (uint)Marshal.SizeOf<MonitorInfo>()
		};
		if (!Win32NativeApi.GetMonitorInfo(monitor, ref info))
		{
			return false;
		}
		NativeRect screen = info.Bounds;
		return bounds.Left <= screen.Left + CoverageTolerance && bounds.Top <= screen.Top + CoverageTolerance
			&& bounds.Right >= screen.Right - CoverageTolerance && bounds.Bottom >= screen.Bottom - CoverageTolerance;
	}

	private static string ProcessNameForWindow(nint hwnd)
	{
		Win32NativeApi.GetWindowThreadProcessId(hwnd, out uint processId);
		return processId == 0 ? "" : ProcessNameForProcess(processId);
	}

	private static string ProcessNameForProcess(uint processId)
	{
		string imagePath = GameProcessDetector.QueryProcessImagePath((int)processId);
		if (imagePath.Length > 0)
		{
			return Path.GetFileNameWithoutExtension(imagePath);
		}
		try
		{
			using Process process = Process.GetProcessById((int)processId);
			return process.ProcessName;
		}
		catch (Exception exception) when (exception is ArgumentException or InvalidOperationException
			or System.ComponentModel.Win32Exception or NotSupportedException or UnauthorizedAccessException)
		{
			return "";
		}
	}

	private static bool IsWindowsSystemPath(string imagePath)
	{
		return imagePath.Length == 0 || imagePath.StartsWith(_windowsDirectoryPrefix, StringComparison.OrdinalIgnoreCase);
	}

	private static string ReadClassName(nint hwnd)
	{
		char[] buffer = new char[128];
		int length = Win32NativeApi.GetClassName(hwnd, buffer, buffer.Length);
		return length > 0 ? new string(buffer, 0, length) : "";
	}
}
