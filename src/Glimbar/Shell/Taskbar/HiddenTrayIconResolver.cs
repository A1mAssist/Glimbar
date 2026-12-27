using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;
using Microsoft.Win32;
using Glimbar.App;
using Glimbar.Core.Security;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Shell.Taskbar;

internal static class HiddenTrayIconResolver
{
	private struct NotifyIconQueryResult
	{
		public nint DataIdentifier;

		public int DataSize;

		public nint DataPointer;
	}

	private const string NotifyIconSettingsPath = "Control Panel\\NotifyIconSettings";

	private const string LegacyTrayNotifyPath = "Software\\Classes\\Local Settings\\Software\\Microsoft\\Windows\\CurrentVersion\\TrayNotify";

	private const uint CopyDataMessage = 74u;

	private const uint AbortIfHung = 2u;

	private const uint IconQueryTimeoutMs = 300u;

	private const int MaxIconQueries = 400;

	private const int MaxNudgedCandidates = 8;

	private static readonly int[] ReRegistrationCheckDelaysMs = [80, 160, 320];

	private static readonly nint MessageOnlyWindowParent = -3;

	private const uint ProcessQueryLimitedInformation = 4096u;

	private static int _legacyTrayHistoryNoticeLogged;

	public static IReadOnlyList<MissedIcon> FindMissingTrayIcons(IReadOnlyList<TrayLiveIcon> liveIcons,
		Func<string, TrayClick?> resolveClick, Func<string, bool> hasLearnedClick, RejectionLog log, Func<bool> superseded,
		bool nativeTaskbar)
	{
		if (superseded()) return [];
		using var rejections = new RejectionLog.Scan(log, AppLogger.Log, superseded);
		List<TrayRecord> records = ReadTrayRecords();
		if (records.Count == 0 || superseded())
		{
			return Array.Empty<MissedIcon>();
		}
		IReadOnlyList<TrayLiveIcon> resolvedLiveIcons = ResolveLiveTrayIcons(liveIcons);
		var processes = IndexProcesses(records);
		TrayRecoverySelection selection = TrayIconExtractor.SelectMissingTrayIcons(
			records,
			resolvedLiveIcons,
			processName => processes.GetValueOrDefault(processName) ?? [],
			NormalizeExecutablePath,
			resolveClick);
		if (superseded()) return [];
		foreach (var rejection in selection.Rejections) rejections.Reject(rejection);
		if (selection.Candidates.Count == 0)
		{
			return Array.Empty<MissedIcon>();
		}
		nint taskbarWindow = FindRecoveryTray(nativeTaskbar);
		if (taskbarWindow == 0)
		{
			return Array.Empty<MissedIcon>();
		}
		Dictionary<int, List<nint>> windowsByProcess = CollectWindowsByProcess(selection.Candidates
			.SelectMany((TrayRecoveryCandidate candidate) => candidate.ProcessIds)
			.Where((int processId) => processId != Environment.ProcessId)
			.ToHashSet());
		List<MissedIcon> missingIcons = new List<MissedIcon>();
		int queryCount = 0;
		int nudgedCandidates = 0;
		foreach (TrayRecoveryCandidate candidate in selection.Candidates)
		{
			if (superseded()) return [];
			TrayRecord trayRecord = candidate.Record;
			List<nint> ownerWindows = candidate.ProcessIds
				.SelectMany(processId => windowsByProcess.GetValueOrDefault(processId) ?? [])
				.Distinct()
				.ToList();
			if (ownerWindows.Count == 0)
			{
				rejections.Reject(trayRecord, candidate.ExecutablePath, "its verified process exposes no window");
				continue;
			}
			if (trayRecord.Id != Guid.Empty)
			{
				if (ownerWindows.Count != 1)
				{
					rejections.Reject(trayRecord, candidate.ExecutablePath, $"{ownerWindows.Count} owner windows cannot be told apart for a GUID icon");
					continue;
				}
				bool present = ++queryCount <= MaxIconQueries && (QueryTrayIconPresence(taskbarWindow, trayRecord, 0) ?? false);
				bool askedToRegister = false;
				if (!nativeTaskbar && !present && queryCount < MaxIconQueries && nudgedCandidates < MaxNudgedCandidates)
				{
					askedToRegister = true;
					nudgedCandidates++;
					present = AskToRegisterAndWait(taskbarWindow, trayRecord, ownerWindows, null, superseded, ref queryCount,
						out _, out bool reachable);
					if (!reachable)
					{
						return missingIcons;
					}
				}
				if (present)
				{
					LogReRegisteredIfNeeded(candidate, askedToRegister);
					LogCandidateKept(candidate);
					missingIcons.Add(new MissedIcon(candidate, ownerWindows[0]));
				}
				else
				{
					rejections.Absent(candidate, askedToRegister);
				}
				continue;
			}
			bool found = false;
			nint foundWindow = 0;
			foreach (nint ownerWindow in ownerWindows)
			{
				if (superseded()) return [];
				if (++queryCount > MaxIconQueries)
				{
					break;
				}
				bool? isPresent = QueryTrayIconPresence(taskbarWindow, trayRecord, ownerWindow);
				if (!isPresent.HasValue)
				{
					return missingIcons;
				}
				if (isPresent == true)
				{
					foundWindow = ownerWindow;
					found = true;
					break;
				}
			}
			bool nudgeAttempted = false;
			if (!nativeTaskbar && !found && queryCount < MaxIconQueries && nudgedCandidates < MaxNudgedCandidates)
			{
				nudgeAttempted = true;
				nudgedCandidates++;
				found = AskToRegisterAndWait(taskbarWindow, trayRecord, ownerWindows, ownerWindows, superseded, ref queryCount,
					out foundWindow, out bool reachable);
				if (!reachable)
					return missingIcons;
			}
			if (found)
			{
				LogReRegisteredIfNeeded(candidate, nudgeAttempted);
				LogCandidateKept(candidate);
				missingIcons.Add(new MissedIcon(candidate, foundWindow));
			}
			else if (!nativeTaskbar && hasLearnedClick(trayRecord.Key) && SelectFallbackOwnerWindow(ownerWindows, candidate.Click.Window) is var fallbackWindow && fallbackWindow != 0)
			{
				LogCandidateRestoredFromSnapshot(candidate, fallbackWindow);
				missingIcons.Add(new MissedIcon(candidate, fallbackWindow));
			}
			else if (queryCount <= MaxIconQueries)
			{
				rejections.Absent(candidate, nudgeAttempted);
			}
		}
		return missingIcons;
	}

	private static bool AskToRegisterAndWait(nint taskbarWindow, TrayRecord trayRecord,
		IReadOnlyList<nint> ownerWindows, IReadOnlyList<nint>? queryWindows, Func<bool> superseded, ref int queryCount,
		out nint presentWindow, out bool reachable)
	{
		presentWindow = 0;
		reachable = false;
		if (superseded()) return false;
		TaskbarMessageWindow.NotifyTaskbarWindows(ownerWindows);
		reachable = true;
		foreach (int delay in ReRegistrationCheckDelaysMs)
		{
			Thread.Sleep(delay);
			if (superseded()) { reachable = false; return false; }
			if (queryWindows is null)
			{
				if (++queryCount > MaxIconQueries)
					return false;
				bool? present = QueryTrayIconPresence(taskbarWindow, trayRecord, 0);
				if (!present.HasValue)
				{
					reachable = false;
					return false;
				}
				if (present.Value)
					return true;
				continue;
			}
			foreach (nint ownerWindow in queryWindows)
			{
				if (superseded()) { reachable = false; return false; }
				if (++queryCount > MaxIconQueries)
					return false;
				bool? present = QueryTrayIconPresence(taskbarWindow, trayRecord, ownerWindow);
				if (!present.HasValue)
				{
					reachable = false;
					return false;
				}
				if (present.Value)
				{
					presentWindow = ownerWindow;
					return true;
				}
			}
		}
		return false;
	}

	internal static string NormalizeExecutablePath(string? path)
	{
		return KnownFolderPath.CanonicalizeExecutablePath(
			path,
			Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
			KnownFolderResolver.GetFolderPath);
	}

	internal static string GetCanonicalProcessExecutablePath(int processId)
	{
		string? imagePath = GetProcessImagePath(processId);
		return imagePath == null ? "" : NormalizeExecutablePath(imagePath);
	}

	private static IReadOnlyList<TrayLiveIcon> ResolveLiveTrayIcons(IReadOnlyList<TrayLiveIcon> liveIcons)
	{
		List<TrayLiveIcon> resolved = new List<TrayLiveIcon>(liveIcons.Count);
		foreach (TrayLiveIcon liveIcon in liveIcons)
		{
			int processId = liveIcon.ProcessId;
			if (processId <= 0 && liveIcon.Window != 0 && Win32NativeApi.GetWindowThreadProcessId(liveIcon.Window, out uint ownerProcessId) != 0)
			{
				processId = (int)ownerProcessId;
			}
			string executablePath = processId > 0 ? GetCanonicalProcessExecutablePath(processId) : "";
			if (executablePath.Length == 0)
			{
				executablePath = NormalizeExecutablePath(liveIcon.Program);
			}
			resolved.Add(liveIcon with
			{
				ProcessId = processId,
				ExecutablePath = executablePath
			});
		}
		return resolved;
	}

	// GetProcessesByName enumerates the entire process table for each remembered executable.
	// Capture only this scan's candidates. The selector still checks the complete image path.
	private static Dictionary<string, List<TrayProcessImage>> IndexProcesses(List<TrayRecord> records)
	{
		var index = new Dictionary<string, List<TrayProcessImage>>(StringComparer.OrdinalIgnoreCase);
		foreach (var record in records)
		{
			if (record.Picture is not { Length: > 0 }) continue;
			var name = record.ProcessName;
			if (name.Length > 0 && !name.Equals("explorer", StringComparison.OrdinalIgnoreCase)) index.TryAdd(name, []);
		}
		if (index.Count == 0) return index;
		foreach (var process in Process.GetProcesses())
		{
			using (process)
			{
				try
				{
					if (!index.TryGetValue(process.ProcessName, out var images)) continue;
					string? path = GetProcessImagePath(process.Id);
					if (!string.IsNullOrWhiteSpace(path)) images.Add(new TrayProcessImage(process.Id, path));
				}
				catch (InvalidOperationException) { } // Exited during enumeration.
			}
		}
		return index;
	}

	private static string? GetProcessImagePath(int processId)
	{
		if (processId <= 0)
		{
			return null;
		}
		nint processHandle = Win32NativeApi.OpenProcess(ProcessQueryLimitedInformation, false, (uint)processId);
		if (processHandle == 0)
		{
			return null;
		}
		try
		{
			char[] imagePath = new char[1024];
			uint imagePathLength = (uint)imagePath.Length;
			return Win32NativeApi.QueryFullProcessImageName(processHandle, 0u, imagePath, ref imagePathLength) && imagePathLength != 0
				? new string(imagePath, 0, (int)imagePathLength)
				: null;
		}
		finally
		{
			Win32NativeApi.CloseHandle(processHandle);
		}
	}

	internal sealed class RejectionLog
	{
		private readonly record struct Entry(string Path, uint Number, Guid Id, bool Snapshot, string Reason);
		private HashSet<Entry> _last = [];

		internal sealed class Scan(RejectionLog log, Action<string> write, Func<bool> superseded) : IDisposable
		{
			private readonly HashSet<Entry> _current = [];
			private int _repeats;

			internal void Reject(TrayRecoveryRejection rejection) =>
				Reject(rejection.Record, rejection.ExecutablePath, DescribeReason(rejection.Reason));

			internal void Absent(TrayRecoveryCandidate candidate, bool askedToRegister) => Reject(candidate.Record,
				candidate.ExecutablePath, askedToRegister
					? "Windows' tray no longer holds that icon for its owner window even after TaskbarCreated was sent to its verified windows"
					: "Windows' tray no longer holds that icon for its owner window");

			internal void Reject(TrayRecord record, string path, string reason)
			{
				if (path.Length == 0) path = record.Program;
				var entry = new Entry(path, record.Number, record.Id, record.Picture is { Length: > 0 }, reason);
				if (!_current.Add(entry) || log._last.Contains(entry)) { _repeats++; return; }
				write($"Taskbar: not restoring remembered tray icon {DescribeRecord(record, path)}: {reason}");
			}

			public void Dispose()
			{
				if (superseded()) return;
				log._last = _current;
				if (_repeats > 0) write($"Taskbar: {_repeats} repeated tray history rejection(s) omitted");
			}
		}

		private static string DescribeReason(TrayRecoverySkipReason reason) => reason switch
			{
				TrayRecoverySkipReason.InvalidSnapshot => "Windows saved no icon snapshot",
				TrayRecoverySkipReason.InvalidPath => "its executable path could not be resolved",
				TrayRecoverySkipReason.NotRunning => "no running process uses that executable image path",
				TrayRecoverySkipReason.AlreadyLive => "that executable already has a live tray icon; duplicate history discarded",
				TrayRecoverySkipReason.NoClickBehavior => "no reliable click callback is known",
				_ => "the record was rejected"
			};
	}

	private static void LogCandidateKept(TrayRecoveryCandidate candidate)
	{
		string deduplication = candidate.HistoryRecordCount > 1
			? $"{candidate.HistoryRecordCount} history records deduplicated to one executable candidate"
			: "one history record for this executable path";
		AppLogger.Log($"Taskbar: Windows still holds {DescribeRecord(candidate.Record, candidate.ExecutablePath)} in its tray; {deduplication}");
	}

	private static void LogReRegisteredIfNeeded(TrayRecoveryCandidate candidate, bool askedToRegister)
	{
		if (askedToRegister)
		{
			AppLogger.Log($"Taskbar: {Path.GetFileName(candidate.ExecutablePath)} registered its tray icon again after being asked");
		}
	}

	private static void LogCandidateRestoredFromSnapshot(TrayRecoveryCandidate candidate, nint ownerWindow)
	{
		string guid = candidate.Record.Id == Guid.Empty ? "none" : candidate.Record.Id.ToString("D");
		AppLogger.Log($"Taskbar: restoring {Path.GetFileName(candidate.ExecutablePath)} from its remembered tray icon because the running app did not register again (path={candidate.ExecutablePath}, UID={candidate.Record.Number}, GUID={guid}, window=0x{ownerWindow:X}, callback=0x{candidate.Click.Message:X})");
	}

	private static nint SelectFallbackOwnerWindow(IReadOnlyList<nint> ownerWindows, nint rememberedWindow)
	{
		List<TrayRecoveryWindow> windows = new(ownerWindows.Count);
		char[] className = new char[128];
		char[] title = new char[256];
		foreach (nint ownerWindow in ownerWindows)
		{
			if (Win32NativeApi.GetWindowThreadProcessId(ownerWindow, out uint processId) == 0 || processId == 0)
			{
				continue;
			}
			int length = Win32NativeApi.GetClassName(ownerWindow, className, className.Length);
			string name = length > 0 ? new string(className, 0, length) : "";
			int titleLength = WindowTitleReader.Read(ownerWindow, title);
			string windowTitle = titleLength > 0 ? new string(title, 0, titleLength) : "";
			bool hasArea = Win32NativeApi.GetWindowRect(ownerWindow, out NativeRect rect)
				&& (rect.Right > rect.Left || rect.Bottom > rect.Top);
			windows.Add(new TrayRecoveryWindow(ownerWindow, (int)processId, name, windowTitle, hasArea));
		}
		return TrayRecoveryFallbackPolicy.SelectOwnerWindow(windows, rememberedWindow);
	}

	private static string DescribeRecord(TrayRecord record, string executablePath)
	{
		string displayPath = executablePath.Length > 0 ? executablePath : record.Program;
		string guid = record.Id == Guid.Empty ? "none" : record.Id.ToString("D");
		string snapshot = record.Picture is { Length: > 0 } ? "yes" : "no";
		return $"\"{displayPath}\" (UID={record.Number}, GUID={guid}, snapshot={snapshot})";
	}

	private static nint FindRecoveryTray(bool nativeTaskbar)
	{
		// Match Shell_NotifyIconGetRect's primary tray. Only the replacement Dock
		// must skip its own tray and ask Explorer for missing registrations.
		if (nativeTaskbar) return Win32NativeApi.FindWindowEx(0, 0, "Shell_TrayWnd", null);
		nint shellWindow = GetShellWindow();
		if (shellWindow == 0 || Win32NativeApi.GetWindowThreadProcessId(shellWindow, out uint shellProcessId) == 0)
		{
			return 0;
		}
		for (nint trayWindow = Win32NativeApi.FindWindowEx(0, 0, "Shell_TrayWnd", null); trayWindow != 0; trayWindow = Win32NativeApi.FindWindowEx(0, trayWindow, "Shell_TrayWnd", null))
		{
			if (Win32NativeApi.GetWindowThreadProcessId(trayWindow, out uint ownerProcessId) != 0 && ownerProcessId == shellProcessId)
			{
				return trayWindow;
			}
		}
		return 0;
	}

	private static Dictionary<int, List<nint>> CollectWindowsByProcess(HashSet<int> processIds)
	{
		var windows = new Dictionary<int, List<nint>>();
		void Collect(nint handle)
		{
			if (Win32NativeApi.GetWindowThreadProcessId(handle, out var pid) == 0 || !processIds.Contains((int)pid))
				return;
			if (!windows.TryGetValue((int)pid, out var handles))
				windows[(int)pid] = handles = new List<nint>();
			handles.Add(handle);
		}

		Win32NativeApi.EnumWindows((handle, _) =>
		{
			Collect(handle);
			return true;
		}, 0);
		for (nint handle = Win32NativeApi.FindWindowEx(MessageOnlyWindowParent, 0, null, null); handle != 0; handle = Win32NativeApi.FindWindowEx(MessageOnlyWindowParent, handle, null, null))
		{
			Collect(handle);
		}
		return windows;
	}

	private static bool? QueryTrayIconPresence(nint taskbar, TrayRecord icon, nint ownerWindow)
	{
		byte[] query = TrayIconExtractor.BuildNotifyIconQuery((int)ownerWindow, icon.Number, icon.Id);
		GCHandle pinnedQuery = GCHandle.Alloc(query, GCHandleType.Pinned);
		try
		{
			var copyData = new NotifyIconQueryResult
			{
				DataIdentifier = 3,
				DataSize = query.Length,
				DataPointer = pinnedQuery.AddrOfPinnedObject()
			};
			nint sent = SendMessageTimeoutW(taskbar, CopyDataMessage, ownerWindow, ref copyData,
				AbortIfHung, IconQueryTimeoutMs, out nint result);
			return sent == 0 ? null : result != 0;
		}
		finally
		{
			pinnedQuery.Free();
		}
	}

	private static List<TrayRecord> ReadTrayRecords()
	{
		List<TrayRecord> records = new List<TrayRecord>();
		if (PinnedAppListReader.IsValidCount(Environment.OSVersion.Version.Build))
		{
			LogLegacyTrayHistoryIfPresent();
			return records;
		}

		try
		{
			using RegistryKey? settingsKey = Registry.CurrentUser.OpenSubKey(NotifyIconSettingsPath);
			if (settingsKey is null)
			{
				return records;
			}
			foreach (string name in settingsKey.GetSubKeyNames())
			{
				using RegistryKey? iconKey = settingsKey.OpenSubKey(name);
				if (iconKey?.GetValue("ExecutablePath") is string executablePath)
				{
					Guid.TryParse(iconKey.GetValue("IconGuid") as string, out var iconId);
					int? uid = iconKey.GetValue("UID") as int?;
					if (iconId != Guid.Empty || uid.HasValue)
					{
						records.Add(new TrayRecord(executablePath, iconId, (uint)uid.GetValueOrDefault(), (iconKey.GetValue("InitialTooltip") as string) ?? "", iconKey.GetValue("IconSnapshot") as byte[]));
					}
				}
			}
		}
		catch (Exception exception) when (exception is SecurityException or IOException or UnauthorizedAccessException)
		{
			AppLogger.Log("Taskbar: the tray icons Windows remembers could not be read: " + exception.Message);
		}
		return records;
	}

	private static void LogLegacyTrayHistoryIfPresent()
	{
		try
		{
			using RegistryKey? trayKey = Registry.CurrentUser.OpenSubKey(LegacyTrayNotifyPath);
			if (trayKey?.GetValue("IconStreams") is not byte[] iconStreams || iconStreams.Length == 0)
			{
				return;
			}

			TrayIconStreamsParseResult parsed = TrayIconStreamsReader.Parse(iconStreams);
			if (Interlocked.Exchange(ref _legacyTrayHistoryNoticeLogged, 1) != 0)
			{
				return;
			}

			if (parsed.IsRecognized && parsed.Entries.Count > 0)
			{
				AppLogger.Log($"Taskbar: Windows 10 remembers {parsed.Entries.Count} tray icon(s) in IconStreams, but the legacy stream has no icon picture or verified icon identifier; missing icons are not reconstructed with a guessed image or click target");
			}
			else
			{
				AppLogger.Log("Taskbar: Windows 10's legacy tray icon history is not in a recognized format; missing tray icons cannot be recovered from it");
			}
		}
		catch (Exception exception) when (exception is SecurityException or IOException or UnauthorizedAccessException)
		{
			AppLogger.Log("Taskbar: Windows 10's legacy tray icon history could not be read: " + exception.Message);
		}
	}

	[DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
	private static extern nint SendMessageTimeoutW(nint windowHandle, uint message, nint wParam, ref NotifyIconQueryResult copyData, uint flags, uint timeoutMs, out nint result);

	[DllImport("user32.dll", EntryPoint = "GetShellWindow")]
	private static extern nint GetShellWindow();
}
