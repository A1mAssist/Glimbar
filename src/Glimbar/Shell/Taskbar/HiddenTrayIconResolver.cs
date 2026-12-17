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

	private static readonly nint MessageOnlyWindowParent = -3;

	private static int _legacyTrayHistoryNoticeLogged;

	public static IReadOnlyList<MissedIcon> FindMissingTrayIcons(IReadOnlySet<string> existingIconKeys)
	{
		List<TrayRecord> records = ReadTrayRecords();
		if (records.Count == 0)
		{
			return Array.Empty<MissedIcon>();
		}
		nint taskbarWindow = FindExplorerTaskbarWindow();
		if (taskbarWindow == 0)
		{
			return Array.Empty<MissedIcon>();
		}
		Dictionary<string, int[]> processIdsByName = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
		IReadOnlyList<TrayRecord> missingRecords = TrayIconExtractor.SelectMissingTrayIcons(records, existingIconKeys, (string processName) => GetProcessIdsByName(processIdsByName, processName).Length != 0);
		if (missingRecords.Count == 0)
		{
			return Array.Empty<MissedIcon>();
		}
		Dictionary<int, List<nint>> windowsByProcess = CollectWindowsByProcess((from processId in missingRecords.SelectMany((TrayRecord record) => processIdsByName[record.ProcessName])
																				where processId != Environment.ProcessId
																				select processId).ToHashSet());
		List<MissedIcon> missingIcons = new List<MissedIcon>();
		int queryCount = 0;
		foreach (TrayRecord trayRecord in missingRecords)
		{
			List<nint> ownerWindows = processIdsByName[trayRecord.ProcessName].SelectMany((int key) => windowsByProcess.GetValueOrDefault(key, new List<nint>())).ToList();
			if (ownerWindows.Count == 0)
			{
				continue;
			}
			if (trayRecord.Id != Guid.Empty)
			{
				if (++queryCount <= 400 && (QueryTrayIconPresence(taskbarWindow, trayRecord, 0) ?? false))
				{
					missingIcons.Add(new MissedIcon(trayRecord, ownerWindows[0]));
				}
				continue;
			}
			foreach (nint ownerWindow in ownerWindows)
			{
				if (++queryCount > 400)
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
					missingIcons.Add(new MissedIcon(trayRecord, ownerWindow));
					break;
				}
			}
		}
		return missingIcons;
	}

	private static int[] GetProcessIdsByName(Dictionary<string, int[]> processIdsByName, string processName)
	{
		if (processIdsByName.TryGetValue(processName, out int[]? processIds))
		{
			return processIds;
		}
		Process[] processesByName = Process.GetProcessesByName(processName);
		processIds = processesByName.Select((Process process) => process.Id).ToArray();
		foreach (Process process in processesByName)
		{
			process.Dispose();
		}
		return processIdsByName[processName] = processIds;
	}

	private static nint FindExplorerTaskbarWindow()
	{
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
