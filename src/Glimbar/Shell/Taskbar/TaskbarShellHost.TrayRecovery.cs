using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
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
		List<TrayLiveIcon> liveIcons = area.TrayIcons.Select(CreateLiveTrayIconSnapshot).ToList();
		IReadOnlyDictionary<string, TrayClick> clickSettings = TrayClickSettings.SettingsByIconKey;
		ThreadPool.QueueUserWorkItem(delegate
		{
			try
			{
				IReadOnlyList<MissedIcon> missing = HiddenTrayIconResolver.FindMissingTrayIcons(
					liveIcons,
					(string iconKey) => TrayIconCache.ResolveClickBehavior(clickSettings, iconKey));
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

	private static TrayLiveIcon CreateLiveTrayIconSnapshot(NotifyIcon icon)
	{
		int processId = 0;
		if (icon.HWnd != 0 && Win32NativeApi.GetWindowThreadProcessId(icon.HWnd, out uint ownerProcessId) != 0)
		{
			processId = (int)ownerProcessId;
		}
		return new TrayLiveIcon(icon.HWnd, icon.UID, icon.GUID, icon.Path, processId);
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
		foreach (MissedIcon missed in missing)
		{
			TrayRecord record = missed.Record;
			nint window = missed.Window;
			if (!IsWindow(window))
			{
				continue;
			}
			if (Win32NativeApi.GetWindowThreadProcessId(window, out uint ownerProcessId) == 0
				|| !missed.ProcessIds.Contains((int)ownerProcessId))
			{
				AppLogger.Log($"Taskbar: not restoring remembered tray icon {DescribeTrayHistory(missed)}: its owner window no longer belongs to the verified process");
				continue;
			}
			if (HasLiveTrayIconFor(notificationArea, missed))
			{
				AppLogger.Log($"Taskbar: not restoring remembered tray icon {DescribeTrayHistory(missed)}: a live tray icon for this executable appeared before recovery");
				continue;
			}
			TrayClick click = missed.Click;
			if (!TrayIconCache.IsUsableClick(click))
			{
				AppLogger.Log($"Taskbar: not restoring remembered tray icon {DescribeTrayHistory(missed)}: no reliable click callback is known");
				continue;
			}
			bool present = notificationArea.TrayIcons.Any(candidate => record.Id == Guid.Empty
				? candidate.HWnd == window && candidate.UID == record.Number
				: candidate.GUID == record.Id);
			if (present)
			{
				AppLogger.Log($"Taskbar: not restoring remembered tray icon {DescribeTrayHistory(missed)}: a live tray item already owns that identity");
				continue;
			}
			BitmapFrame? bitmapFrame = DecodeTrayIcon(record);
			if (bitmapFrame != null)
			{
				NotifyIcon icon = new NotifyIcon(notificationArea, window)
				{
					UID = record.Number,
					GUID = record.Id,
					Title = record.Tip,
					Icon = bitmapFrame,
					Path = missed.ExecutablePath,
					CallbackMessage = click.Message,
					Version = click.Version
				};
				string guid = record.Id == Guid.Empty ? "none" : record.Id.ToString("D");
				AppLogger.Log($"Taskbar: the tray icon of {GetDisplayFileName(missed.ExecutablePath)} was in Windows' tray only; restored with clicks (path={missed.ExecutablePath}, UID={record.Number}, GUID={guid}, snapshot=yes, callback=0x{click.Message:X}, historyRecords={missed.Candidate.HistoryRecordCount}, deduplicated={missed.Candidate.HistoryRecordCount > 1})");
				notificationArea.TrayIcons.Add(icon);
			}
		}
	}

	private static bool HasLiveTrayIconFor(NotificationArea area, MissedIcon missed)
	{
		string recordKey = missed.Record.Key;
		foreach (NotifyIcon icon in area.TrayIcons)
		{
			if (missed.Record.Id == Guid.Empty)
			{
				if (icon.HWnd == missed.Window && icon.UID == missed.Record.Number)
				{
					return true;
				}
			}
			else if (icon.GUID == missed.Record.Id)
			{
				return true;
			}
			if (TaskbarAppKeyParser.BuildTrayIconKey(icon.Path, icon.GUID, icon.UID).Equals(recordKey, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
			int processId = 0;
			if (icon.HWnd != 0 && Win32NativeApi.GetWindowThreadProcessId(icon.HWnd, out uint ownerProcessId) != 0)
			{
				processId = (int)ownerProcessId;
				if (missed.ProcessIds.Contains(processId))
				{
					return true;
				}
			}
			string executablePath = processId > 0 ? HiddenTrayIconResolver.GetCanonicalProcessExecutablePath(processId) : "";
			if (executablePath.Length == 0)
			{
				executablePath = HiddenTrayIconResolver.NormalizeExecutablePath(icon.Path);
			}
			if (executablePath.Length > 0 && executablePath.Equals(missed.ExecutablePath, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		return false;
	}

	private static string DescribeTrayHistory(MissedIcon missed)
	{
		TrayRecord record = missed.Record;
		string guid = record.Id == Guid.Empty ? "none" : record.Id.ToString("D");
		return $"\"{missed.ExecutablePath}\" (UID={record.Number}, GUID={guid}, snapshot={(record.Picture is { Length: > 0 } ? "yes" : "no")}, historyRecords={missed.Candidate.HistoryRecordCount}, deduplicated={missed.Candidate.HistoryRecordCount > 1})";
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
			for (int index = 0; index < _notificationArea.TrayIcons.Count;)
			{
				NotifyIcon notifyIcon = _notificationArea.TrayIcons[index];
				ResolveTrayIconPath(notifyIcon);
				if (!IsWindow(notifyIcon.HWnd))
				{
					_notificationArea.TrayIcons.Remove(notifyIcon);
					_trayReregisterTimes.Remove(notifyIcon.HWnd);
					AppLogger.Log("Taskbar: the tray icon \"" + GetTrayIconLabel(notifyIcon) + "\" went: the window behind it is gone");
				}
				else
				{
					if (notifyIcon.CallbackMessage == 0 && !notifyIcon.IsHidden && !QuickSettingsIconIds.Contains(notifyIcon.GUID) && !HasLaunchOverride(notifyIcon))
					{
						RequestTrayReregistration(notifyIcon, false);
					}
					index++;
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
