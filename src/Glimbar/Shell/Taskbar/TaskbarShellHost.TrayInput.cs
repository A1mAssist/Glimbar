using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Threading;
using ManagedShell.Interop;
using ManagedShell.WindowsTray;
using Glimbar.App;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class TaskbarShellHost
{
	private sealed class TrayClickSettingsStore
	{
		private Dictionary<string, TrayClick>? _settingsByIconKey;

		private static string GetSettingsPath()
		{
			return Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "tray-clicks");
		}

		public IReadOnlyDictionary<string, TrayClick> SettingsByIconKey => _settingsByIconKey ??= LoadSettings();

		public void SaveClickBehavior(NotifyIcon icon, string iconKey)
		{
			if (!TrayClickSettingsPolicy.CanPersist(icon.CallbackMessage, icon.Path, icon.GUID))
			{
				return;
			}

			TrayClick clickBehavior = new TrayClick(icon.CallbackMessage, icon.Version, icon.HWnd);
			if (TrayIconCache.ResolveClickBehavior(SettingsByIconKey, iconKey) == clickBehavior)
			{
				return;
			}

			List<KeyValuePair<string, TrayClick>> updatedSettings = TrayClickSettingsPolicy.ReplaceIconEntry(
				SettingsByIconKey,
				iconKey,
				clickBehavior);
			_settingsByIconKey = new Dictionary<string, TrayClick>(updatedSettings, StringComparer.OrdinalIgnoreCase);
			try
			{
				File.WriteAllLines(GetSettingsPath(), TrayIconCache.SerializeClickSettings(updatedSettings));
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				AppLogger.Log("Taskbar: how tray icons are clicked could not be kept: " + exception.Message);
			}
		}

		private static Dictionary<string, TrayClick> LoadSettings()
		{
			try
			{
				string settingsPath = GetSettingsPath();
				return File.Exists(settingsPath)
					? TrayIconCache.ParseClickSettings(File.ReadAllLines(settingsPath))
					: new Dictionary<string, TrayClick>(StringComparer.OrdinalIgnoreCase);
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				AppLogger.Log("Taskbar: how tray icons are clicked could not be read: " + exception.Message);
				return new Dictionary<string, TrayClick>(StringComparer.OrdinalIgnoreCase);
			}
		}
	}

	public void DispatchTrayMouseButton(string iconId, MouseButton button, bool isDown, SKRectI iconBounds)
	{
		PostToShellDispatcher(() =>
		{
			NotifyIcon? notifyIcon = FindTrayIcon(iconId);
			if (notifyIcon != null)
			{
				if (notifyIcon.CallbackMessage == 0)
				{
					if (!NativeTaskbar && !isDown)
					{
						RetryTrayClick(notifyIcon, button, iconBounds);
					}
				}
				else
				{
					SetTrayIconBounds(notifyIcon, iconBounds);
					uint mouse = PackMouseCoordinates(iconBounds.MidX, iconBounds.MidY);
					if (isDown)
					{
						AllowTrayIconForeground(notifyIcon);
						notifyIcon.IconMouseDown(button, mouse, (int)GetDoubleClickTime());
					}
					else
					{
						// Re-grant immediately before the up/context message. Windows revokes
						// a foreground grant on the next user input, and the button release
						// was delivered to Glimbar rather than to the tray application.
						AllowTrayIconForeground(notifyIcon);
						notifyIcon.IconMouseUp(button, mouse, (int)GetDoubleClickTime());
					}
				}
			}
		});
	}

	public void DispatchTrayHoverEnter(string iconId, SKRectI iconBounds, int cursorX, int cursorY)
	{
		DispatchTrayHover(iconId, iconBounds, cursorX, cursorY, 0);
	}

	public void DispatchTrayHoverLeave(string iconId, SKRectI iconBounds, int cursorX, int cursorY)
	{
		DispatchTrayHover(iconId, iconBounds, cursorX, cursorY, 1);
	}

	public void DispatchTrayHoverMove(string iconId, SKRectI iconBounds, int cursorX, int cursorY)
	{
		DispatchTrayHover(iconId, iconBounds, cursorX, cursorY, 2);
	}

	public void SetTrayIconPlacements(IReadOnlyList<(string Id, SKRectI Bounds)> placements)
	{
		if (placements.Count == 0)
		{
			return;
		}
		PostToShellDispatcher(() =>
		{
			if (_notificationArea == null) return;
			// Index only for this callback: ManagedShell can replace a window before the next one.
			var current = new Dictionary<string, NotifyIcon>(_notificationArea.TrayIcons.Count, StringComparer.Ordinal);
			foreach (NotifyIcon icon in _notificationArea.TrayIcons) current.TryAdd(GetTrayEntry(icon).Id, icon);
			foreach (var (id, bounds) in placements)
			{
				if (!current.TryGetValue(id, out var notifyIcon) || bounds.Right <= bounds.Left || bounds.Bottom <= bounds.Top)
				{
					continue;
				}
				SetTrayIconBounds(notifyIcon, bounds);
			}
		});
	}

	private void DispatchTrayHover(string iconId, SKRectI iconBounds, int cursorX, int cursorY, int action)
	{
		PostToShellDispatcher(() =>
		{
			NotifyIcon? notifyIcon = FindTrayIcon(iconId);
			if (notifyIcon == null || notifyIcon.CallbackMessage == 0)
			{
				return;
			}
			SetTrayHoverBounds(notifyIcon, iconBounds);
			uint mouse = PackMouseCoordinates(cursorX, cursorY);
			switch (action)
			{
				case 0:
					notifyIcon.IconMouseMove(mouse);
					notifyIcon.IconMouseEnter(mouse);
					break;
				case 1:
					notifyIcon.IconMouseLeave(mouse);
					break;
				default:
					notifyIcon.IconMouseMove(mouse);
					break;
			}
			if (TaskbarActivator.LoopDebugEnabled && action != 2)
			{
				Win32NativeApi.GetWindowThreadProcessId(notifyIcon.HWnd, out uint iconProcessId);
				AppLogger.Log($"Taskbar: tray hover {(action == 0 ? "enter" : "leave")} for \"{GetTrayIconLabel(notifyIcon)}\" "
					+ $"(callback 0x{notifyIcon.CallbackMessage:X}, version {notifyIcon.Version}, pid {iconProcessId}) at {cursorX},{cursorY}");
			}
		});
	}

	public void ClickQuickSettingsIcon(QuickPart part, SKRectI iconBounds, MouseButton button, Action openSettingsPage)
	{
		PostToShellDispatcher(() =>
		{
			Guid iconId = new Guid(part switch
			{
				QuickPart.Network => "7820ae74-23e3-4229-82c1-e41cb67d5b9c",
				QuickPart.Volume => "7820ae73-23e3-4229-82c1-e41cb67d5b9c",
				_ => "7820ae75-23e3-4229-82c1-e41cb67d5b9c",
			});
			NotifyIcon? notifyIcon = _notificationArea?.TrayIcons.FirstOrDefault((NotifyIcon candidate) => candidate.GUID == iconId);
			if (notifyIcon == null || notifyIcon.CallbackMessage == 0)
			{
				AppLogger.Log($"Taskbar: Windows' own {part} icon {((notifyIcon == null) ? "is not in the tray" : "has no click message")}; its Windows page opens instead");
				openSettingsPage();
			}
			else
			{
				SetTrayIconBounds(notifyIcon, iconBounds);
				uint mouse = PackMouseCoordinates(iconBounds.MidX, iconBounds.MidY);
				int doubleClickTime = (int)GetDoubleClickTime();
				AllowTrayIconForeground(notifyIcon);
				notifyIcon.IconMouseDown(button, mouse, doubleClickTime);
				AllowTrayIconForeground(notifyIcon);
				notifyIcon.IconMouseUp(button, mouse, doubleClickTime);
				if (button == MouseButton.Right)
				{
					AppLogger.Log($"Taskbar: Windows' own {part} icon was right-clicked");
					return;
				}
				DispatcherTimer foregroundCheck = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher)
				{
					Interval = QuickPartLayout.ForegroundCheckDelay
				};
				foregroundCheck.Tick += delegate
				{
					foregroundCheck.Stop();
					string foregroundProcess = TaskbarActivator.GetProcessName(Win32NativeApi.GetForegroundWindow());
					if (QuickPartLayout.IsFlyoutHostProcess(foregroundProcess))
					{
						AppLogger.Log($"Taskbar: Windows' own {part} icon was clicked: its panel opened ({foregroundProcess})");
					}
					else
					{
						AppLogger.Log($"Taskbar: Windows' own {part} icon was clicked but no panel came up ({foregroundProcess} in front); its Windows page opens instead");
						openSettingsPage();
					}
				};
				foregroundCheck.Start();
			}
		});
	}

	private void LaunchTrayFallback(NotifyIcon icon, MouseButton button)
	{
		if (TrayLaunchOverrides.TryGetValue(Path.GetFileName(icon.Path ?? ""), out string? overridePath))
		{
			StartApp(overridePath);
			return;
		}
		if (button == MouseButton.Left)
		{
			Action<string>? launch = TrayAppLaunchRequested;
			if (launch != null)
			{
				string? path = icon.Path;
				if (path != null && WindowsAppsFilter.CanLaunchTrayAppAsFallback(path, WindowsDirectory, Environment.ProcessPath))
				{
					AppLogger.Log("Taskbar: the tray icon \"" + GetTrayIconLabel(icon) + "\" has no click message; its app is opened instead");
					launch(path);
					return;
				}
			}
		}
		AppLogger.Log("Taskbar: the tray icon \"" + GetTrayIconLabel(icon) + "\" cannot be clicked from Glimbar's taskbar");
	}

	private static void SetTrayIconBounds(NotifyIcon icon, SKRectI bounds)
	{
		icon.Placement = new NativeMethods.Rect
		{
			Left = bounds.Left,
			Top = bounds.Top,
			Right = bounds.Right,
			Bottom = bounds.Bottom
		};
	}

	private void SetTrayHoverBounds(NotifyIcon icon, SKRectI bounds)
	{
		// Shell_NotifyIconGetRect expects the real screen rectangle. Dividing only X
		// by the system DPI moved legacy popups far away from the icon at 125-175%.
		SetTrayIconBounds(icon, bounds);
	}

	private static uint PackMouseCoordinates(int x, int y)
	{
		return (uint)(((y & 0xFFFF) << 16) | (x & 0xFFFF));
	}

	private NotifyIcon? FindTrayIcon(string iconId)
	{
		if (_notificationArea == null) return null;
		foreach (NotifyIcon icon in _notificationArea.TrayIcons)
			if (GetTrayEntry(icon).Id == iconId) return icon;
		return null;
	}

	private void RequestTrayReregistration(NotifyIcon icon, bool retry)
	{
		if (NativeTaskbar) return;
		nint hWnd = icon.HWnd;
		if (!_trayReregisterTimes.TryGetValue(hWnd, out var lastRequest) || (retry && !(DateTime.UtcNow - lastRequest < TrayReregisterInterval)))
		{
			_trayReregisterTimes[hWnd] = DateTime.UtcNow;
			if (TaskbarMessageWindow.NotifyWindowIfTray(hWnd))
			{
				AppLogger.Log("Taskbar: the tray icon \"" + GetTrayIconLabel(icon) + "\" came without its click message; its app was asked to add it again");
			}
		}
	}

	private void RetryTrayClick(NotifyIcon icon, MouseButton button, SKRectI bounds)
	{
		if (HasLaunchOverride(icon))
		{
			LaunchTrayFallback(icon, button);
			return;
		}
		bool alreadyWaited = _trayReregisterTimes.TryGetValue(icon.HWnd, out var lastRequest) && DateTime.UtcNow - lastRequest >= TrayClickRetryDelay;
		RequestTrayReregistration(icon, true);
		if (alreadyWaited)
		{
			LaunchTrayFallback(icon, button);
			return;
		}
		DispatcherTimer retryTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher)
		{
			Interval = TrayClickRetryDelay
		};
		retryTimer.Tick += delegate
		{
			retryTimer.Stop();
			if (!_stopped)
			{
				NotifyIcon? registered = FindReregisteredIcon(icon);
				if (registered != null && registered.CallbackMessage != 0)
				{
					SendTrayClick(registered, button, bounds);
				}
				else
				{
					LaunchTrayFallback(icon, button);
				}
			}
		};
		retryTimer.Start();
	}

	private static string GetTrayIconLabel(NotifyIcon icon)
	{
		if (string.IsNullOrWhiteSpace(icon.Title))
		{
			string fileName = Path.GetFileName(icon.Path ?? "");
			if (fileName == null || fileName.Length <= 0)
			{
				return "(no name)";
			}
			return fileName;
		}
		return icon.Title;
	}

	private static bool HasLaunchOverride(NotifyIcon icon)
	{
		return TrayLaunchOverrides.ContainsKey(Path.GetFileName(icon.Path ?? ""));
	}

	private NotifyIcon? FindReregisteredIcon(NotifyIcon icon)
	{
		NotifyIcon? notifyIcon = _notificationArea?.TrayIcons.FirstOrDefault((NotifyIcon candidate) => candidate == icon);
		if (notifyIcon == null)
		{
			NotificationArea? notificationArea = _notificationArea;
			if (notificationArea == null)
			{
				return null;
			}
			notifyIcon = notificationArea.TrayIcons.FirstOrDefault(candidate => icon.GUID == Guid.Empty
				? candidate.UID == icon.UID && string.Equals(candidate.Path, icon.Path, StringComparison.OrdinalIgnoreCase) && IsWindow(candidate.HWnd)
				: candidate.GUID == icon.GUID);
		}
		return notifyIcon;
	}

	private static void SendTrayClick(NotifyIcon icon, MouseButton button, SKRectI bounds, bool singleClick = false)
	{
		SetTrayIconBounds(icon, bounds);
		uint mouse = PackMouseCoordinates(bounds.MidX, bounds.MidY);
		// A notification click is independent of the last physical click on this icon.
		int doubleClickTime = singleClick ? -1 : (int)GetDoubleClickTime();
		AllowTrayIconForeground(icon);
		icon.IconMouseDown(button, mouse, doubleClickTime);
		AllowTrayIconForeground(icon);
		icon.IconMouseUp(button, mouse, doubleClickTime);
	}

	private static void AllowTrayIconForeground(NotifyIcon icon)
	{
		if (Win32NativeApi.GetWindowThreadProcessId(icon.HWnd, out uint processId) != 0 && processId != 0)
		{
			TaskbarActivator.AllowForegroundActivation((int)processId);
		}
	}

	[DllImport("user32.dll", EntryPoint = "GetDoubleClickTime")]
	private static extern uint GetDoubleClickTime();
}
