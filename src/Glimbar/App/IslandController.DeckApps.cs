using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Core.Deck;
using Glimbar.Core.Deck.Protocol;
using Glimbar.Platform.Interop;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using SkiaSharp;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private const int DeckRefreshTimeoutMs = 1500;

	private void RefreshDeckApps()
	{
		// Only a missing selection uses the defaults. An empty selection is intentional.
		if (_settings.DeckApps is { } selected)
		{
			_deckRefreshTask = RunDeckShellTask(() => _deckApps = BuildSelectedDeckApps(selected, [], ReadDeckApp));
			return;
		}

		// Copy launcher-owned images before handing the snapshot to the shell thread.
		var slots = _pinnedAppLauncher.Slots.Where(slot => !slot.IsEmpty)
			.Select(slot => (slot.Path, slot.Label, Icon: EncodeDeckIcon(slot.Icon))).ToArray();
		_deckRefreshTask = RunDeckShellTask(() =>
			_deckApps = BuildDefaultDeckApps(slots, TaskbarPinStore.ReadPins(), RenderAppIconPng));
	}

	internal static IReadOnlyList<DeckApp> BuildSelectedDeckApps(IReadOnlyList<string> selected,
		IReadOnlyList<DeckApp> previous, Func<string, (string Label, byte[]? Icon)> readApp)
	{
		var apps = new List<DeckApp>();
		var paths = selected.Where(path => !string.IsNullOrWhiteSpace(path))
			.Distinct(StringComparer.OrdinalIgnoreCase).Take(DeckActionKeyMap.MaxActionCount);
		foreach (string path in paths)
		{
			var cached = previous.FirstOrDefault(app => string.Equals(app.Path, path, StringComparison.OrdinalIgnoreCase));
			var (label, icon) = cached is null ? readApp(path) : (cached.Action.Label, cached.Icon);
			AddDeckApp(apps, path, label, icon);
		}
		return apps;
	}

	internal static IReadOnlyList<DeckApp> BuildDefaultDeckApps(
		IReadOnlyList<(string Path, string Label, byte[]? Icon)> slots,
		IReadOnlyList<TaskbarPin> pins, Func<string, byte[]?> readIcon)
	{
		var apps = new List<DeckApp>();
		var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var (path, label, icon) in slots)
		{
			if (apps.Count == DeckActionKeyMap.MaxActionCount)
				return apps;
			if (paths.Add(path))
				AddDeckApp(apps, path, label, icon);
		}

		foreach (var pin in pins)
		{
			if (apps.Count == DeckActionKeyMap.MaxActionCount)
				break;
			if (apps.Exists(app => app.Action.Label.Contains(pin.Name, StringComparison.OrdinalIgnoreCase) ||
				pin.Name.Contains(app.Action.Label, StringComparison.OrdinalIgnoreCase)))
				continue;
			if (paths.Add(pin.Path))
				AddDeckApp(apps, pin.Path, pin.Name, readIcon(pin.Path));
		}
		return apps;
	}

	private static void AddDeckApp(List<DeckApp> apps, string path, string label, byte[]? icon)
	{
		string iconId = apps.Count.ToString(CultureInfo.InvariantCulture);
		var action = new DeckAction(DeckActionKeyMap.GetActions(path), label, "apps", iconId);
		apps.Add(new DeckApp(action, path, icon));
	}

	private static (string Label, byte[]? Icon) ReadDeckApp(string path) =>
		(PinnedAppLauncher.GetAppLabel(path), RenderAppIconPng(path));

	private static byte[]? RenderAppIconPng(string path)
	{
		using var image = PinnedAppLauncher.LoadAppIcon(path);
		return EncodeDeckIcon(image);
	}

	private static byte[]? EncodeDeckIcon(SKImage? image)
	{
		using var png = image?.Encode(SKEncodedImageFormat.Png, 100);
		return png?.ToArray();
	}

	private static Task<T> RunDeckShellTask<T>(Func<T> readShell)
	{
		var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
		var thread = new Thread(() =>
		{
			try
			{
				completion.SetResult(readShell());
			}
			catch (Exception exception)
			{
				AppLogger.Log("PC Deck: reading from the shell failed: " + exception.Message);
				completion.SetException(exception);
			}
		})
		{ IsBackground = true, Name = "Deck shell" };
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		return completion.Task;
	}

	private IReadOnlyList<(DeckAppChoice Choice, string Path)> GetInstalledAppChoices()
	{
		lock (_installedAppsLock)
		{
			return _installedAppChoices ??= BuildDeckAppChoices(RunDeckShellTask(InstalledAppCatalog.GetInstalledApps)
				.GetAwaiter().GetResult());
		}
	}

	internal static IReadOnlyList<(DeckAppChoice Choice, string Path)> BuildDeckAppChoices(IReadOnlyList<InstalledApp> installed) =>
		installed.Select((app, index) => (new DeckAppChoice(DeckActionKeyMap.ChoicePrefix + index, app.Name), app.ShellPath))
			.ToList().AsReadOnly();

	internal static IReadOnlyList<DeckAppChoice> AvailableDeckAppChoices(IReadOnlyList<DeckApp> apps,
		IReadOnlyList<(DeckAppChoice Choice, string Path)> installed) =>
		installed.Where(item => !apps.Any(app => string.Equals(app.Path, item.Path, StringComparison.OrdinalIgnoreCase) ||
			string.Equals(app.Action.Label, item.Choice.Name, StringComparison.OrdinalIgnoreCase)))
			.Select(item => item.Choice).ToList().AsReadOnly();

	internal static IReadOnlyList<string> UpdateDeckAppPaths(IReadOnlyList<string>? selected,
		IReadOnlyList<DeckApp> displayed, string path, bool pinned)
	{
		var paths = selected ?? displayed.Select(app => app.Path);
		return pinned
			? Array.AsReadOnly(paths.Append(path).ToArray())
			: paths.Where(item => !string.Equals(item, path, StringComparison.OrdinalIgnoreCase)).ToList().AsReadOnly();
	}

	private void SetDeckAppPinned(string path, bool pinned)
	{
		var completion = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
		PostToMainThread(() =>
		{
			var selected = UpdateDeckAppPaths(_settings.DeckApps, _deckApps, path, pinned);
			ReplaceSettings(_settings with { DeckApps = selected });
			completion.SetResult(selected);
		});

		if (!completion.Task.Wait(DeckRefreshTimeoutMs))
			return;

		var previous = _deckApps;
		_deckApps = RunDeckShellTask(() => BuildSelectedDeckApps(completion.Task.Result, previous, ReadDeckApp))
			.GetAwaiter().GetResult();
	}
}
