using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Glimbar.Core.Common;
using Glimbar.Windowing;
using Glimbar.Core.Wallpaper;
using Glimbar.Shell.Taskbar;
using Glimbar.Platform.Interop;

namespace Glimbar.App;

internal sealed class WallpaperWindow : IDisposable
{
	private const string WindowClassName = "Glimbar.Wallpaper";

	private const uint ProgmanMessageTimeoutMs = 1000u;

	private static readonly WindowProc WindowCallback = WindowProcedure;

	private static bool _registered;

	public nint Handle { get; private set; }

	public ScreenRect Screen { get; private set; }

	private nint _parent;

	private nint _insertAfter;

	private static bool _loggedMissingLayer;

	private static int _hiddenTestParentsRemaining = (int.TryParse(Environment.GetEnvironmentVariable("GLIMBAR_WALL_TEST_HIDDEN"), out var result) ? result : 0);

	public bool IsWindowValid()
	{
		if (Handle != 0 && ShellWin32Interop.IsWindow(Handle))
		{
			return ShellWin32Interop.IsWindow(_parent);
		}
		return false;
	}

	private WallpaperWindow()
	{
	}

	public static WallpaperWindow? TryCreate(ScreenRect screenBounds)
	{
		var (parentWindow, insertAfter) = TryCreateTestParent() ?? FindDesktopLayer();
		if (parentWindow == 0)
		{
			LogMissingDesktopLayer();
			return null;
		}
		EnsureWindowClass();
		nint wallpaperHandle = Win32NativeApi.CreateWindowEx(136839328u, "Glimbar.Wallpaper", "Glimbar wallpaper", 2147483648u, screenBounds.Left, screenBounds.Top, screenBounds.Width, screenBounds.Height, 0, 0, Win32NativeApi.GetModuleHandle(null), 0);
		if (wallpaperHandle == 0)
		{
			AppLogger.Log($"Live wallpaper: CreateWindowEx failed ({Marshal.GetLastWin32Error()})");
			return null;
		}
		Win32NativeApi.SetLayeredWindowAttributes(wallpaperHandle, 0u, byte.MaxValue, 2u);
		Win32NativeApi.SetWindowLongPtr(wallpaperHandle, -16, 1140850688);
		if (ShellWin32Interop.SetParent(wallpaperHandle, parentWindow) == 0 && Marshal.GetLastWin32Error() != 0)
		{
			AppLogger.Log($"Live wallpaper: SetParent failed ({Marshal.GetLastWin32Error()})");
			Win32NativeApi.DestroyWindow(wallpaperHandle);
			return null;
		}
		WallpaperWindow wallpaperWindow = new WallpaperWindow();
		wallpaperWindow.Handle = wallpaperHandle;
		wallpaperWindow._parent = parentWindow;
		wallpaperWindow._insertAfter = insertAfter;
		wallpaperWindow.SetScreenRect(screenBounds);
		return wallpaperWindow;
	}

	private static void LogMissingDesktopLayer()
	{
		if (!_loggedMissingLayer)
		{
			_loggedMissingLayer = true;
			nint progman = Win32NativeApi.FindWindowEx(0, 0, "Progman", null);
			bool hasDesktopView = progman != 0 && Win32NativeApi.FindWindowEx(progman, 0, "SHELLDLL_DefView", null) != 0;
			bool hasWallpaperLayer = progman != 0 && Win32NativeApi.FindWindowEx(progman, 0, "WorkerW", null) != 0;
			int workerCount = 0;
			nint workerWindow = 0;
			while ((workerWindow = Win32NativeApi.FindWindowEx(0, workerWindow, "WorkerW", null)) != 0 && workerCount < 64)
			{
				workerCount++;
			}
			AppLogger.Log($"Live wallpaper: no place behind the desktop icons (Progman {((progman != 0) ? "found" : "missing")}, icons in it {hasDesktopView}, wallpaper layer in it {hasWallpaperLayer}, top-level WorkerW windows {workerCount})");
		}
	}

	public void SetScreenRect(ScreenRect screenBounds)
	{
		Screen = screenBounds;
		PixelPoint origin = new PixelPoint
		{
			X = screenBounds.Left,
			Y = screenBounds.Top
		};
		Win32NativeApi.ScreenToClient(_parent, ref origin);
		Win32NativeApi.SetWindowPos(Handle, _insertAfter, origin.X, origin.Y, screenBounds.Width, screenBounds.Height, 16u);
	}

	public LayerPlace GetLayerPlacement()
	{
		List<LayerWindow>? workerLayers = null;
		nint childWindow = 0;
		nint inspectedCount = 0;
		while ((childWindow = Win32NativeApi.FindWindowEx(_parent, childWindow, null, null)) != 0 && childWindow != Handle && inspectedCount < 64)
		{
			if (GetWindowClassName(childWindow) == "WorkerW")
			{
				(workerLayers ?? (workerLayers = new List<LayerWindow>())).Add(DescribeLayer(childWindow));
			}
			inspectedCount++;
		}
		return LayerVisibility.ResolvePlacement(Win32NativeApi.IsWindowVisible(Handle), DescribeLayer(_parent), workerLayers ?? new List<LayerWindow>(), GetPrimaryScreenBounds());
	}

	public bool TryReparent()
	{
		var (parentWindow, insertAfter) = FindDesktopLayer();
		if (parentWindow == 0 || parentWindow == _parent)
		{
			return false;
		}
		if (ShellWin32Interop.SetParent(Handle, parentWindow) == 0 && Marshal.GetLastWin32Error() != 0)
		{
			AppLogger.Log($"Live wallpaper: SetParent failed ({Marshal.GetLastWin32Error()})");
			return false;
		}
		_parent = parentWindow;
		_insertAfter = insertAfter;
		SetScreenRect(Screen);
		ShowBehindIcons();
		return true;
	}

	public void RestoreZOrder()
	{
		if (_insertAfter != 0)
		{
			_insertAfter = Win32NativeApi.FindWindowEx(_parent, 0, "SHELLDLL_DefView", null);
		}
		ShowBehindIcons();
	}

	private static LayerWindow DescribeLayer(nint windowHandle)
	{
		if (!Win32NativeApi.GetWindowRect(windowHandle, out NativeRect bounds))
		{
			return default;
		}
		return new LayerWindow(Win32NativeApi.IsWindowVisible(windowHandle), new ScreenRect(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom));
	}

	private static string GetWindowClassName(nint windowHandle)
	{
		char[] array = new char[32];
		return new string(array, 0, Math.Max(0, Win32NativeApi.GetClassName(windowHandle, array, array.Length)));
	}

	private static (nint Parent, nint Below)? TryCreateTestParent()
	{
		if (_hiddenTestParentsRemaining <= 0)
		{
			return null;
		}
		_hiddenTestParentsRemaining--;
		EnsureWindowClass();
		return (Win32NativeApi.CreateWindowEx(128u, "Glimbar.Wallpaper", "Glimbar hidden place (test)", 2147483648u, 0, 0, 1920, 1080, 0, 0, Win32NativeApi.GetModuleHandle(null), 0), 0);
	}

	public void ShowBehindIcons()
	{
		Win32NativeApi.SetWindowPos(Handle, _insertAfter, 0, 0, 0, 0, 83u);
	}

	private static (nint Parent, nint Below) FindDesktopLayer()
	{
		nint progman = Win32NativeApi.FindWindowEx(0, 0, "Progman", null);
		if (progman == 0)
		{
			return (Parent: 0, Below: 0);
		}
		ShellWin32Interop.SendMessageTimeoutW(progman, 1324u, 13, 1, 0u, 1000u, out var _);
		nint desktopView = Win32NativeApi.FindWindowEx(progman, 0, "SHELLDLL_DefView", null);
		if (desktopView != 0 && Win32NativeApi.FindWindowEx(progman, 0, "WorkerW", null) != 0)
		{
			return (Parent: progman, Below: desktopView);
		}
		nint desktopHost = 0;
		Win32NativeApi.EnumWindows((nint hwnd, nint lParam) =>
		{
			if (Win32NativeApi.FindWindowEx(hwnd, 0, "SHELLDLL_DefView", null) == 0)
			{
				return true;
			}
			desktopHost = hwnd;
			return false;
		}, 0);
		if (desktopHost == 0)
		{
			return (Parent: 0, Below: 0);
		}
		List<nint> workerWindows = new List<nint>();
		nint workerWindow = desktopHost;
		while ((workerWindow = Win32NativeApi.FindWindowEx(0, workerWindow, "WorkerW", null)) != 0 && workerWindows.Count < 64)
		{
			workerWindows.Add(workerWindow);
		}
		List<LayerWindow> layers = new List<LayerWindow>();
		layers.AddRange(workerWindows.Select(DescribeLayer));
		int coveringIndex = LayerVisibility.FindCoveringIndex(layers.AsReadOnly(), GetPrimaryScreenBounds());
		return (Parent: (coveringIndex < 0) ? 0 : workerWindows[coveringIndex], Below: 0);
	}

	private static ScreenRect GetPrimaryScreenBounds()
	{
		MonitorInfo monitorInfo = new MonitorInfo
		{
			Size = (uint)Marshal.SizeOf<MonitorInfo>()
		};
		if (!Win32NativeApi.GetMonitorInfo(Win32NativeApi.MonitorFromPoint(default(PixelPoint), 1u), ref monitorInfo))
		{
			return default;
		}
		return new ScreenRect(monitorInfo.Bounds.Left, monitorInfo.Bounds.Top, monitorInfo.Bounds.Right, monitorInfo.Bounds.Bottom);
	}

	private static void EnsureWindowClass()
	{
		if (!_registered)
		{
			WindowClassEx windowClassEx = new WindowClassEx
			{
				Size = (uint)Marshal.SizeOf<WindowClassEx>(),
				WindowProc = Marshal.GetFunctionPointerForDelegate(WindowCallback),
				Instance = Win32NativeApi.GetModuleHandle(null),
				ClassName = "Glimbar.Wallpaper"
			};
			if (Win32NativeApi.RegisterClassEx(ref windowClassEx) == 0 && Marshal.GetLastWin32Error() != 1410)
			{
				throw new InvalidOperationException($"RegisterClassEx failed: {Marshal.GetLastWin32Error()}");
			}
			_registered = true;
		}
	}

	private static nint WindowProcedure(nint hwnd, uint message, nint wParam, nint lParam)
	{
		return message switch
		{
			132u => -1,
			20u => 1,
			_ => Win32NativeApi.DefWindowProc(hwnd, message, wParam, lParam),
		};
	}

	public void Dispose()
	{
		if (Handle != 0 && ShellWin32Interop.IsWindow(Handle))
		{
			Win32NativeApi.DestroyWindow(Handle);
		}
		Handle = 0;
	}
}
