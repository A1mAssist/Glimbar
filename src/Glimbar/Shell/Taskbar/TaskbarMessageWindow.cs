using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;

namespace Glimbar.Shell.Taskbar;

internal static class TaskbarMessageWindow
{
	private delegate bool EnumWindowsProc(nint windowHandle, nint lParam);

	private static readonly uint _taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");

	public static int NotifyTaskbarWindows(IEnumerable<nint> windows)
	{
		int notifiedCount = 0;
		foreach (nint windowHandle in windows.Distinct())
		{
			if (windowHandle != 0 && IsWindow(windowHandle) && SendNotifyMessage(windowHandle, _taskbarCreatedMessage, 0, 0))
			{
				notifiedCount++;
			}
		}
		return notifiedCount;
	}

	public static bool NotifyWindowIfTray(nint hwnd)
	{
		if (hwnd == 0 || !IsWindow(hwnd))
		{
			return false;
		}
		return !IsLivelyMessageWindow(hwnd, new StringBuilder(256)) && SendNotifyMessage(hwnd, _taskbarCreatedMessage, 0, 0);
	}

	private static bool IsLivelyMessageWindow(nint hwnd, StringBuilder buffer)
	{
		buffer.Clear();
		if (GetClassName(hwnd, buffer, buffer.Capacity) <= 0) return false;
		string className = buffer.ToString();
		if (!TrayLookPolicy.IsLivelyWindowClass(className)) return false;
		buffer.Clear();
		return WindowTitleReader.Read(hwnd, buffer) > 0 && TrayLookPolicy.IsLivelyMessageWindow(className, buffer.ToString());
	}

	public static int BroadcastTaskbarCreated() => NotifyTaskbarWindows(GetBroadcastRecipients());

	internal static List<nint> GetBroadcastRecipients()
	{
		List<nint> recipients = new List<nint>();
		StringBuilder buffer = new StringBuilder(256);
		EnumWindows((nint windowHandle, nint callbackData) =>
		{
			buffer.Clear();
			if (GetClassName(windowHandle, buffer, buffer.Capacity) > 0 && buffer.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
			{
				return true;
			}
			if (!IsLivelyMessageWindow(windowHandle, buffer))
			{
				recipients.Add(windowHandle);
			}
			return true;
		}, 0);
		return recipients;
	}

	public static bool HasLivelyWindow()
	{
		bool found = false;
		StringBuilder className = new StringBuilder(256);
		nint windowHandle = FindWindowEx(0, 0, null, "Lively WndProc");
		while (windowHandle != 0 && !found)
		{
			className.Clear();
			GetClassName(windowHandle, className, className.Capacity);
			found = TrayLookPolicy.IsLivelyMessageWindow(className.ToString(), "Lively WndProc");
			windowHandle = FindWindowEx(0, windowHandle, null, "Lively WndProc");
		}
		return found;
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowExW")]
	private static extern nint FindWindowEx(nint parent, nint after, string? className, string? windowName);

	[DllImport("user32.dll", EntryPoint = "EnumWindows")]
	private static extern bool EnumWindows(EnumWindowsProc callback, nint lParam);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")]
	private static extern int GetClassName(nint hwnd, StringBuilder className, int maxCount);

	[DllImport("user32.dll", EntryPoint = "IsWindow")]
	private static extern bool IsWindow(nint hwnd);

	[DllImport("user32.dll", EntryPoint = "SendNotifyMessage")]
	private static extern bool SendNotifyMessage(nint hwnd, uint message, nint wParam, nint lParam);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegisterWindowMessage")]
	private static extern uint RegisterWindowMessage(string message);
}
