using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Glimbar.App;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Shell.Taskbar;
using SkiaSharp;

namespace Glimbar.Windowing;

internal sealed record TaskbarPreviewTrayIcon(string Id, string Name, SKImage? Icon);

internal sealed record TaskbarPreviewData(
	IReadOnlyList<TaskbarApp> Apps,
	IReadOnlyDictionary<string, SKImage> AppIcons,
	IReadOnlyList<TaskbarPreviewTrayIcon> Tray,
	SKImage? Cover,
	IReadOnlyList<SKImage> OwnedImages,
	int TrackIndex = 0);

internal sealed partial class TaskbarSurfaceHost
{
	private const int PreviewAppCount = 4;
	private const int PreviewTrayCount = 4;

	internal static IslandSide ResolveSide(string? position) => position switch
	{
		"left" => IslandSide.Left,
		"right" => IslandSide.Right,
		_ => IslandSide.Bottom
	};

	internal static bool ResolveIslandStyle(string? style) => AppSettings.IsFloatingTaskbar(style);

	internal static float ResolvePreviewHeight(string? position, int taskbarScalePercent = AppSettings.DefaultTaskbarScale) =>
		ResolveSide(position) == IslandSide.Bottom ? 176f : 352f * AppSettings.NormalizeTaskbarScale(taskbarScalePercent) / 100f;

	internal static float ResolveVerticalVirtualLength(float naturalWidth) => MathF.Max(naturalWidth + 26f, 240f);

	internal static TaskbarScene CreateScene(TaskbarPreviewData data, AppSettings settings, DateTime now)
	{
		bool vertical = !settings.MacMenuBar && ResolveSide(settings.TaskbarPosition) != IslandSide.Bottom;
		IReadOnlyList<TaskbarApp> apps = vertical && data.Apps.Count > 2 ? [.. data.Apps.Take(2)] : data.Apps;
		int trayLimit = vertical ? Math.Min(data.Tray.Count, 3) : data.Tray.Count;
		// Show example pins when previewing a numeric limit; the renderer handles the actual overflow.
		int visibleTrayCount = settings.TaskbarAllTrayIcons || settings.MacMenuBar && settings.MenuBarTrayLimit >= 0
			? trayLimit : settings.MacMenuBar ? 0 : Math.Max(0, trayLimit - 1);
		var tray = new List<TrayIconState>(trayLimit);
		for (int index = 0; index < trayLimit; index++)
		{
			TaskbarPreviewTrayIcon item = data.Tray[index];
			bool shown = settings.TaskbarTrayVisibility.TryGetValue(item.Id, out bool pinned) ? pinned : index < visibleTrayCount;
			tray.Add(new TrayIconState(item.Id, item.Name, item.Icon, shown));
		}
		var extras = new TaskbarExtras(settings.TaskbarMediaControls, true,
			settings.TaskbarMediaControls ? data.Cover : null, settings.TaskbarFocusTimer ? "25:00" : null);
		var quick = new QuickStatus(new NetworkSnapshot(NetworkKind.Wifi, 3), 0.68f, false, true, 82, false)
		{ BluetoothOn = settings.MacMenuBar ? true : null };
		LanguageTag.LanguageTagValue? input = settings.TaskbarInputLanguage
			? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh"
				? LanguageTag.FromLanguageId(0x0804, true, true)
				: LanguageTag.FromLanguageId(0x0409)
			: null;
		return new TaskbarScene(apps, data.AppIcons, tray, quick, extras, now, _ => false, input: input)
		{
			ShowClockSeconds = settings.TaskbarClockSeconds,
			ShowLaunchpad = settings.LaunchpadEnabled && settings.LaunchpadOnTaskbar
		};
	}

	private static TaskbarPreviewData LoadPreviewData(AppSettings settings)
	{
		var owned = new List<SKImage>();
		var ownedSet = new HashSet<SKImage>();
		void Own(SKImage image)
		{
			if (ownedSet.Add(image)) owned.Add(image);
		}

		var candidates = new List<(string Key, string Name, string Path)>();
		var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		void AddCandidate(string? key, string? name, string? path)
		{
			if (string.IsNullOrWhiteSpace(path)) return;
			string resolvedKey = string.IsNullOrWhiteSpace(key) ? "preview:" + path : key;
			if (!seenKeys.Add(resolvedKey)) return;
			string displayName = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(path) : name.Trim();
			candidates.Add((resolvedKey, displayName, path));
		}

		try
		{
			IReadOnlyList<TaskbarPin> pins = settings.TaskbarPins ?? TaskbarPinStore.ReadPins();
			var (pinnedApps, _) = TaskbarPinStore.BuildPinnedApps(pins);
			foreach (PinnedApp pin in pinnedApps) AddCandidate(pin.AppKey, pin.Name, pin.LaunchPath);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar preview pins: " + exception.Message);
		}
		string? ownPath = Environment.ProcessPath;
		AddCandidate("preview:glimbar", "Glimbar", ownPath);
		AddCandidate("preview:explorer", "File Explorer", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
		AddCandidate("preview:notepad", "Notepad", Path.Combine(Environment.SystemDirectory, "notepad.exe"));
		AddCandidate("preview:calculator", "Calculator", Path.Combine(Environment.SystemDirectory, "calc.exe"));

		var apps = new List<TaskbarApp>();
		var appIcons = new Dictionary<string, SKImage>(StringComparer.OrdinalIgnoreCase);
		int nextCandidate = 0;
		while (apps.Count < PreviewAppCount && nextCandidate < candidates.Count)
		{
			var candidate = candidates[nextCandidate++];
			SKImage? icon = LoadPreviewIcon(candidate.Path, 96);
			if (icon == null) continue;
			Own(icon);
			appIcons[candidate.Key] = icon;
			IReadOnlyList<TaskWindow> windows = apps.Count switch
			{
				0 => [new TaskWindow((nint)1, candidate.Key, candidate.Name, true, false, false)],
				1 => [new TaskWindow((nint)2, candidate.Key, candidate.Name, false, false, false)],
				_ => Array.Empty<TaskWindow>()
			};
			apps.Add(new TaskbarApp(candidate.Key, candidate.Name, candidate.Path, windows, true));
		}

		var tray = new List<TaskbarPreviewTrayIcon>();
		SKImage? ownIcon = LoadPreviewIcon(ownPath, 32);
		if (ownIcon != null)
		{
			Own(ownIcon);
			tray.Add(new TaskbarPreviewTrayIcon("preview-tray-glimbar", "Glimbar", ownIcon));
		}
		while (tray.Count < PreviewTrayCount && nextCandidate < candidates.Count)
		{
			var candidate = candidates[nextCandidate++];
			SKImage? icon = LoadPreviewIcon(candidate.Path, 32);
			if (icon == null) continue;
			Own(icon);
			tray.Add(new TaskbarPreviewTrayIcon("preview-tray-" + tray.Count.ToString(CultureInfo.InvariantCulture), candidate.Name, icon));
		}
		foreach (var (key, icon) in appIcons)
		{
			if (tray.Count >= PreviewTrayCount) break;
			if (key == "preview:glimbar" && ownIcon != null) continue;
			tray.Add(new TaskbarPreviewTrayIcon("preview-tray-" + tray.Count.ToString(CultureInfo.InvariantCulture), "App", icon));
		}

		int track = Random.Shared.Next(IslandSurfaceHost.PreviewTracks.Length);
		SKImage? cover = IslandSurfaceHost.CreatePreviewCoverThumbnail(track);
		if (cover != null) Own(cover);
		return new TaskbarPreviewData(apps, appIcons, tray, cover, owned, track);
	}

	private static SKImage? LoadPreviewIcon(string? path, int size)
	{
		if (string.IsNullOrWhiteSpace(path)) return null;
		try
		{
			string source = path;
			if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
			{
				string target = ShortcutResolver.ResolveShortcut(path).Target;
				if (!string.IsNullOrWhiteSpace(target)) source = target;
			}
			return ShellIconExtractor.GetShellIcon(source, size);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar preview icon: " + exception.Message);
			return null;
		}
	}

	private static void DisposePreviewData(TaskbarPreviewData? data)
	{
		if (data == null) return;
		var seen = new HashSet<SKImage>();
		foreach (SKImage image in data.OwnedImages)
		{
			if (seen.Add(image)) image.Dispose();
		}
	}
}
