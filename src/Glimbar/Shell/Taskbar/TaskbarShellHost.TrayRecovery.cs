using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ManagedShell.Common.Helpers;
using ManagedShell.WindowsTray;
using Glimbar.App;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class TaskbarShellHost
{
	private void StartTrayChecks()
	{
		_trayCheckAttempt = 0;
		ScheduleTrayCheck();
	}

	private void ScheduleTrayCheck()
	{
		StopTrayCheck();
		double? delay = TrayLookPolicy.GetRetryDelaySeconds(_trayCheckAttempt);
		if (!delay.HasValue)
		{
			return;
		}
		double delaySeconds = delay.GetValueOrDefault();
		_trayCheckTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher)
		{
			Interval = TimeSpan.FromSeconds(delaySeconds)
		};
		_trayCheckTimer.Tick += delegate
		{
			StopTrayCheck();
			if (!_stopped)
			{
				_trayCheckAttempt++;
				NotificationArea? notificationArea = _notificationArea;
				switch (TrayLookPolicy.DecideNextTrayCheck(notificationArea != null && !notificationArea.IsFailed, _suspended, HasOwnTrayIcon(), OwnsPrimaryTrayWindow()))
				{
					case TrayLook.Done:
						return;
					case TrayLook.TellAgain:
						{
							int notifiedCount = TaskbarMessageWindow.BroadcastTaskbarCreated();
							RecordTrayAnnouncement();
							AppLogger.Log($"Taskbar: Glimbar's own tray icon did not come to its taskbar; {notifiedCount} windows told again");
							break;
						}
					case TrayLook.LookAgain:
						{
							string before = DescribeTrayWindows();
							InvokeTrayServiceCommand("Resume");
							bool reclaimed = OwnsPrimaryTrayWindow();
							string result = reclaimed
								? $"Glimbar's is again, {TaskbarMessageWindow.BroadcastTaskbarCreated()} windows told again"
								: $"and stays there ({DescribeTrayWindows()}), looked at again later";
							AppLogger.Log($"Taskbar: Glimbar's own tray icon did not come to its taskbar; Windows' own was in front ({before}), {result}");
							if (reclaimed)
							{
								RecordTrayAnnouncement();
							}
							break;
						}
				}
				ScheduleTrayCheck();
			}
		};
		_trayCheckTimer.Start();
	}

	private void StopTrayCheck()
	{
		_trayCheckTimer?.Stop();
		_trayCheckTimer = null;
	}

	private bool HasOwnTrayIcon()
	{
		return _notificationArea?.TrayIcons.Any((NotifyIcon notifyIcon) => IsOwnWindow(notifyIcon.HWnd)) ?? false;
	}

	private static bool OwnsPrimaryTrayWindow()
	{
		return IsOwnWindow(Win32NativeApi.FindWindowEx(0, 0, "Shell_TrayWnd", null));
	}

	private static string DescribeTrayWindows()
	{
		List<string> windows = new List<string>();
		nint window = Win32NativeApi.FindWindowEx(0, 0, "Shell_TrayWnd", null);
		while (window != 0 && windows.Count < 6)
		{
			windows.Add((IsOwnWindow(window) ? "Glimbar's" : "Windows'") + (Win32NativeApi.IsWindowVisible(window) ? " shown" : " hidden") + (((Win32NativeApi.GetWindowLongPtr(window, -20) & 8) != 0) ? " topmost" : "") + " band " + (VolumeFlyoutHider.ReadWindowBand(window)?.ToString() ?? "?"));
			window = Win32NativeApi.FindWindowEx(0, window, "Shell_TrayWnd", null);
		}
		return string.Join(", ", windows);
	}

	private static bool IsOwnWindow(nint window)
	{
		if (window != 0 && Win32NativeApi.GetWindowThreadProcessId(window, out var processId) != 0)
		{
			return processId == Environment.ProcessId;
		}
		return false;
	}

	private void StartMissingIconRecovery()
	{
		_missingIconsAttempt = 0;
		ScheduleMissingIconScan();
	}

	private void ScheduleMissingIconScan()
	{
		StopMissingIconScan();
		double? delay = TrayIconExtractor.GetRetryDelaySeconds(_missingIconsAttempt);
		if (!delay.HasValue)
		{
			return;
		}
		double delaySeconds = delay.GetValueOrDefault();
		_missingIconsTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
		{
			Interval = TimeSpan.FromSeconds(delaySeconds)
		};
		_missingIconsTimer.Tick += delegate
		{
			StopMissingIconScan();
			if (!_stopped && !_suspended)
			{
				NotificationArea? notificationArea = _notificationArea;
				if (notificationArea != null && !notificationArea.IsFailed)
				{
					_missingIconsAttempt++;
					FindMissingTrayIcons(notificationArea);
					ScheduleMissingIconScan();
				}
			}
		};
		_missingIconsTimer.Start();
	}

	private void StopMissingIconScan()
	{
		_missingIconsTimer?.Stop();
		_missingIconsTimer = null;
	}

	private void FindMissingTrayIcons(NotificationArea area)
	{
		HashSet<string> existing = area.TrayIcons.Select(icon => TaskbarAppKeyParser.BuildTrayIconKey(icon.Path, icon.GUID, icon.UID)).ToHashSet(StringComparer.OrdinalIgnoreCase);
		ThreadPool.QueueUserWorkItem(delegate
		{
			try
			{
				IReadOnlyList<MissedIcon> missing = HiddenTrayIconResolver.FindMissingTrayIcons(existing);
				if (missing.Count > 0)
				{
					PostToShellDispatcher(() => RestoreMissingTrayIcons(missing));
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Taskbar: looking for tray icons that did not come: " + exception.Message);
			}
		});
	}

	private void RestoreMissingTrayIcons(IReadOnlyList<MissedIcon> missing)
	{
		if (_stopped || _suspended)
		{
			return;
		}
		NotificationArea? notificationArea = _notificationArea;
		if (notificationArea == null || notificationArea.IsFailed)
		{
			return;
		}
		foreach (var (record, window) in missing)
		{
			bool present = notificationArea.TrayIcons.Any(candidate => record.Id == Guid.Empty
				? candidate.HWnd == window && candidate.UID == record.Number
				: candidate.GUID == record.Id);
			if (present || !IsWindow(window))
			{
				continue;
			}
			BitmapFrame? bitmapFrame = DecodeTrayIcon(record);
			if (bitmapFrame != null)
			{
				string path = ShellHelper.GetPathForWindowHandle(window);
				if (!TaskbarAppKeyParser.LooksLikeProgramPath(path))
				{
					path = record.ProcessName + ".exe";
				}
				TrayClick? click = TrayIconCache.ResolveClickBehavior(TrayClickSettings.SettingsByIconKey, record.Key);
				NotifyIcon icon = new NotifyIcon(notificationArea, window)
				{
					UID = record.Number,
					GUID = record.Id,
					Title = record.Tip,
					Icon = bitmapFrame,
					Path = path,
					CallbackMessage = (click?.Message ?? 0),
					Version = (click?.Version ?? 0)
				};
				AppLogger.Log($"Taskbar: the tray icon of {GetDisplayFileName(path)} was in Windows' tray only; shown here too ({((!click.HasValue) ? "a left click opens its app" : "clicks go to it")})");
				if (!click.HasValue)
				{
					_trayReregisterTimes[window] = DateTime.UtcNow;
				}
				notificationArea.TrayIcons.Add(icon);
			}
		}
	}

	private static BitmapFrame? DecodeTrayIcon(TrayRecord record)
	{
		try
		{
			byte[] picture = record.Picture ?? throw new ArgumentNullException("buffer");
			using MemoryStream bitmapStream = new MemoryStream(picture);
			BitmapFrame bitmapFrame = BitmapFrame.Create(bitmapStream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
			bitmapFrame.Freeze();
			return bitmapFrame;
		}
		catch (Exception exception) when (exception is NotSupportedException or FileFormatException or ArgumentException or IOException or COMException)
		{
			AppLogger.Log("Taskbar: Windows' picture of " + record.ProcessName + "'s tray icon could not be read: " + exception.Message);
			return null;
		}
	}

	private void ReconcileTrayIcons()
	{
		if (_notificationArea == null || _reconcilingTray || _suspended)
		{
			return;
		}
		_reconcilingTray = true;
		try
		{
			NotifyIcon[] snapshot = _notificationArea.TrayIcons.ToArray();
			foreach (NotifyIcon notifyIcon in snapshot)
			{
				ResolveTrayIconPath(notifyIcon);
				if (!IsWindow(notifyIcon.HWnd))
				{
					_notificationArea.TrayIcons.Remove(notifyIcon);
					_trayReregisterTimes.Remove(notifyIcon.HWnd);
					AppLogger.Log("Taskbar: the tray icon \"" + GetTrayIconLabel(notifyIcon) + "\" went: the window behind it is gone");
				}
				else if (notifyIcon.CallbackMessage == 0 && !notifyIcon.IsHidden && !QuickSettingsIconIds.Contains(notifyIcon.GUID) && !HasLaunchOverride(notifyIcon))
				{
					RequestTrayReregistration(notifyIcon, false);
				}
			}
		}
		finally
		{
			_reconcilingTray = false;
		}
	}

	private void ResolveTrayIconPath(NotifyIcon icon)
	{
		if (!TaskbarAppKeyParser.LooksLikeProgramPath(icon.Path) && !_unknownTrayProcesses.Contains(icon.HWnd))
		{
			string? processName = GetWindowProcessName(icon.HWnd);
			if (processName != null)
			{
				icon.Path = processName;
			}
			else
			{
				_unknownTrayProcesses.Add(icon.HWnd);
			}
		}
	}

	private static string? GetWindowProcessName(nint window)
	{
		if (Win32NativeApi.GetWindowThreadProcessId(window, out var processId) == 0)
		{
			return null;
		}
		try
		{
			using Process process = Process.GetProcessById((int)processId);
			return (process.ProcessName.Length == 0) ? null : (process.ProcessName + ".exe");
		}
		catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
		{
			return null;
		}
	}

	[DllImport("user32.dll", EntryPoint = "IsWindow")]
	private static extern bool IsWindow(nint window);
}
