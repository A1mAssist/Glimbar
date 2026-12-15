using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Shell.Taskbar;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private IReadOnlyDictionary<string, string> GetStartMenuLaunchMap(BarPins pins, ShellState? shell)
	{
		if (shell is null)
		{
			return pins.Aliases;
		}
		(BarPins, ShellState, IReadOnlyDictionary<string, string>)? tuple = _startMenuLaunchMapCache;
		if (tuple.HasValue)
		{
			(BarPins, ShellState, IReadOnlyDictionary<string, string>) valueOrDefault = tuple.GetValueOrDefault();
			if ((object)valueOrDefault.Item1 == pins && (object)valueOrDefault.Item2 == shell)
			{
				return valueOrDefault.Item3;
			}
		}
		List<string> list = new List<string>();
		list.AddRange(from pin in pins.Pins
					  select pin.AppKey);
		IReadOnlyDictionary<string, string> readOnlyDictionary = global::Glimbar.Core.Taskbar.Model.StartMenuLaunchMap.AddRunningAppAliases(list.AsReadOnly(), pins.Aliases, from keyValuePair in shell.Running
																																												select (Key: keyValuePair.Key, LaunchPath: keyValuePair.Value.LaunchPath, Program: keyValuePair.Value.Program));
		_startMenuLaunchMapCache = (pins, shell, readOnlyDictionary);
		return readOnlyDictionary;
	}

	private void ReconcileTaskbarPins()
	{
		_taskbarPinsDirty = false;
		IReadOnlyList<TaskbarPin> storedPins = TaskbarPinStore.ReadPins();
		_pendingSettingsUpdates.Enqueue((AppSettings appSettings) =>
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
				AppSettings settings = appSettings with { };
				settings.TaskbarPins = mergedPins;
				settings.TaskbarWindowsPins = changes.Seen;
				return settings;
			}
			return appSettings;
		});
		InvalidateIsland();
	}

	private FileSystemWatcher? CreateTaskbarPinWatcher()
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
				InvalidateIsland();
			};
			fileSystemWatcher.Created += value;
			fileSystemWatcher.Deleted += value;
			fileSystemWatcher.Renamed += delegate
			{
				_taskbarPinsDirty = true;
				InvalidateIsland();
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

	private void ResolvePinCommands(BarPins pins, ShellState shell)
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
			string key = ((pin.Key.Length > 0) ? global::Glimbar.Core.Taskbar.Model.TrayAppResolver.GetAppKey(pin.Key, null) : global::Glimbar.Core.Taskbar.Model.TrayAppResolver.GetAppKey(null, pin.Path));
			RunningApp? runningApp = shell.Running.GetValueOrDefault(key) ?? shell.Running.Values.FirstOrDefault((RunningApp candidate) => candidate.Program.Equals(pin.Path, StringComparison.OrdinalIgnoreCase));
			if (runningApp is not null)
			{
				string? replacementPath = global::Glimbar.Core.Taskbar.Model.PinCommandBuilder.GetReplacementLaunchPath(pin.Path, runningApp.Program, runningApp.LaunchPath);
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
									   select pin.Path).Concat((_settings.StartPins ?? Array.Empty<string>()).SelectMany(global::Glimbar.Core.Taskbar.Model.PinnedFolderLayout.ExpandPin)))
		{
			if (!_resolvedPinCommands.Contains(pinnedPath))
			{
				RunningApp? runningApp = shell.Running.Values.FirstOrDefault((RunningApp candidate) => global::Glimbar.Core.Taskbar.Model.AppLaunchPathResolver.AreDifferentVersionsOfSameSquirrelApp(pinnedPath, candidate.Program));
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
		_pendingSettingsUpdates.Enqueue((AppSettings appSettings) =>
		{
			IReadOnlyList<string>? readOnlyList = appSettings.StartPins;
			if (readOnlyList != null)
			{
				return appSettings with { StartPins = global::Glimbar.Core.Taskbar.Model.PinnedFolderLayout.RemapAppPaths(readOnlyList, relocatedPaths) };
			}
			return appSettings;
		});
	}

	private void MutateTaskbarPins(Func<IReadOnlyList<TaskbarPin>, IReadOnlyList<TaskbarPin>> mutate)
	{
		_pendingSettingsUpdates.Enqueue(current => current with { TaskbarPins = mutate(current.TaskbarPins ?? TaskbarPinStore.ReadPins()) });
		InvalidateIsland();
	}
}
