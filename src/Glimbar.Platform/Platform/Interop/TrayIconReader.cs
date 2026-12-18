using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Glimbar.Windowing;

namespace Glimbar.Platform.Interop;

internal sealed class TrayIconReader : IDisposable
{
	private const uint TrayId = 1u;

	private static readonly Guid TrayIconId = new("678f9931-cf9c-4ab8-baf6-4f457ddb2f14");

	private Win32NativeApi.NotifyIconData _iconData;

	private nint _icon;

	private bool _registered;

	public static readonly uint TaskbarCreatedMessage = Win32NativeApi.RegisterWindowMessage("TaskbarCreated");

	private const uint AbortIfHung = 2u;

	private const uint ToolbarTimeoutMs = 50u;

	public void RegisterIcon(nint ownerHwnd, string tooltip, uint dpi)
	{
		_icon = LoadTrayIcon(dpi);
		_iconData = new Win32NativeApi.NotifyIconData
		{
			Size = (uint)Marshal.SizeOf<Win32NativeApi.NotifyIconData>(),
			Window = ownerHwnd,
			Id = TrayId,
			Flags = 39u,
			CallbackMessage = 32770u,
			Icon = _icon,
			Tooltip = tooltip,
			BalloonText = string.Empty,
			BalloonTitle = string.Empty,
			IconGuid = TrayIconId
		};
		_registered = TryAddIcon();
		if (!_registered)
		{
			Win32NativeApi.ShellNotifyIcon(2u, ref _iconData);
			_registered = TryAddIcon();
		}
		if (!_registered)
		{
			_iconData.Flags &= 4294967263u;
			_iconData.IconGuid = Guid.Empty;
			_registered = TryAddIcon();
		}
		SweepTrayToolbars();
	}

	private bool TryAddIcon()
	{
		nint iconCopy = Win32NativeApi.CopyIcon(_icon);
		_iconData.Icon = ((iconCopy != 0) ? iconCopy : _icon);
		try
		{
			return Win32NativeApi.ShellNotifyIcon(0u, ref _iconData);
		}
		finally
		{
			_iconData.Icon = _icon;
			if (iconCopy != 0)
			{
				Win32NativeApi.DestroyIcon(iconCopy);
			}
		}
	}

	public static void SweepTrayToolbars()
	{
		try
		{
			nint taskbar = Win32NativeApi.FindWindowEx(0, 0, "Shell_TrayWnd", null);
			nint notificationArea = ((taskbar == 0) ? 0 : Win32NativeApi.FindWindowEx(taskbar, 0, "TrayNotifyWnd", null));
			nint pager = ((notificationArea == 0) ? 0 : Win32NativeApi.FindWindowEx(notificationArea, 0, "SysPager", null));
			SweepToolbar((pager == 0) ? 0 : Win32NativeApi.FindWindowEx(pager, 0, "ToolbarWindow32", null));
			nint overflowWindow = Win32NativeApi.FindWindowEx(0, 0, "NotifyIconOverflowWindow", null);
			SweepToolbar((overflowWindow == 0) ? 0 : Win32NativeApi.FindWindowEx(overflowWindow, 0, "ToolbarWindow32", null));
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Tray sweep failed: " + exception.Message);
		}
	}

	private static void SweepToolbar(nint toolbarHwnd)
	{
		if (toolbarHwnd == 0 || !Win32NativeApi.GetWindowRect(toolbarHwnd, out NativeRect bounds))
		{
			return;
		}
		for (int index = 4; index < bounds.Height; index += 8)
		{
			for (int loopIndex = 4; loopIndex < bounds.Width; loopIndex += 8)
			{
				if (SendMessageTimeoutW(toolbarHwnd, 512u, 0, (index << 16) | (loopIndex & 0xFFFF), AbortIfHung, ToolbarTimeoutMs, out var _) == 0)
				{
					return;
				}
			}
		}
	}

	[DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)]
	private static extern nint SendMessageTimeoutW(nint hwnd, uint msg, nint wParam, nint lParam, uint flags, uint timeout, out nint result);

	public void ReRegisterIcon()
	{
		if (_icon != 0)
		{
			_registered = TryAddIcon();
		}
	}

	public void SetTooltip(string tooltip)
	{
		if (_registered)
		{
			_iconData.Tooltip = tooltip;
			uint guidFlag = ((_iconData.IconGuid != Guid.Empty) ? 32u : 0u);
			uint previousFlags = _iconData.Flags;
			_iconData.Flags = 4 | guidFlag;
			Win32NativeApi.ShellNotifyIcon(1u, ref _iconData);
			_iconData.Flags = previousFlags;
		}
	}

	public static int ShowContextMenu(nint ownerHwnd, IReadOnlyList<TrayMenuItem> items)
	{
		nint menu = Win32NativeApi.CreatePopupMenu();
		if (menu == 0)
		{
			return 0;
		}
		try
		{
			foreach (TrayMenuItem item in items)
			{
				if (item.IsSeparator)
				{
					Win32NativeApi.AppendMenu(menu, 2048u, 0u, null);
					continue;
				}
				uint itemFlags = (item.Checked ? 8u : 0u) | (item.Enabled ? 0u : 1u);
				Win32NativeApi.AppendMenu(menu, itemFlags, (nuint)item.Id, item.Text);
			}
			Win32NativeApi.GetCursorPos(out PixelPoint cursorPosition);
			Win32NativeApi.SetForegroundWindow(ownerHwnd);
			return Win32NativeApi.TrackPopupMenu(menu, 258u, cursorPosition.X, cursorPosition.Y, 0, ownerHwnd, 0);
		}
		finally
		{
			Win32NativeApi.DestroyMenu(menu);
		}
	}

	private static nint LoadTrayIcon(uint dpi)
	{
		try
		{
			if (Environment.ProcessPath is not { } path) return 0;
			int pixels = Math.Max(16, (int)MathF.Round(16f * dpi / 96f));
			// Request the actual tray size, including the pixel-fitted 16 and 20 px variants.
			if (PrivateExtractIcons(path, 0, pixels, pixels, out nint icon, out _, 1u, 0u) != 0 && icon != 0) return icon;
			PlatformLog.Log("Tray icon: the exe has no icon to show");
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Tray icon: " + exception.Message);
		}
		return 0;
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "PrivateExtractIconsW", SetLastError = true)]
	private static extern uint PrivateExtractIcons(string filePath, int iconIndex, int width, int height, out nint icon, out uint iconId, uint iconCount, uint flags);

	public void UpdateDpi(uint dpi)
	{
		if (_icon == 0) return;
		nint replacement = LoadTrayIcon(dpi);
		if (replacement == 0) return;
		var updated = _iconData;
		updated.Icon = replacement;
		if (_registered && !Win32NativeApi.ShellNotifyIcon(1u, ref updated))
		{
			Win32NativeApi.DestroyIcon(replacement);
			return;
		}
		Win32NativeApi.DestroyIcon(_icon);
		_iconData.Icon = _icon = replacement;
	}

	public void Dispose()
	{
		if (_registered)
		{
			Win32NativeApi.ShellNotifyIcon(2u, ref _iconData);
			_registered = false;
		}
		if (_icon != 0)
		{
			Win32NativeApi.DestroyIcon(_icon);
			_icon = 0;
		}
	}
}
