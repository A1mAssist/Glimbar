using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Glimbar.App.Features.Capture;
using Glimbar.App.Features.Display;
using Glimbar.App.Runtime;
using Glimbar.Configuration;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App.Features.Taskbar;

// Taskbar layout/style choices, overlay enumeration, slot ordering and pin reconciliation.
internal sealed class TaskbarLayoutCoordinator
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly TaskbarOverlayCoordinator _taskbarOverlays;
	private readonly PopupService _popups;
	private CardRecorderCoordinator _cardRecorder = null!;
	private TaskbarSceneCoordinator _taskbarScenes = null!;
	private TaskbarFlyoutCoordinator _taskbarFlyouts = null!;
	private DisplayCoordinator _display = null!;

	private string? _trayDragId;
	private BarPins? _barPins;
	private FileSystemWatcher? _taskbarPinWatcher;
	private volatile bool _taskbarPinsDirty = true;
	private double _nextTaskbarPinCheckAt;
	private (BarPins Pins, IReadOnlyDictionary<string, RunningApp> Running, IReadOnlyDictionary<string, string> Aliases)? _startMenuLaunchMapCache;
	private readonly HashSet<string> _resolvedPinCommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
	private IReadOnlyDictionary<string, RunningApp>? _lastRunningApps;
	private ulong _lastFavoritesHash;
	private bool _hasFavoritesSnapshot;

	internal TaskbarLayoutCoordinator(
		RuntimeSettingsStore settingsStore,
		IReadOnlyList<IslandWindow> islandWindows,
		TaskbarOverlayCoordinator taskbarOverlays,
		PopupService popups)
	{
		_settingsStore = settingsStore;
		_islandWindows = islandWindows;
		_taskbarOverlays = taskbarOverlays;
		_popups = popups;
	}

	internal void AttachCollaborators(CardRecorderCoordinator cardRecorder, TaskbarSceneCoordinator taskbarScenes,
		TaskbarFlyoutCoordinator taskbarFlyouts, DisplayCoordinator display)
	{
		_cardRecorder = cardRecorder;
		_taskbarScenes = taskbarScenes;
		_taskbarFlyouts = taskbarFlyouts;
		_display = display;
	}

	internal BarPins? CachedPins { get => _barPins; set => _barPins = value; }
	internal FileSystemWatcher? PinWatcher { get => _taskbarPinWatcher; set => _taskbarPinWatcher = value; }
	internal bool PinsDirty { get => _taskbarPinsDirty; set => _taskbarPinsDirty = value; }
	internal double NextPinCheckAt { get => _nextTaskbarPinCheckAt; set => _nextTaskbarPinCheckAt = value; }

	internal void BeginWatchingPins()
	{
		_taskbarPinWatcher = CreateTaskbarPinWatcher();
		_taskbarPinsDirty = true;
	}

	internal void StopWatchingPins()
	{
		_taskbarPinWatcher?.Dispose();
		_taskbarPinWatcher = null;
	}

	internal void RefreshTaskbarPins(double nowSeconds)
	{
		if (nowSeconds >= _nextTaskbarPinCheckAt)
		{
			_nextTaskbarPinCheckAt = nowSeconds + 5;
			bool pinsChanged = TaskbarPinStore.HasPinsChanged(_lastFavoritesHash, _hasFavoritesSnapshot, out _lastFavoritesHash);
			_hasFavoritesSnapshot = true;
			if (pinsChanged)
				_taskbarPinsDirty = true;
		}
		if (_taskbarPinsDirty)
			ReconcileTaskbarPins();
	}

	internal BarPins GetBarPins()
	{
		IReadOnlyList<TaskbarPin> source = _settingsStore.Current.TaskbarPins ?? LoadBarPins();
		if (_barPins is { } cached && cached.From == source)
			return cached;

		var (apps, aliases) = TaskbarPinStore.BuildPinnedApps(source);
		return _barPins = new BarPins(source, apps, aliases);
	}

	private IReadOnlyList<TaskbarPin> LoadBarPins()
	{
		IReadOnlyList<TaskbarPin> source = TaskbarPinStore.ReadPins();
		_settingsStore.PendingEdits.Enqueue(settings => settings.TaskbarPins != null ? settings : settings with
		{
			TaskbarPins = source,
			TaskbarWindowsPins = source.Select(pin => pin.Path).ToList().AsReadOnly()
		});
		return source;
	}

	internal IslandSide Side => _settingsStore.Current.TaskbarPosition switch
	{
		"left" => IslandSide.Left,
		"right" => IslandSide.Right,
		_ => IslandSide.Bottom
	};

	internal int GetSideReservedHeight(MonitorInfo monitor, IslandSide side)
	{
		if (side == IslandSide.Bottom)
		{
			return 0;
		}
		int reservedHeight = 0;
		foreach (IslandWindow window in _islandWindows)
		{
			if (window.Monitor.Bounds.Left == monitor.Bounds.Left && window.Monitor.Bounds.Top == monitor.Bounds.Top)
			{
				NativeRect compactBounds = window.GetCompactScreenBounds();
				int edgeClearance = (int)MathF.Round(54f * window.Scale) + 8;
				if ((side == IslandSide.Left) ? (compactBounds.Left < monitor.Bounds.Left + edgeClearance) : (compactBounds.Right > monitor.Bounds.Right - edgeClearance))
				{
					reservedHeight = Math.Max(reservedHeight, compactBounds.Bottom - monitor.Bounds.Top + 8);
				}
			}
		}
		return reservedHeight;
	}

	internal bool UsesIslandTaskbarStyle()
	{
		return AppSettings.IsFloatingTaskbar(_settingsStore.Current.TaskbarStyle);
	}

	internal TaskbarOverlayList GetTaskbarOverlays() => new(_taskbarOverlays.PrimaryOverlay, _taskbarOverlays.SecondaryOverlays);
	internal TaskbarOverlayList GetRendererContexts() => new(_taskbarOverlays.PrimaryContext, _taskbarOverlays.SecondaryOverlays);

	internal bool HasTaskbarPointerInteraction()
	{
		foreach (TaskbarOverlayController bar in GetTaskbarOverlays())
			if (bar.HasPointerInteraction()) return true;
		return false;
	}

	internal bool HasTaskbarDraggingPin()
	{
		foreach (TaskbarOverlayController bar in GetTaskbarOverlays())
			if (bar.IsDraggingPin()) return true;
		return false;
	}

	internal bool ShouldCaptureTaskbarGlass()
	{
		if (ThemePalette.UsesGlassBlur(_settingsStore.Current.Surface) || _settingsStore.Current.Surface == "acrylic")
		{
			if (GlassBackdropUnderlay.IsSupported)
				return false;
			return !_cardRecorder.Active;
		}
		return false;
	}

	internal void BindTaskbarOrdering(TaskbarOverlayController overlay)
	{
		overlay.AppReorderRequested += (key, beforeKey) => MoveTaskbarApp(overlay, key, beforeKey);
		overlay.TrayDragStarted += BeginBarTrayDrag;
		overlay.TrayDragMoved += (id, point) => UpdateBarTrayDrag(overlay, id, point);
		overlay.TrayDragEnded += (id, point, cancelled) => FinishBarTrayDrag(overlay, id, point, cancelled);
	}

	internal void BeginBarTrayDrag(string id)
	{
		_trayDragId = id;
		_popups.BeginExternalDrag(id);
	}

	private TaskbarTrayDrop FindTrayDrop(TaskbarOverlayController bar, string id, PixelPoint point, bool fromFlyout = false) =>
		_taskbarOverlays.MacMenuBar is { } menu
			? MenuBarTrayDrop(menu.TrayHostBounds, menu.TrayMoreBounds, menu.TrayIconPlacements, id, point, fromFlyout,
				menu.TrayCapacity, menu.FirstFolded)
			: bar.TaskbarRenderer.CompactDock ? TaskbarTrayDrop.None : bar.FindTrayDrop(point, allowHide: true, excludeKey: id);

	internal static TaskbarTrayDrop MenuBarTrayDrop(SKRectI strip, SKRectI? more,
		IReadOnlyList<(string Id, SKRectI Bounds)> visible, string id, PixelPoint point, bool fromFlyout = false,
		int capacity = int.MaxValue, string? firstFolded = null)
	{
		if (!strip.Contains(point.X, point.Y) || (fromFlyout && capacity == 0)) return TaskbarTrayDrop.None;
		if (more is { } arrow && arrow.Contains(point.X, point.Y))
		{
			// The arrow is also the only way back when every icon is folded.
			if (!fromFlyout) return new TaskbarTrayDrop(TaskbarTrayDropZone.Hidden);
			return new TaskbarTrayDrop(TaskbarTrayDropZone.Bar, visible.Count > 0 ? visible[0].Id : null);
		}
		if (visible.Count == 0) return TaskbarTrayDrop.None;
		var first = visible[0].Bounds;
		var last = visible[^1].Bounds;
		if (point.X < first.Left - first.Width / 2 || point.X > last.Right + last.Width / 2) return TaskbarTrayDrop.None;
		foreach (var item in visible)
			if (item.Id != id && point.X < item.Bounds.MidX)
				return new TaskbarTrayDrop(TaskbarTrayDropZone.Bar, item.Id);
		// The end of the visible strip isn't the end of the saved order. Make room for a new pin.
		return new TaskbarTrayDrop(TaskbarTrayDropZone.Bar, fromFlyout && visible.Count >= capacity ? visible[^1].Id : firstFolded);
	}

	private void PreviewTrayDrop(TaskbarOverlayController bar, string? id, PixelPoint point, bool fromFlyout = false)
	{
		var drop = id == null ? TaskbarTrayDrop.None : FindTrayDrop(bar, id, point, fromFlyout);
		if (_taskbarOverlays.MacMenuBar is { } menu)
			menu.SetTrayDragPreview(id, new SKPointI(point.X, point.Y), drop);
		else if (id == null) bar.ClearTrayDragPreview();
		else bar.SetTrayDragPreview(id, point, drop.Zone != TaskbarTrayDropZone.None,
			drop.Zone == TaskbarTrayDropZone.Hidden, drop.BeforeKey);
	}

	internal void UpdateBarTrayDrag(TaskbarOverlayController bar, string id, PixelPoint point)
	{
		if (_trayDragId != id) return;
		PreviewTrayDrop(bar, id, point);
		_popups.UpdateExternalDrag(id, point);
	}

	internal void FinishBarTrayDrag(TaskbarOverlayController bar, string id, PixelPoint point, bool cancelled)
	{
		if (_trayDragId != id) return;
		_trayDragId = null;
		var drop = cancelled ? TaskbarTrayDrop.None : FindTrayDrop(bar, id, point);
		PreviewTrayDrop(bar, null, point);
		FlyoutDropResult hidden = default;
		if (!cancelled && drop.Zone == TaskbarTrayDropZone.None) hidden = _popups.Resolve(id, point);
		_popups.EndExternal();
		if (cancelled) return;
		if (drop.Zone == TaskbarTrayDropZone.Hidden)
		{
			SetTrayIconVisibility(bar, id, false);
		}
		else if (drop.Zone == TaskbarTrayDropZone.Bar)
		{
			MoveTrayIcon(bar, id, true, drop.BeforeKey);
		}
		else if (hidden.Inside)
		{
			MoveTrayIcon(bar, id, false, hidden.BeforeKey);
		}
	}

	internal void UpdateFlyoutTrayDrag(FlyoutDragEvent drag)
	{
		if (_taskbarFlyouts.TrayFlyoutBar is not { } flyoutBar) return;
		if (drag.Phase == FlyoutDragPhase.Start)
		{
			_trayDragId = drag.Key;
			return;
		}
		if (_trayDragId != drag.Key) return;
		if (drag.Phase == FlyoutDragPhase.Move)
		{
			PreviewTrayDrop(flyoutBar, drag.Inside ? null : drag.Key, drag.Point, fromFlyout: true);
			return;
		}
		_trayDragId = null;
		var drop = drag.Phase == FlyoutDragPhase.End && !drag.Inside
			? FindTrayDrop(flyoutBar, drag.Key, drag.Point, fromFlyout: true) : TaskbarTrayDrop.None;
		PreviewTrayDrop(flyoutBar, null, drag.Point);
		if (drag.Phase != FlyoutDragPhase.End) return;
		if (drag.Inside) MoveTrayIcon(flyoutBar, drag.Key, null, drag.BeforeKey);
		else if (drop.Zone == TaskbarTrayDropZone.Bar) MoveTrayIcon(flyoutBar, drag.Key, true, drop.BeforeKey);
		else if (drop.Zone == TaskbarTrayDropZone.Hidden) SetTrayIconVisibility(flyoutBar, drag.Key, false);
	}

	private void SetTrayIconVisibility(TaskbarOverlayController bar, string id, bool shown)
	{
		if (_taskbarScenes.GetScene(bar)?.Tray.FirstOrDefault(icon => icon.Id == id) is not { } source) return;
		_settingsStore.PendingEdits.Enqueue(settings =>
		{
			var visibility = new Dictionary<string, bool>(settings.TaskbarTrayVisibility, StringComparer.OrdinalIgnoreCase)
			{ [source.PreferenceKey] = shown };
			return settings with { TaskbarTrayVisibility = visibility };
		});
		_display.InvalidateIsland();
	}

	internal static IReadOnlyList<TrayIconState> ArrangeTrayIcons(IReadOnlyList<TrayIconState> icons, bool all,
		IReadOnlyList<string> order, IReadOnlyDictionary<string, bool> visibility)
	{
		if (order.Count == 0 && visibility.Count == 0 && !all) return icons;
		var sorted = order.Count == 0 ? icons : TaskbarSlotSorter.OrderByKeySequence(icons, static icon => icon.PreferenceKey, order);
		TrayIconState[]? changed = null;
		for (int i = 0; i < sorted.Count; i++)
		{
			var icon = sorted[i];
			bool shown = visibility.TryGetValue(icon.PreferenceKey, out bool value) ? value : all || icon.Shown;
			if (shown == icon.Shown) continue;
			changed ??= sorted.ToArray();
			changed[i] = icon with { Shown = shown };
		}
		return changed ?? sorted;
	}

	private void MoveTaskbarApp(TaskbarOverlayController bar, string key, string? beforeKey)
	{
		if (_taskbarScenes.GetScene(bar) is not { } scene || !scene.Apps.Any(app => app.AppKey == key)) return;
		string[] current = scene.Apps.Select(app => app.AppKey).ToArray();
		_settingsStore.PendingEdits.Enqueue(settings =>
		{
			var order = TaskbarIconOrder.MoveBefore(settings.TaskbarAppOrder, current, key, beforeKey);
			return settings with
			{
				TaskbarAppOrder = order,
				TaskbarPins = TaskbarSlotSorter.OrderByKeySequence(settings.TaskbarPins ?? TaskbarPinStore.ReadPins(),
					TaskbarPinStore.GetFirstPinnedAppKey, order)
			};
		});
		_display.InvalidateIsland();
	}

	private void MoveTrayIcon(TaskbarOverlayController bar, string id, bool? shown, string? beforeId)
	{
		if (_taskbarScenes.GetScene(bar) is not { } scene || scene.Tray.FirstOrDefault(icon => icon.Id == id) is not { } source) return;
		string? beforeKey = beforeId == null ? null : scene.Tray.FirstOrDefault(icon => icon.Id == beforeId)?.PreferenceKey;
		if (beforeId != null && beforeKey == null) return;
		string[] current = scene.Tray.Select(icon => icon.PreferenceKey).ToArray();
		_settingsStore.PendingEdits.Enqueue(settings =>
		{
			var visibility = shown is bool show
				? new Dictionary<string, bool>(settings.TaskbarTrayVisibility, StringComparer.OrdinalIgnoreCase) { [source.PreferenceKey] = show }
				: settings.TaskbarTrayVisibility;
			return settings with
			{
				TaskbarTrayOrder = TaskbarIconOrder.MoveBefore(settings.TaskbarTrayOrder, current, source.PreferenceKey, beforeKey),
				TaskbarTrayVisibility = visibility
			};
		});
		_display.InvalidateIsland();
	}

	internal IReadOnlyDictionary<string, string> GetStartMenuLaunchMap(BarPins pins, ShellState? shell)
	{
		if (shell is null)
		{
			return pins.Aliases;
		}
		if (_startMenuLaunchMapCache is { } cached && ReferenceEquals(cached.Pins, pins) && ReferenceEquals(cached.Running, shell.Running))
			return cached.Aliases;
		List<string> list = new List<string>();
		list.AddRange(from pin in pins.Pins
					  select pin.AppKey);
		IReadOnlyDictionary<string, string> readOnlyDictionary = StartMenuLaunchMap.AddRunningAppAliases(list.AsReadOnly(), pins.Aliases,
			from keyValuePair in shell.Running
			select (Key: keyValuePair.Key, LaunchPath: keyValuePair.Value.LaunchPath, Program: keyValuePair.Value.Program));
		_startMenuLaunchMapCache = (pins, shell.Running, readOnlyDictionary);
		return readOnlyDictionary;
	}

	internal void ReconcileTaskbarPins()
	{
		_taskbarPinsDirty = false;
		IReadOnlyList<TaskbarPin> storedPins = TaskbarPinStore.ReadPins();
		_settingsStore.PendingEdits.Enqueue((AppSettings appSettings) =>
		{
			IReadOnlyList<TaskbarPin> configuredPins = appSettings.TaskbarPins ?? storedPins;
			IReadOnlyList<string>? seen = appSettings.TaskbarWindowsPins;
			IReadOnlyList<string> storedPaths = [.. storedPins.Select(pin => pin.Path)];
			IReadOnlyList<string> configuredPaths = [.. configuredPins.Select(pin => pin.Path)];
			PinChanges changes = PinChangesCalculator.CalculateChanges(seen, storedPaths, configuredPaths);
			IReadOnlyList<string>? previousPaths = appSettings.TaskbarWindowsPins;
			bool seenUnchanged = previousPaths != null && previousPaths.SequenceEqual(changes.Seen, StringComparer.OrdinalIgnoreCase);
			if (!(!changes.Any & seenUnchanged))
			{
				HashSet<string> removedPaths = new HashSet<string>(changes.Removed, StringComparer.OrdinalIgnoreCase);
				List<TaskbarPin> mergedPins = configuredPins.Where((TaskbarPin retainedPin) => !removedPaths.Contains(retainedPin.Path)).ToList();
				HashSet<string> knownAppKeys = (from appKey in mergedPins.Select(TaskbarPinStore.GetFirstPinnedAppKey)
												where appKey.Length > 0
												select appKey).ToHashSet();
				foreach (TaskbarPin pin in storedPins.Where((TaskbarPin addedPin) => changes.Added.Contains(addedPin.Path, StringComparer.OrdinalIgnoreCase)))
				{
					string key = TaskbarPinStore.GetFirstPinnedAppKey(pin);
					if (key.Length > 0 && knownAppKeys.Add(key))
					{
						mergedPins.Add(pin);
					}
				}
				if (changes.Any)
				{
					AppLogger.Log($"Taskbar: following Windows' pins, {changes.Added.Count} added, {changes.Removed.Count} removed");
				}
				return appSettings with { TaskbarPins = mergedPins, TaskbarWindowsPins = changes.Seen };
			}
			return appSettings;
		});
		_display.InvalidateIsland();
	}

	internal FileSystemWatcher? CreateTaskbarPinWatcher()
	{
		try
		{
			if (!Directory.Exists(TaskbarPinStore.GetWindowsTaskbarPinsDirectory()))
			{
				return null;
			}
			FileSystemWatcher fileSystemWatcher = new FileSystemWatcher(TaskbarPinStore.GetWindowsTaskbarPinsDirectory(), "*.lnk");
			fileSystemWatcher.NotifyFilter = NotifyFilters.FileName;
			FileSystemEventHandler value = delegate
			{
				_taskbarPinsDirty = true;
				_display.InvalidateIsland();
			};
			fileSystemWatcher.Created += value;
			fileSystemWatcher.Deleted += value;
			fileSystemWatcher.Renamed += delegate
			{
				_taskbarPinsDirty = true;
				_display.InvalidateIsland();
			};
			fileSystemWatcher.EnableRaisingEvents = true;
			return fileSystemWatcher;
		}
		catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException)
		{
			AppLogger.Log("Taskbar: Windows' pins cannot be watched: " + exception.Message);
			return null;
		}
	}

	internal void ResolvePinCommands(BarPins pins, ShellState shell)
	{
		if (shell.Running.Count == 0 || shell.Running == _lastRunningApps)
		{
			return;
		}
		_lastRunningApps = shell.Running;
		ResolvePinnedFolderTargets(pins, shell);
		Dictionary<string, string>? replacementPaths = null;
		foreach (TaskbarPin pin in pins.From)
		{
			if (!pin.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || _resolvedPinCommands.Contains(pin.Path))
			{
				continue;
			}
			string key = ((pin.Key.Length > 0) ? TrayAppResolver.GetAppKey(pin.Key, null) : TrayAppResolver.GetAppKey(null, pin.Path));
			RunningApp? runningApp = shell.Running.GetValueOrDefault(key) ?? shell.Running.Values.FirstOrDefault((RunningApp candidate) => candidate.Program.Equals(pin.Path, StringComparison.OrdinalIgnoreCase));
			if (runningApp is not null)
			{
				string? replacementPath = PinCommandBuilder.GetReplacementLaunchPath(pin.Path, runningApp.Program, runningApp.LaunchPath);
				if (replacementPath != null)
				{
					(replacementPaths ?? (replacementPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)))[pin.Path] = replacementPath;
				}
			}
		}
		if (replacementPaths == null)
		{
			return;
		}
		foreach (var (originalPath, path) in replacementPaths)
		{
			_resolvedPinCommands.Add(originalPath);
			AppLogger.Log($"Taskbar: a pin started {Path.GetFileName(originalPath)}, which only runs the app's window; it starts {Path.GetFileName(path)} now, as Windows' own taskbar would");
		}
		MutateTaskbarPins((IReadOnlyList<TaskbarPin> source) =>
		{
			List<TaskbarPin> list = new List<TaskbarPin>();
			list.AddRange(source.Select((TaskbarPin taskbarPin) =>
			{
				if (replacementPaths.TryGetValue(taskbarPin.Path, out string? value))
				{
					return taskbarPin with { Path = value };
				}
				return taskbarPin;
			}));
			return list.AsReadOnly();
		});
	}

	private void ResolvePinnedFolderTargets(BarPins pins, ShellState shell)
	{
		Dictionary<string, string>? relocatedPaths = null;
		foreach (string pinnedPath in (from pin in pins.From
									   select pin.Path).Concat((_settingsStore.Current.StartPins ?? Array.Empty<string>()).SelectMany(PinnedFolderLayout.ExpandPin)))
		{
			if (!_resolvedPinCommands.Contains(pinnedPath))
			{
				RunningApp? runningApp = shell.Running.Values.FirstOrDefault((RunningApp candidate) => AppLaunchPathResolver.AreDifferentVersionsOfSameSquirrelApp(pinnedPath, candidate.Program));
				if (runningApp is not null)
				{
					(relocatedPaths ?? (relocatedPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)))[pinnedPath] = runningApp.Program;
				}
			}
		}
		if (relocatedPaths == null)
		{
			return;
		}
		foreach (var (originalPath, path) in relocatedPaths)
		{
			_resolvedPinCommands.Add(originalPath);
			AppLogger.Log($"Taskbar: {Path.GetFileName(originalPath)} runs from {Path.GetFileName(Path.GetDirectoryName(path))} since an update; its pin names that folder now, not {Path.GetFileName(Path.GetDirectoryName(originalPath))}");
		}
		MutateTaskbarPins((IReadOnlyList<TaskbarPin> source) =>
		{
			List<TaskbarPin> list = new List<TaskbarPin>();
			list.AddRange(source.Select((TaskbarPin taskbarPin) =>
			{
				if (relocatedPaths.TryGetValue(taskbarPin.Path, out string? value))
				{
					return taskbarPin with { Path = value };
				}
				return taskbarPin;
			}));
			return list.AsReadOnly();
		});
		_settingsStore.PendingEdits.Enqueue((AppSettings appSettings) =>
		{
			IReadOnlyList<string>? readOnlyList = appSettings.StartPins;
			if (readOnlyList != null)
			{
				return appSettings with { StartPins = PinnedFolderLayout.RemapAppPaths(readOnlyList, relocatedPaths) };
			}
			return appSettings;
		});
	}

	internal void MutateTaskbarPins(Func<IReadOnlyList<TaskbarPin>, IReadOnlyList<TaskbarPin>> mutate)
	{
		_settingsStore.PendingEdits.Enqueue(current => current with { TaskbarPins = mutate(current.TaskbarPins ?? TaskbarPinStore.ReadPins()) });
		_display.InvalidateIsland();
	}
}

internal readonly struct TaskbarOverlayList(TaskbarOverlayController? primary, List<TaskbarOverlayController> secondary)
{
	public int Count => secondary.Count + (primary != null ? 1 : 0);
	public Enumerator GetEnumerator() => new(primary, secondary);
	public bool Contains(TaskbarOverlayController overlay) =>
		ReferenceEquals(overlay, primary) || secondary.Contains(overlay);
	public struct Enumerator
	{
		private readonly TaskbarOverlayController? _primary;
		private readonly List<TaskbarOverlayController> _secondary;
		private int _secondaryIndex;
		private bool _primaryPending;
		internal Enumerator(TaskbarOverlayController? primary, List<TaskbarOverlayController> secondary)
		{
			_primary = primary; _secondary = secondary; _secondaryIndex = -1; _primaryPending = primary != null;
		}
		public TaskbarOverlayController Current => _secondaryIndex < 0 ? _primary! : _secondary[_secondaryIndex];
		public bool MoveNext()
		{
			if (_primaryPending) { _primaryPending = false; return true; }
			return ++_secondaryIndex < _secondary.Count;
		}
	}
}
