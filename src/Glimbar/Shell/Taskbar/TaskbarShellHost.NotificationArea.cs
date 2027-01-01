using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ManagedShell.AppBar;
using ManagedShell.Interop;
using ManagedShell.WindowsTray;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;
using static ManagedShell.Interop.NativeMethods;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class TaskbarShellHost
{
	private static int _trayIconCopyFailureLogged;
	private static readonly TrayAppBarPositionRelay _trayAppBarPositionRelay = new();
	private SystrayDelegate? _trayWindowTrayCallback;
	private IconDataDelegate? _trayWindowIconCallback;
	private WndProcDelegate? _trayWindowProc;

	private double GetTrayStartDelay() => _services.GetTrayStartDelay();

	private void RecordTrayAnnouncement() => _services.RecordTrayAnnouncement();

	private void StartMenuTray()
	{
		if (_stopped || _notificationArea != null) return;
		StartTrayVisibilityWatch();
		StartNotificationArea();
	}

	private void StopMenuTray()
	{
		if (_stopped) return;
		StopMissingIconScan();
		StopExplorerTrayRefresh();
		StopTrayVisibilityWatch();
		if (_notificationArea != null)
		{
			_notificationArea.TrayIcons.CollectionChanged -= OnTaskbarCollectionChanged;
			_notificationArea = null;
			UpdateSubscriptions();
		}
		_explorerTrayService = null;
		_restoredTrayIcons.Clear();
		_explorerTraySnapshots.Clear();
		_explorerImportSeenKeys.Clear();
		_trayDirty = true;
		RefreshShellState();
	}

	private void ScheduleNotificationAreaStart()
	{
		if (_stopped || _notificationArea != null || _trayStartTimer != null)
		{
			return;
		}
		double delaySeconds = GetTrayStartDelay();
		if (delaySeconds <= 0.0)
		{
			StartNotificationArea();
			return;
		}
		AppLogger.Log($"Taskbar: the tray starts in {delaySeconds:0} s, so that apps such as Lively Wallpaper do not take it for Explorer crashing");
		_trayStartTimer = new DispatcherTimer(DispatcherPriority.Background)
		{
			Interval = TimeSpan.FromSeconds(delaySeconds)
		};
		_trayStartTimer.Tick += delegate
		{
			_trayStartTimer?.Stop();
			_trayStartTimer = null;
			if (!_stopped && !_suspended)
			{
				StartNotificationArea();
			}
		};
		_trayStartTimer.Start();
	}

	private void StartNotificationArea()
	{
		try
		{
			_restoredTrayIcons.Clear();
			_explorerTraySnapshots.Clear();
			_explorerImportSeenKeys.Clear();
			_explorerTrayService = null;
			_trayService = NativeTaskbar ? null : new TrayService();
			_notificationArea = new NotificationArea(Array.Empty<string>(), _trayService, new ExplorerTrayService())
			{
				TrayIcons = new ObservableCollection<NotifyIcon>()
			};
			if (!NativeTaskbar) _appBarManager = new AppBarManager(new ExplorerHelper(_notificationArea));
			InitializeNotificationArea(_notificationArea);
			if (!NativeTaskbar) RecordTrayAnnouncement();
			if (_notificationArea.IsFailed)
			{
				AppLogger.Log("Taskbar: the notification area could not start; tray icons will not show");
			}
			_notificationArea.TrayIcons.CollectionChanged += OnTaskbarCollectionChanged;
			UpdateSubscriptions();
			if (_trayPlacement is { } placement)
			{
				ApplyTrayPlacement(placement.Rect, placement.Edge);
			}
			RefreshShellState();
			if (!NativeTaskbar) StartTrayChecks();
			StartMissingIconRecovery();
			StartExplorerTrayRefresh();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: the notification area would not start: " + exception);
		}
	}

	private void InitializeNotificationArea(NotificationArea area)
	{
		try
		{
			InvokeNotificationAreaMethod(area, "prepareCollections");
			SystrayDelegate rawReceiveTrayIcon = CreateNotificationAreaDelegate<SystrayDelegate>(area, "SysTrayCallback");
			IconDataDelegate resolveIconLocation = AnswerIconLocation;
			SetNotificationAreaField(area, "trayDelegate", rawReceiveTrayIcon);
			SetNotificationAreaField(area, "iconDataDelegate", resolveIconLocation);
			SystrayDelegate receiveTrayIcon = (uint message, SafeNotifyIconData data) =>
			{
				bool handled = rawReceiveTrayIcon(message, data);
				if (message != 2u)
				{
					if (_restoredTrayIcons.Count > 0 && IsLiveTrayIconUpdate(message, (uint)data.uFlags))
					{
						NotifyIcon? target = FindImportedTrayIcon(area, data);
						if (target != null && _restoredTrayIcons.Remove(target)) _reconcileTrayDue = true;
					}
					if (_explorerTraySnapshots.Count != 0) _explorerTraySnapshots.Remove(GetExplorerTraySnapshotKey(data));
				}
				return handled;
			};

			ExplorerTrayService? explorerTrayService = GetNotificationAreaField(area, "_explorerTrayService") as ExplorerTrayService;
			_explorerTrayService = explorerTrayService;
			if (explorerTrayService != null)
			{
				SystrayDelegate receiveExplorerTrayIcon = (uint message, SafeNotifyIconData data) =>
				{
					_explorerImportSeen++;
					string key = GetExplorerTraySnapshotKey(data);
					_explorerImportSeenKeys.Add(key);
					var snapshot = (data.hIcon, data.szTip ?? "", data.uCallbackMessage, data.uVersion, data.dwState);
					NotifyIcon? existing = FindImportedTrayIcon(area, data);
					if (existing != null && _explorerTraySnapshots.TryGetValue(key, out var previous) && previous.Equals(snapshot))
					{
						return true;
					}
					_explorerTraySnapshots[key] = snapshot;
					_explorerImportChanged = true;
					return ImportExplorerTrayIcon(area, rawReceiveTrayIcon, message, data);
				};
				InvokeInstanceMethod(explorerTrayService, "SetSystrayCallback", receiveExplorerTrayIcon);
			}

			// A standalone menu is a reader. Only a replacement taskbar can publish a
			// Shell_TrayWnd or tell applications that the taskbar was recreated.
			if (NativeTaskbar) return;

			if (_trayService != null)
			{
				_trayWindowTrayCallback = receiveTrayIcon;
				_trayWindowIconCallback = resolveIconLocation;
				InvokeInstanceMethod(_trayService, "SetSystrayCallback", receiveTrayIcon);
				InvokeInstanceMethod(_trayService, "SetIconDataCallback", resolveIconLocation);
				object? handleResult = InvokeInstanceMethod(_trayService, "Initialize");
				nint handle = handleResult is nint nativeHandle ? nativeHandle : 0;
				PropertyInfo handleProperty = typeof(NotificationArea).GetProperty(nameof(NotificationArea.Handle), BindingFlags.Instance | BindingFlags.Public)
					?? throw new MissingMemberException(typeof(NotificationArea).FullName, nameof(NotificationArea.Handle));
				MethodInfo handleSetter = handleProperty.GetSetMethod(nonPublic: true)
					?? throw new MissingMethodException(typeof(NotificationArea).FullName, "set_Handle");
				handleSetter.Invoke(area, new object[] { handle });
				InstallTrayWindowProc(handle);
				ResumeTrayService();
				int notifiedCount = TaskbarMessageWindow.BroadcastTaskbarCreated();
				AppLogger.Log($"Taskbar: tray is up; {notifiedCount} windows told");
			}

			ShellServiceObject shellServiceObject = new ShellServiceObject();
			shellServiceObject.Start();
			SetNotificationAreaField(area, "shellServiceObject", shellServiceObject);
		}
		catch (Exception exception)
		{
			SetNotificationAreaFailed(area);
			Exception rootCause = exception is TargetInvocationException { InnerException: not null } invocationException
				? invocationException.InnerException!
				: exception;
			AppLogger.Log("Taskbar: the notification area's safe startup failed: " + rootCause);
		}
	}

	// Only an add/modify that actually carries a new icon replaces a restored picture.
	// Version and tooltip messages must not turn the restored picture into a live one to cache.
	internal static bool IsLiveTrayIconUpdate(uint message, uint flags) => message <= 1u && (flags & (uint)NIF.ICON) != 0u;

	private static T CreateNotificationAreaDelegate<T>(NotificationArea area, string methodName) where T : Delegate
	{
		MethodInfo method = typeof(NotificationArea).GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
			?? throw new MissingMethodException(typeof(NotificationArea).FullName, methodName);
		return (T)Delegate.CreateDelegate(typeof(T), area, method);
	}

	private static void InvokeNotificationAreaMethod(NotificationArea area, string methodName)
	{
		MethodInfo method = typeof(NotificationArea).GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
			?? throw new MissingMethodException(typeof(NotificationArea).FullName, methodName);
		method.Invoke(area, null);
	}

	private static object? GetNotificationAreaField(NotificationArea area, string fieldName)
	{
		FieldInfo field = typeof(NotificationArea).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)
			?? throw new MissingFieldException(typeof(NotificationArea).FullName, fieldName);
		return field.GetValue(area);
	}

	private static void SetNotificationAreaField(NotificationArea area, string fieldName, object value)
	{
		FieldInfo field = typeof(NotificationArea).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)
			?? throw new MissingFieldException(typeof(NotificationArea).FullName, fieldName);
		field.SetValue(area, value);
	}

	private static void SetNotificationAreaFailed(NotificationArea area)
	{
		try
		{
			PropertyInfo? failedProperty = typeof(NotificationArea).GetProperty(nameof(NotificationArea.IsFailed), BindingFlags.Instance | BindingFlags.Public);
			failedProperty?.GetSetMethod(nonPublic: true)?.Invoke(area, new object[] { true });
		}
		catch (Exception exception) when (exception is TargetInvocationException or MemberAccessException or AmbiguousMatchException)
		{
			AppLogger.Log("Taskbar: could not mark the notification area as failed: " + exception.Message);
		}
	}

	private static object? InvokeInstanceMethod(object target, string methodName, params object?[]? arguments)
	{
		object?[] values = arguments ?? Array.Empty<object?>();
		Type[] parameterTypes = values.Length == 0
			? Type.EmptyTypes
			: values.Select((object? value) => value?.GetType() ?? typeof(object)).ToArray();
		MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, parameterTypes, null)
			?? throw new MissingMethodException(target.GetType().FullName, methodName);
		return method.Invoke(target, values);
	}

	private bool ImportExplorerTrayIcon(NotificationArea area, SystrayDelegate receive, uint message, SafeNotifyIconData data)
	{
		if (data.hIcon == 0)
		{
			return receive(message, data);
		}
		nint ownedIcon = Win32NativeApi.CopyIcon(data.hIcon);
		ImageSource? importedIcon = ownedIcon != 0 ? DecodeOwnedTrayIcon(ownedIcon) : null;
		if (ownedIcon == 0 && Interlocked.Exchange(ref _trayIconCopyFailureLogged, 1) == 0)
		{
			AppLogger.Log("Taskbar: Explorer's tray icon handle could not be copied; its original handle is left untouched");
		}
		bool handled = receive(message, CloneNotifyIconWithoutIcon(data));
		if (handled && importedIcon != null)
		{
			NotifyIcon? target = FindImportedTrayIcon(area, data);
			if (target != null)
			{
				target.Icon = importedIcon;
				if (_restoredTrayIcons.Remove(target)) _reconcileTrayDue = true;
			}
		}
		return handled;
	}

	private static string GetExplorerTraySnapshotKey(SafeNotifyIconData data)
	{
		return data.guidItem != Guid.Empty
			? "g:" + data.guidItem.ToString("D")
			: $"w:{data.hWnd:X}:{data.uID}";
	}

	private static ImageSource? DecodeOwnedTrayIcon(nint ownedIcon)
	{
		try
		{
			BitmapSource source = Imaging.CreateBitmapSourceFromHIcon(ownedIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
			source.Freeze();
			return source;
		}
		catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or NotSupportedException or COMException or OutOfMemoryException)
		{
			AppLogger.Log("Taskbar: Explorer's tray icon could not be read from its copied handle: " + exception.Message);
			return null;
		}
		finally
		{
			Win32NativeApi.DestroyIcon(ownedIcon);
		}
	}

	private static SafeNotifyIconData CloneNotifyIconWithoutIcon(SafeNotifyIconData data)
	{
		return new SafeNotifyIconData
		{
			cbSize = data.cbSize,
			hWnd = data.hWnd,
			uID = data.uID,
			uFlags = data.uFlags & ~NIF.ICON,
			uCallbackMessage = data.uCallbackMessage,
			hIcon = 0,
			szTip = data.szTip,
			dwState = data.dwState,
			dwStateMask = data.dwStateMask,
			szInfo = data.szInfo,
			uVersion = data.uVersion,
			szInfoTitle = data.szInfoTitle,
			dwInfoFlags = data.dwInfoFlags,
			guidItem = data.guidItem,
			hBalloonIcon = data.hBalloonIcon
		};
	}

	private static NotifyIcon? FindImportedTrayIcon(NotificationArea area, SafeNotifyIconData data)
	{
		return area.TrayIcons.FirstOrDefault(candidate => data.guidItem != Guid.Empty
			? candidate.GUID == data.guidItem
			: candidate.HWnd == data.hWnd && candidate.UID == data.uID);
	}

	public void SuspendShellIntegration()
	{
		PostToShellDispatcher(() =>
		{
			_suspended = true;
			StopMissingIconScan();
			StopExplorerTrayRefresh();
			StopRefreshTimer();
			InvokeTrayServiceCommand("Suspend");
			if (ShellTasks != null)
			{
				ShellTasks.GroupedWindows.CollectionChanged -= OnTaskbarCollectionChanged;
			}
			if (_notificationArea != null)
			{
				_notificationArea.TrayIcons.CollectionChanged -= OnTaskbarCollectionChanged;
			}
			ClearSubscriptions();
			if (!NativeTaskbar && _notificationArea != null)
			{
				AppLogger.Log($"Taskbar: tray paused; {TaskbarMessageWindow.NotifyTaskbarWindows(GetTrayWindowHandles())} apps told to show their icons in Windows' tray");
			}
		});
	}

	public void ResumeShellIntegration()
	{
		PostToShellDispatcher(() =>
		{
			if (!_stopped)
			{
				_suspended = false;
				_windowsDirty = _trayDirty = _reconcileTrayDue = true;
				if (ShellTasks != null)
				{
					ShellTasks.GroupedWindows.CollectionChanged += OnTaskbarCollectionChanged;
				}
				if (_notificationArea != null)
				{
					_notificationArea.TrayIcons.CollectionChanged += OnTaskbarCollectionChanged;
				}
				UpdateSubscriptions();
				if (_notificationArea == null)
				{
					if (!NativeTaskbar) ScheduleNotificationAreaStart();
				}
				else
				{
					if (!NativeTaskbar)
					{
						InvokeTrayServiceCommand("Resume");
						AppLogger.Log($"Taskbar: tray back; {TaskbarMessageWindow.BroadcastTaskbarCreated()} windows told");
					}
					StartMissingIconRecovery();
					StartExplorerTrayRefresh();
				}
				RefreshShellState();
			}
		});
	}

	private IEnumerable<nint> GetTrayWindowHandles()
	{
		return _notificationArea?.TrayIcons.Select((NotifyIcon notifyIcon) => notifyIcon.HWnd).ToArray() ?? Array.Empty<nint>();
	}

	// Shell_NotifyIconGetRect asks twice: message 1 is the icon's top-left corner and
	// message 2 is its size in pixels, which the shell adds to the corner. Answering
	// the second request with the bottom-right corner makes apps centre their popups
	// on a rectangle as wide as the corner's coordinates.
	private nint AnswerIconLocation(int message, uint windowHandle, uint iconId, Guid iconGuid)
	{
		NotifyIcon? icon = FindTrayIconForLocation(windowHandle, iconId, iconGuid);
		NativeMethods.Rect? placement = icon?.Placement;
		if (placement == null && iconGuid == VolumeIconGuid)
		{
			// The classic volume control has no icon of its own on Windows 10 and later;
			// apps that ask for its place get the tray itself.
			placement = _trayPlacement is { } tray ? new NativeMethods.Rect
			{
				Left = tray.Rect.Left,
				Top = tray.Rect.Top,
				Right = tray.Rect.Right,
				Bottom = tray.Rect.Bottom
			} : null;
		}
		if (placement is not { } rect || rect.Right <= rect.Left || rect.Bottom <= rect.Top)
		{
			// An icon nobody has hovered or clicked yet still carries ManagedShell's
			// placeholder placement, which is not a rectangle; answering with it would
			// centre a popup on the screen's top-right corner.
			return nint.Zero;
		}
		if (message == 1)
		{
			return PackPoint(rect.Left, rect.Top);
		}
		return message == 2
			? PackPoint(Math.Max(0, rect.Right - rect.Left), Math.Max(0, rect.Bottom - rect.Top))
			: nint.Zero;
	}

	private static readonly Guid VolumeIconGuid = new Guid("7820ae73-23e3-4229-82c1-e41cb67d5b9c");

	private NotifyIcon? FindTrayIconForLocation(uint windowHandle, uint iconId, Guid iconGuid)
	{
		if (_notificationArea == null)
		{
			return null;
		}
		foreach (NotifyIcon icon in _notificationArea.TrayIcons)
		{
			if (iconGuid != Guid.Empty ? icon.GUID == iconGuid : icon.HWnd == (nint)windowHandle && icon.UID == iconId)
			{
				return icon;
			}
		}
		return null;
	}

	private static nint PackPoint(int x, int y) => (nint)(((y & 0xFFFF) << 16) | (x & 0xFFFF));

	private void InvokeTrayServiceCommand(string command)
	{
		if (_trayService == null)
		{
			return;
		}
		try
		{
			if (command == "Resume")
			{
				ResumeTrayService();
				return;
			}
			typeof(TrayService).GetMethod(command, BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(_trayService, null);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: tray " + command + ": " + exception.Message);
		}
	}

	private void ResumeTrayService()
	{
		if (_trayService == null)
		{
			return;
		}
		// ManagedShell's Resume synchronously repositions Explorer's taskbar, which can
		// deadlock the shell thread while Explorer is busy. Its monitor keeps our own
		// Shell_TrayWnd on top without touching Explorer's window.
		InvokeInstanceMethod(_trayService, "MakeTrayTopmost");
		if (typeof(TrayService).GetField("trayMonitor", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(_trayService) is DispatcherTimer monitor)
		{
			monitor.Start();
		}
	}

	private void InstallTrayWindowProc(nint trayWindow)
	{
		_trayWindowProc ??= TrayShellWindowProc;
		nint procPointer = Marshal.GetFunctionPointerForDelegate(_trayWindowProc);
		if (trayWindow != 0)
		{
			Win32NativeApi.SetWindowLongPtr(trayWindow, -4, procPointer);
		}
		if (typeof(TrayService).GetField("HwndNotify", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(_trayService) is nint notifyWindow && notifyWindow != 0)
		{
			Win32NativeApi.SetWindowLongPtr(notifyWindow, -4, procPointer);
		}
	}

	private nint TrayShellWindowProc(nint hWnd, int msg, nint wParam, nint lParam)
	{
		try
		{
			if (msg == 0x004A && lParam != 0)
			{
				COPYDATASTRUCT copy = Marshal.PtrToStructure<COPYDATASTRUCT>(lParam);
				switch ((int)copy.dwData)
				{
					case 1 when copy.lpData != 0 && _trayWindowTrayCallback != null:
					{
						SHELLTRAYDATA tray = Marshal.PtrToStructure<SHELLTRAYDATA>(copy.lpData);
						_trayWindowTrayCallback(tray.dwMessage, new SafeNotifyIconData(tray.nid));
						return 1;
					}
					case 3 when copy.lpData != 0:
					{
						WINNOTIFYICONIDENTIFIER icon = Marshal.PtrToStructure<WINNOTIFYICONIDENTIFIER>(copy.lpData);
						return _trayWindowIconCallback?.Invoke(icon.dwMessage, icon.hWnd, icon.uID, icon.guidItem) ?? 0;
					}
					case 0:
						return HandleTrayAppBarMessage(copy, wParam);
				}
				return 0;
			}
			return Win32NativeApi.DefWindowProc(hWnd, (uint)msg, wParam, lParam);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: tray window message: " + exception.Message);
			return 0;
		}
	}

	private nint HandleTrayAppBarMessage(COPYDATASTRUCT copy, nint senderWindow)
	{
		if (copy.lpData == 0 || copy.cbData != Marshal.SizeOf<APPBARMSGDATAV3>())
		{
			return 0;
		}
		APPBARMSGDATAV3 data = Marshal.PtrToStructure<APPBARMSGDATAV3>(copy.lpData);
		if (data.abd.cbSize != Marshal.SizeOf<APPBARDATAV2>())
		{
			return 0;
		}
		// ManagedShell's position handler uses an unbounded SendMessage; never fall back to it.
		if (data.dwMessage is (int)ABMsg.ABM_QUERYPOS or (int)ABMsg.ABM_SETPOS)
		{
			nint explorerTaskbar = FindExplorerTrayWindow();
			GetWindowThreadProcessId(explorerTaskbar, out uint explorerProcessId);
			return _trayAppBarPositionRelay.Forward(data, explorerTaskbar, explorerProcessId);
		}
		if (_trayService == null)
		{
			return ForwardTrayAppBarMessage(copy, senderWindow);
		}
		AppBarMessageDelegate? handler = typeof(TrayService).GetField("appBarMessageDelegate", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(_trayService) as AppBarMessageDelegate;
		if (handler == null)
		{
			return ForwardTrayAppBarMessage(copy, senderWindow);
		}
		bool handled = false;
		nint result = handler(data, ref handled);
		return handled ? result : ForwardTrayAppBarMessage(copy, senderWindow);
	}

	private nint FindExplorerTrayWindow()
	{
		for (nint window = Win32NativeApi.FindWindowEx(0, 0, "Shell_TrayWnd", null); window != 0; window = Win32NativeApi.FindWindowEx(0, window, "Shell_TrayWnd", null))
		{
			if (!IsOwnWindow(window))
			{
				return window;
			}
		}
		return 0;
	}

	private nint ForwardTrayAppBarMessage(COPYDATASTRUCT copy, nint senderWindow)
	{
		nint explorerTaskbar = FindExplorerTrayWindow();
		if (explorerTaskbar == 0)
		{
			return 0;
		}
		nint copyPointer = Marshal.AllocHGlobal(Marshal.SizeOf<COPYDATASTRUCT>());
		try
		{
			Marshal.StructureToPtr(copy, copyPointer, false);
			// Bounded relay for unhandled AppBar messages only; tray notifications never go to Explorer.
			return ShellWin32Interop.SendMessageTimeoutW(explorerTaskbar, 0x004A, senderWindow, copyPointer, 3u, 250u, out nint result) != 0 ? result : 0;
		}
		finally
		{
			Marshal.FreeHGlobal(copyPointer);
		}
	}

	public void SetTrayPlacement(SKRectI bounds, IslandSide side)
	{
		PostToShellDispatcher(() =>
		{
			_trayPlacement = (bounds, side);
			ApplyTrayPlacement(bounds, side);
		});
	}

	private void ApplyTrayPlacement(SKRectI bounds, IslandSide side)
	{
		_notificationArea?.SetTrayHostSizeData(new TrayHostSizeData
		{
			edge = side switch
			{
				IslandSide.Top => NativeMethods.ABEdge.ABE_TOP,
				IslandSide.Left => NativeMethods.ABEdge.ABE_LEFT,
				IslandSide.Right => NativeMethods.ABEdge.ABE_RIGHT,
				_ => NativeMethods.ABEdge.ABE_BOTTOM,
			},
			rc = new NativeMethods.Rect
			{
				Left = bounds.Left,
				Top = bounds.Top,
				Right = bounds.Right,
				Bottom = bounds.Bottom
			}
		});
	}

	private void ReleaseNotificationArea(NotificationArea area)
	{
		if (NativeTaskbar) return;
		InvokeTrayServiceCommand("Suspend");
		int notifiedCount = TaskbarMessageWindow.NotifyTaskbarWindows(GetTrayWindowHandles());
		try
		{
			FieldInfo? serviceField = typeof(NotificationArea).GetField("shellServiceObject", BindingFlags.Instance | BindingFlags.NonPublic);
			MethodInfo? destroyWindows = typeof(TrayService).GetMethod("DestroyWindows", BindingFlags.Instance | BindingFlags.NonPublic);
			if (serviceField != null && destroyWindows != null && _trayService != null)
			{
				(serviceField.GetValue(area) as IDisposable)?.Dispose();
				destroyWindows.Invoke(_trayService, null);
				AppLogger.Log($"Taskbar: tray let go; {notifiedCount} apps told to show their icons in Windows' tray");
				_trayWindowTrayCallback = null;
				_trayWindowIconCallback = null;
				_trayWindowProc = null;
				return;
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: letting the tray go quietly: " + exception.Message);
		}
		area.Dispose();
		_trayWindowTrayCallback = null;
		_trayWindowIconCallback = null;
		_trayWindowProc = null;
		RecordTrayAnnouncement();
	}
}
