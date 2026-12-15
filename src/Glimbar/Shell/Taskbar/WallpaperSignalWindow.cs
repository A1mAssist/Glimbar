using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Glimbar.App;
using Glimbar.Windowing;
using Glimbar.Platform.Interop;
using System.Threading;

namespace Glimbar.Shell.Taskbar;

internal sealed class WallpaperSignalWindow : IDisposable
{
	private const string WindowClassName = "Glimbar.WallpaperSignals";

	private static readonly WindowProc WindowProcedure = DispatchMessage;

	private static readonly Dictionary<nint, WallpaperSignalWindow> Windows = new();

	private static bool _classRegistered;

	private readonly nint _handle;

	private readonly nint _powerRegistration;

	private readonly Action _requestRefresh;

	public bool IsSessionLocked { get; private set; }

	public bool IsDisplayOff { get; private set; }

	private int _displayChanged;

	private int _revealRequested;

	private bool _disposed;

	private readonly Win32NativeApi.WinEventProc _winEventCallback;

	private readonly nint[] _eventHooks;

	private const uint ForegroundChanged = 3u;

	private const uint MoveSizeEnd = 11u;

	private const uint MinimizeStart = 22u;

	private const uint MinimizeEnd = 23u;

	private const uint ObjectCloaked = 32791u;

	private const uint ObjectUncloaked = 32792u;

	public WallpaperSignalWindow(Action requestRefresh)
	{
		EnsureWindowClassRegistered();
		_requestRefresh = requestRefresh;
		_winEventCallback = HandleWinEvent;
		_eventHooks = new nint[4]
		{
			Win32NativeApi.SetWinEventHook(ForegroundChanged, ForegroundChanged, 0, _winEventCallback, 0u, 0u, 0u),
			Win32NativeApi.SetWinEventHook(MoveSizeEnd, MoveSizeEnd, 0, _winEventCallback, 0u, 0u, 0u),
			Win32NativeApi.SetWinEventHook(MinimizeStart, MinimizeEnd, 0, _winEventCallback, 0u, 0u, 0u),
			Win32NativeApi.SetWinEventHook(ObjectCloaked, ObjectUncloaked, 0, _winEventCallback, 0u, 0u, 0u)
		};
		_handle = Win32NativeApi.CreateWindowEx(128u, WindowClassName, "Glimbar wallpaper signals", 2147483648u, 0, 0, 0, 0, 0, 0, Win32NativeApi.GetModuleHandle(null), 0);
		if (_handle == 0)
		{
			AppLogger.Log($"Live wallpaper: no signal window ({Marshal.GetLastWin32Error()}): lock and screen-off are not heard");
		}
		else
		{
			Windows[_handle] = this;
			ShellWin32Interop.WTSRegisterSessionNotification(_handle, 0u);
			Guid settingId = ShellWin32Interop.ConsoleDisplayStateGuid;
			_powerRegistration = ShellWin32Interop.RegisterPowerSettingNotification(_handle, ref settingId, 0u);
		}
	}

	public bool ConsumeDisplayChange() => Interlocked.Exchange(ref _displayChanged, 0) != 0;

	public bool ConsumeRevealRequest() => Interlocked.Exchange(ref _revealRequested, 0) != 0;

	private void HandleWinEvent(nint hook, uint eventType, nint window, int objectId, int childId, uint threadId, uint eventTime)
	{
		if (objectId != 0) return;
		Interlocked.Exchange(ref _revealRequested, 1);
		_requestRefresh();
	}

	private nint HandleMessage(uint message, nint wParam, nint lParam)
	{
		const uint SessionChange = 0x02B1, PowerBroadcast = 0x0218, DisplayChange = 0x007E;
		const int SessionLock = 7, SessionUnlock = 8, PowerSettingChange = 0x8013;
		if (message == SessionChange && wParam is SessionLock or SessionUnlock)
		{
			IsSessionLocked = wParam == SessionLock;
			_requestRefresh();
			return 0;
		}
		if (message == PowerBroadcast && wParam == PowerSettingChange && lParam != 0)
		{
			var setting = Marshal.PtrToStructure<ShellWin32Interop.PowerBroadcastSetting>(lParam);
			if (setting.PowerSetting == ShellWin32Interop.ConsoleDisplayStateGuid)
			{
				IsDisplayOff = setting.Data == 0;
				_requestRefresh();
			}
			return 1;
		}
		if (message == DisplayChange || message == TrayIconReader.TaskbarCreatedMessage)
		{
			Interlocked.Exchange(ref _displayChanged, 1);
			_requestRefresh();
		}
		return Win32NativeApi.DefWindowProc(_handle, message, wParam, lParam);
	}

	private static nint DispatchMessage(nint handle, uint message, nint wParam, nint lParam) =>
		Windows.TryGetValue(handle, out var window) ? window.HandleMessage(message, wParam, lParam)
			: Win32NativeApi.DefWindowProc(handle, message, wParam, lParam);

	private static void EnsureWindowClassRegistered()
	{
		if (!_classRegistered)
		{
			WindowClassEx windowClassEx = new WindowClassEx
			{
				Size = (uint)Marshal.SizeOf<WindowClassEx>(),
				WindowProc = Marshal.GetFunctionPointerForDelegate(WindowProcedure),
				Instance = Win32NativeApi.GetModuleHandle(null),
				ClassName = WindowClassName
			};
			if (Win32NativeApi.RegisterClassEx(ref windowClassEx) == 0 && Marshal.GetLastWin32Error() != 1410)
			{
				throw new InvalidOperationException($"RegisterClassEx failed: {Marshal.GetLastWin32Error()}");
			}
			_classRegistered = true;
		}
	}

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;
		foreach (nint hook in _eventHooks)
		{
			if (hook != 0)
			{
				Win32NativeApi.UnhookWinEvent(hook);
			}
		}
		if (_handle != 0)
		{
			if (_powerRegistration != 0)
			{
				ShellWin32Interop.UnregisterPowerSettingNotification(_powerRegistration);
			}
			ShellWin32Interop.WTSUnRegisterSessionNotification(_handle);
			Windows.Remove(_handle);
			Win32NativeApi.DestroyWindow(_handle);
		}
	}
}
