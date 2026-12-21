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
	private const uint TrayToolbarButtonCountMessage = 1048u;
	private const uint AbortIfHung = 2u;
	private const uint TrayToolbarProbeTimeoutMs = 250u;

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

	private void StartExplorerTrayRefresh()
	{
		StopExplorerTrayRefresh();
		_explorerTrayRefreshAttempt = 0;
		if (!_stopped && !_suspended)
		{
			ScheduleExplorerTrayRefresh(TimeSpan.FromSeconds(TrayExplorerRefreshPolicy.StartupDelaySeconds));
		}
	}

	private void ScheduleExplorerTrayRefresh(TimeSpan delay)
	{
		StopExplorerTrayRefresh();
		if (_stopped || _suspended)
		{
			return;
		}
		_explorerTrayRefreshTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
		{
			Interval = delay
		};
		_explorerTrayRefreshTimer.Tick += delegate
		{
			StopExplorerTrayRefresh();
			if (_stopped || _suspended)
			{
				return;
			}
			bool ownsPrimaryTray = OwnsPrimaryTrayWindow();
			bool imported = !ownsPrimaryTray && ImportExplorerTrayIconsNow();
			_explorerTrayRefreshAttempt = ownsPrimaryTray || imported ? 0 : Math.Min(_explorerTrayRefreshAttempt + 1, 5);
			// A self-owned tray needs no polling; the Explorer import path still refreshes every 2 s.
			double? nextDelaySeconds = TrayExplorerRefreshPolicy.GetNextDelaySeconds(ownsPrimaryTray, imported, _explorerTrayRefreshAttempt);
			if (nextDelaySeconds.HasValue)
			{
				ScheduleExplorerTrayRefresh(TimeSpan.FromSeconds(nextDelaySeconds.Value));
			}
		};
		_explorerTrayRefreshTimer.Start();
	}

	private void StopExplorerTrayRefresh()
	{
		_explorerTrayRefreshTimer?.Stop();
		_explorerTrayRefreshTimer = null;
	}

	private bool ImportExplorerTrayIconsNow()
	{
		NotificationArea? area = _notificationArea;
		ExplorerTrayService? explorerTrayService = _explorerTrayService;
		_explorerImportSeen = 0;
		_explorerImportChanged = false;
		_explorerImportSeenKeys.Clear();
		if (_stopped || _suspended || area == null || area.IsFailed || explorerTrayService == null || !IsExplorerTrayToolbarReady())
		{
			return false;
		}
		try
		{
			InvokeInstanceMethod(explorerTrayService, "Run");
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: reading the live tray from Explorer: " + exception.Message);
			return false;
		}
		if (_explorerImportSeen == 0)
		{
			return false;
		}
		foreach (string staleKey in _explorerTraySnapshots.Keys.Where((string key) => !_explorerImportSeenKeys.Contains(key)).ToList())
		{
			_explorerTraySnapshots.Remove(staleKey);
		}
		if (_explorerImportChanged)
		{
			_trayDirty = true;
			RefreshShellState();
		}
		return true;
	}

	private static bool IsExplorerTrayToolbarReady()
	{
		nint taskbar = Win32NativeApi.FindWindowEx(0, 0, "Shell_TrayWnd", null);
		if (taskbar == 0 || IsOwnWindow(taskbar))
		{
			return false;
		}
		nint notificationArea = Win32NativeApi.FindWindowEx(taskbar, 0, "TrayNotifyWnd", null);
		nint pager = notificationArea == 0 ? 0 : Win32NativeApi.FindWindowEx(notificationArea, 0, "SysPager", null);
		nint toolbar = pager == 0 ? 0 : Win32NativeApi.FindWindowEx(pager, 0, "ToolbarWindow32", null);
		return toolbar != 0 && SendTrayMessageTimeout(toolbar, TrayToolbarButtonCountMessage, 0, 0, AbortIfHung, TrayToolbarProbeTimeoutMs, out _) != 0;
	}

	[DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
	private static extern nint SendTrayMessageTimeout(nint window, uint message, nint wParam, nint lParam, uint flags, uint timeout, out nint result);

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
		if (!OwnsPrimaryTrayWindow())
		{
			ImportExplorerTrayIconsNow();
		}
		List<TrayLiveIcon> liveIcons = area.TrayIcons
			.Where((NotifyIcon icon) => !_restoredTrayIcons.Contains(icon))
			.Select(CreateLiveTrayIconSnapshot)
			.ToList();
		IReadOnlyDictionary<string, TrayClick> clickSettings = TrayClickSettings.SettingsByIconKey;
		ThreadPool.QueueUserWorkItem(delegate
		{
			try
			{
				IReadOnlyList<MissedIcon> missing = HiddenTrayIconResolver.FindMissingTrayIcons(
					liveIcons,
					(string iconKey) => TrayIconCache.ResolveClickBehavior(clickSettings, iconKey),
					(string iconKey) => clickSettings.ContainsKey(iconKey));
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
			NotifyIcon? existing = notificationArea.TrayIcons.FirstOrDefault(candidate => record.Id == Guid.Empty
				? candidate.HWnd == window && candidate.UID == record.Number
				: candidate.GUID == record.Id);
			existing ??= notificationArea.TrayIcons.FirstOrDefault(candidate => _restoredTrayIcons.Contains(candidate)
				&& string.Equals(candidate.Path, missed.ExecutablePath, StringComparison.OrdinalIgnoreCase));
			if (existing != null && !_restoredTrayIcons.Contains(existing))
			{
				AppLogger.Log($"Taskbar: not restoring remembered tray icon {DescribeTrayHistory(missed)}: a live tray item already owns that identity");
				continue;
			}
			BitmapFrame? bitmapFrame = DecodeRestoredTrayIcon(record, missed.ExecutablePath, out string iconSource);
			if (bitmapFrame != null)
			{
				string guid = record.Id == Guid.Empty ? "none" : record.Id.ToString("D");
				if (existing != null)
				{
					ApplyRestoredTrayIcon(existing, window, record, click, missed.ExecutablePath, bitmapFrame);
					AppLogger.Log($"Taskbar: the tray icon of {GetDisplayFileName(missed.ExecutablePath)} was refreshed from Windows' tray history (path={missed.ExecutablePath}, UID={record.Number}, GUID={guid}, snapshot=yes, icon={iconSource}, callback=0x{click.Message:X})");
				}
				else
				{
					NotifyIcon icon = new NotifyIcon(notificationArea, window);
					ApplyRestoredTrayIcon(icon, window, record, click, missed.ExecutablePath, bitmapFrame);
					AppLogger.Log($"Taskbar: the tray icon of {GetDisplayFileName(missed.ExecutablePath)} was in Windows' tray only; restored with clicks (path={missed.ExecutablePath}, UID={record.Number}, GUID={guid}, snapshot=yes, icon={iconSource}, callback=0x{click.Message:X}, historyRecords={missed.Candidate.HistoryRecordCount}, deduplicated={missed.Candidate.HistoryRecordCount > 1})");
					notificationArea.TrayIcons.Add(icon);
				}
			}
		}
	}

	private void ApplyRestoredTrayIcon(NotifyIcon icon, nint window, TrayRecord record, TrayClick click, string executablePath, BitmapFrame bitmapFrame)
	{
		icon.HWnd = window;
		icon.UID = record.Number;
		icon.GUID = record.Id;
		icon.Title = record.Tip;
		icon.Icon = bitmapFrame;
		icon.Path = executablePath;
		icon.CallbackMessage = click.Message;
		icon.Version = click.Version;
		_restoredTrayIcons.Add(icon);
	}

	private bool HasLiveTrayIconFor(NotificationArea area, MissedIcon missed)
	{
		string recordKey = missed.Record.Key;
		foreach (NotifyIcon icon in area.TrayIcons)
		{
			if (_restoredTrayIcons.Contains(icon))
			{
				continue;
			}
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

	private void DropRestoredIconsReplacedByLive(NotificationArea area)
	{
		if (_restoredTrayIcons.Count == 0)
		{
			return;
		}
		Dictionary<string, nint>? liveWindowsByPath = null;
		foreach (NotifyIcon icon in area.TrayIcons)
		{
			if (_restoredTrayIcons.Contains(icon))
			{
				continue;
			}
			string executablePath = GetLiveIconExecutablePath(icon);
			if (executablePath.Length > 0)
			{
				(liveWindowsByPath ??= new Dictionary<string, nint>(StringComparer.OrdinalIgnoreCase)).TryAdd(executablePath, icon.HWnd);
			}
		}
		if (liveWindowsByPath == null)
		{
			return;
		}
		List<NotifyIcon>? superseded = null;
		foreach (NotifyIcon restored in _restoredTrayIcons)
		{
			string executablePath = HiddenTrayIconResolver.NormalizeExecutablePath(restored.Path);
			if (executablePath.Length > 0 && liveWindowsByPath.ContainsKey(executablePath))
			{
				(superseded ??= new List<NotifyIcon>()).Add(restored);
			}
		}
		if (superseded == null)
		{
			return;
		}
		foreach (NotifyIcon restored in superseded)
		{
			string executablePath = HiddenTrayIconResolver.NormalizeExecutablePath(restored.Path);
			liveWindowsByPath.TryGetValue(executablePath, out nint liveWindow);
			area.TrayIcons.Remove(restored);
			_restoredTrayIcons.Remove(restored);
			_trayReregisterTimes.Remove(restored.HWnd);
			AppLogger.Log($"Taskbar: dropped restored tray icon of {GetDisplayFileName(restored.Path)} because its live icon came back (window=0x{restored.HWnd:X} -> 0x{liveWindow:X})");
		}
	}

	private static string GetLiveIconExecutablePath(NotifyIcon icon)
	{
		int processId = 0;
		if (icon.HWnd != 0 && Win32NativeApi.GetWindowThreadProcessId(icon.HWnd, out uint ownerProcessId) != 0)
		{
			processId = (int)ownerProcessId;
		}
		string executablePath = processId > 0 ? HiddenTrayIconResolver.GetCanonicalProcessExecutablePath(processId) : "";
		return executablePath.Length > 0 ? executablePath : HiddenTrayIconResolver.NormalizeExecutablePath(icon.Path);
	}

	private static string DescribeTrayHistory(MissedIcon missed)
	{
		TrayRecord record = missed.Record;
		string guid = record.Id == Guid.Empty ? "none" : record.Id.ToString("D");
		return $"\"{missed.ExecutablePath}\" (UID={record.Number}, GUID={guid}, snapshot={(record.Picture is { Length: > 0 } ? "yes" : "no")}, historyRecords={missed.Candidate.HistoryRecordCount}, deduplicated={missed.Candidate.HistoryRecordCount > 1})";
	}

	private BitmapFrame? DecodeRestoredTrayIcon(TrayRecord record, string executablePath, out string iconSource)
	{
		byte[]? kept = _trayIconPictures.Find(record.Key, executablePath);
		if (kept != null)
		{
			BitmapFrame? cached = DecodeTrayPicture(kept, "Glimbar's kept picture of " + record.ProcessName + "'s tray icon could not be read");
			if (cached != null)
			{
				iconSource = "cache";
				return cached;
			}
		}
		iconSource = "snapshot";
		return DecodeTrayPicture(record.Picture, "Windows' picture of " + record.ProcessName + "'s tray icon could not be read");
	}

	private static BitmapFrame? DecodeTrayPicture(byte[]? picture, string failureMessage)
	{
		try
		{
			using MemoryStream bitmapStream = new MemoryStream(picture ?? throw new ArgumentNullException("buffer"));
			BitmapFrame bitmapFrame = BitmapFrame.Create(bitmapStream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
			bitmapFrame.Freeze();
			return bitmapFrame;
		}
		catch (Exception exception) when (exception is NotSupportedException or FileFormatException or ArgumentException or IOException or COMException)
		{
			AppLogger.Log("Taskbar: " + failureMessage + ": " + exception.Message);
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
					_restoredTrayIcons.Remove(notifyIcon);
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
