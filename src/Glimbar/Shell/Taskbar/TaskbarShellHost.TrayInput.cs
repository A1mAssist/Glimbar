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

			TrayClick clickBehavior = new TrayClick(icon.CallbackMessage, icon.Version);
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
					if (!isDown)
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
						notifyIcon.IconMouseDown(button, mouse, (int)GetDoubleClickTime());
					}
					else
					{
						notifyIcon.IconMouseUp(button, mouse, (int)GetDoubleClickTime());
					}
				}
			}
		});
	}

	public void ClickQuickSettingsIcon(QuickPart part, SKRectI iconBounds, Action openSettingsPage)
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
				notifyIcon.IconMouseDown(MouseButton.Left, mouse, doubleClickTime);
				notifyIcon.IconMouseUp(MouseButton.Left, mouse, doubleClickTime);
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

	private static uint PackMouseCoordinates(int x, int y)
	{
		return (uint)(((y & 0xFFFF) << 16) | (x & 0xFFFF));
	}

	private NotifyIcon? FindTrayIcon(string iconId)
	{
		return _notificationArea?.TrayIcons.FirstOrDefault((NotifyIcon notifyIcon) => GetTrayIconId(notifyIcon) == iconId);
	}

	private void RequestTrayReregistration(NotifyIcon icon, bool retry)
	{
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

	private static void SendTrayClick(NotifyIcon icon, MouseButton button, SKRectI bounds)
	{
		SetTrayIconBounds(icon, bounds);
		uint mouse = PackMouseCoordinates(bounds.MidX, bounds.MidY);
		icon.IconMouseDown(button, mouse, (int)GetDoubleClickTime());
		icon.IconMouseUp(button, mouse, (int)GetDoubleClickTime());
	}

	private static string GetTrayIconId(NotifyIcon icon)
	{
		if (icon.GUID == Guid.Empty)
		{
			return $"{(long)icon.HWnd:x}:{icon.UID}";
		}
		return icon.GUID.ToString();
	}

	[DllImport("user32.dll", EntryPoint = "GetDoubleClickTime")]
	private static extern uint GetDoubleClickTime();
}
