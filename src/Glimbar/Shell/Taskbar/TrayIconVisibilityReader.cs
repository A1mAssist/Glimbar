using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Microsoft.Win32;
using Glimbar.Core.Security;

namespace Glimbar.Shell.Taskbar;

internal readonly record struct TrayIconRegistryEntry(
	ulong OrderId,
	string? ExecutablePath,
	string? IconGuid,
	int? IconId,
	bool IsPromoted);

internal sealed record TrayIconVisibilitySnapshot(
	IReadOnlySet<string> VisibleKeys,
	IReadOnlyDictionary<string, int> OrderByKey);

internal static class TrayIconVisibilityReader
{
	private const string _notifyIconSettingsPath = "Control Panel\\NotifyIconSettings";

	private const string _explorerRegistryPath = "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer";

	private const string _trayNotifyRegistryPath = "Software\\Classes\\Local Settings\\Software\\Microsoft\\Windows\\CurrentVersion\\TrayNotify";

	private static readonly bool _usesLegacyNotificationData = PinnedAppListReader.IsValidCount(Environment.OSVersion.Version.Build);

	private static int _lastLoggedCount = -1;

	public static TrayIconVisibilitySnapshot Read()
	{
		if (!_usesLegacyNotificationData)
		{
			return ReadNotifyIconSettings();
		}
		return ReadLegacyNotificationData();
	}

	internal static IReadOnlyList<RegistryWatch> Watch(Action changed)
	{
		string[] paths = _usesLegacyNotificationData
			? [_explorerRegistryPath, _trayNotifyRegistryPath]
			: [_notifyIconSettingsPath];
		var watches = new List<RegistryWatch>(paths.Length);
		foreach (string path in paths)
		{
			var watch = new RegistryWatch(path);
			if (!watch.IsOpen())
			{
				watch.Dispose();
				continue;
			}
			watch.Changed += changed;
			watches.Add(watch);
		}
		return watches;
	}

	private static TrayIconVisibilitySnapshot ReadLegacyNotificationData()
	{
		try
		{
			using RegistryKey? explorerKey = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Explorer");
			using RegistryKey? trayKey = Registry.CurrentUser.OpenSubKey("Software\\Classes\\Local Settings\\Software\\Microsoft\\Windows\\CurrentVersion\\TrayNotify");
			int enableAutoTray = explorerKey?.GetValue("EnableAutoTray") as int? ?? 1;
			byte[] iconStreams = (trayKey?.GetValue("IconStreams") as byte[]) ?? Array.Empty<byte>();
			TrayIconStreamsParseResult parsed = TrayIconStreamsReader.Parse(iconStreams);
			TrayIconVisibilitySnapshot snapshot = BuildLegacySnapshot(enableAutoTray, parsed);
			IReadOnlySet<string> visibleKeys = snapshot.VisibleKeys;
			if (iconStreams.Length > 0 && !parsed.IsRecognized)
			{
				AppLogger.Log("Taskbar: Windows 10's tray icon history could not be understood; the bar keeps its own tray order");
			}
			if (visibleKeys.Count != _lastLoggedCount)
			{
				_lastLoggedCount = visibleKeys.Count;
				string message;
				if (!visibleKeys.Contains("*"))
				{
					message = $"Taskbar: Windows 10 shows the tray icons of {visibleKeys.Count} program(s) on its taskbar; the bar follows";
				}
				else
				{
					message = "Taskbar: Windows 10 shows every tray icon (Always show all icons), so the bar does";
				}
				AppLogger.Log(message);
			}
			return snapshot;
		}
		catch (Exception exception) when (exception is SecurityException || exception is IOException || exception is UnauthorizedAccessException)
		{
			AppLogger.Log("Taskbar: which tray icons Windows 10 shows could not be read: " + exception.Message);
			return EmptySnapshot();
		}
	}

	internal static TrayIconVisibilitySnapshot ParseLegacyNotificationData(int enableAutoTray, byte[] iconStreams)
	{
		return ParseLegacyNotificationData(enableAutoTray, iconStreams.AsSpan());
	}

	internal static TrayIconVisibilitySnapshot ParseLegacyNotificationData(int enableAutoTray, ReadOnlySpan<byte> iconStreams)
	{
		return BuildLegacySnapshot(enableAutoTray, TrayIconStreamsReader.Parse(iconStreams));
	}

	private static TrayIconVisibilitySnapshot BuildLegacySnapshot(int enableAutoTray, TrayIconStreamsParseResult parsed)
	{
		HashSet<string> visibleKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		if (enableAutoTray == 0)
		{
			visibleKeys.Add(TaskbarAppKeyParser.WildcardKey);
		}
		else
		{
			foreach (TrayIconStreamEntry entry in parsed.Entries)
			{
				if (!entry.IsPromoted)
				{
					continue;
				}
				string? programKey = TaskbarAppKeyParser.BuildProgramKey(entry.ExecutablePath);
				if (programKey != null)
				{
					visibleKeys.Add(programKey);
				}
			}
		}

		// Legacy IconStreams mixes active and historical records and its record order
		// does not give a documented tray position direction. Keep OrderByKey empty
		// so SortByWindowsOrder leaves ManagedShell's order untouched instead of
		// guessing and shuffling icons.
		Dictionary<string, int> orderByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		return new TrayIconVisibilitySnapshot(visibleKeys, orderByKey);
	}

	private static TrayIconVisibilitySnapshot ReadNotifyIconSettings()
	{
		try
		{
			using RegistryKey? settingsKey = Registry.CurrentUser.OpenSubKey(_notifyIconSettingsPath);
			if (settingsKey == null)
			{
				return EmptySnapshot();
			}
			byte[] orderList = settingsKey.GetValue("UIOrderList") as byte[] ?? Array.Empty<byte>();
			List<TrayIconRegistryEntry> entries = new List<TrayIconRegistryEntry>();
			string[] subKeyNames = settingsKey.GetSubKeyNames();
			foreach (string name in subKeyNames)
			{
				if (!ulong.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out ulong orderId))
				{
					continue;
				}
				using RegistryKey? iconKey = settingsKey.OpenSubKey(name);
				if (iconKey is null)
				{
					continue;
				}
				entries.Add(new TrayIconRegistryEntry(orderId,
					iconKey.GetValue("ExecutablePath") as string,
					iconKey.GetValue("IconGuid") as string,
					iconKey.GetValue("UID") as int?,
					iconKey.GetValue("IsPromoted") is int promoted && promoted != 0));
			}
			return ParseNotifyIconSettings(orderList, entries);
		}
		catch (Exception exception) when (exception is SecurityException || exception is IOException || exception is UnauthorizedAccessException)
		{
			AppLogger.Log("Taskbar: which tray icons show could not be read: " + exception.Message);
			return EmptySnapshot();
		}
	}

	internal static TrayIconVisibilitySnapshot ParseNotifyIconSettings(
		ReadOnlySpan<byte> orderList, IReadOnlyList<TrayIconRegistryEntry> entries)
	{
		Dictionary<ulong, int> positionById = new Dictionary<ulong, int>();
		int listedEntries = orderList.Length / sizeof(ulong);
		for (int index = 0; index < listedEntries; index++)
		{
			ulong orderId = BinaryPrimitives.ReadUInt64LittleEndian(orderList.Slice(index * sizeof(ulong), sizeof(ulong)));
			positionById.TryAdd(orderId, index);
		}

		HashSet<string> visibleKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		Dictionary<string, int> orderByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		for (int index = 0; index < entries.Count; index++)
		{
			TrayIconRegistryEntry entry = entries[index];
			string? appKey = TaskbarAppKeyParser.GetTrayIconKeyFromRegistryValues(
				entry.ExecutablePath, entry.IconGuid, entry.IconId);
			if (appKey is null)
			{
				continue;
			}
			if (entry.IsPromoted)
			{
				visibleKeys.Add(appKey);
			}

			if (!positionById.TryGetValue(entry.OrderId, out int position))
			{
				continue;
			}
			if (!orderByKey.TryGetValue(appKey, out int existingPosition) || position < existingPosition)
			{
				orderByKey[appKey] = position;
			}
		}
		return new TrayIconVisibilitySnapshot(visibleKeys, orderByKey);
	}

	internal static void SortByWindowsOrder<T>(
		IList<T> items, IReadOnlyDictionary<string, int> orderByKey, Func<T, string> keySelector)
	{
		if (items.Count < 2 || orderByKey.Count == 0)
		{
			return;
		}

		// Insertion sort is stable and avoids LINQ iterators, anonymous objects and a second array.
		for (int index = 1; index < items.Count; index++)
		{
			T item = items[index];
			int order = GetOrder(orderByKey, keySelector(item));
			int previous = index - 1;
			while (previous >= 0)
			{
				int previousOrder = GetOrder(orderByKey, keySelector(items[previous]));
				if (previousOrder <= order)
				{
					break;
				}
				items[previous + 1] = items[previous];
				previous--;
			}
			items[previous + 1] = item;
		}
	}

	private static int GetOrder(IReadOnlyDictionary<string, int> orderByKey, string key) =>
		orderByKey.TryGetValue(key, out int order) ? order : int.MaxValue;

	private static TrayIconVisibilitySnapshot EmptySnapshot() => new(
		new HashSet<string>(StringComparer.OrdinalIgnoreCase),
		new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));
}
