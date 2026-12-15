using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Clipboard;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public static void SelectMusicBackground(string style)
	{
		Dispatcher? dispatcher = _uiDispatcher;
		if (dispatcher == null)
			return;

		dispatcher.BeginInvoke(() =>
		{
			if (_settingsWindow is { IsVisible: true } && _lyricStyleRow is { } row
				&& SelectToggleByTag(row, style))
				return;

			UpdateSettingsSnapshots(settings =>
			{
				var updated = settings with { };
				updated.MusicBackground = style;
				return updated;
			});
		});
	}

	public static void SelectPowerPlanRow(string section)
	{
		Dispatcher? dispatcher = _uiDispatcher;
		if (dispatcher == null)
			return;

		dispatcher.BeginInvoke(() =>
		{
			if (_settingsWindow is { IsVisible: true } && _powerPlanRow is { } row
				&& SelectToggleByTag(row, section))
				return;

			UpdateSettingsSnapshots(settings =>
			{
				var updated = settings with { };
				updated.PowerRow = section;
				return updated;
			});
		});
	}

	public static void RefreshClipboardSnippets(IReadOnlyList<Snippet> snippets)
	{
		Dispatcher? dispatcher = _uiDispatcher;
		if (dispatcher == null)
			return;

		dispatcher.BeginInvoke(() =>
		{
			UpdateSettingsSnapshots(settings =>
			{
				var updated = settings with { };
				updated.Snippets = snippets;
				return updated;
			});
			_currentPageRebuildAction?.Invoke();
		});
	}

	public static void RefreshSettingsSnapshot(Func<AppSettings, AppSettings> update)
	{
		Dispatcher? dispatcher = _uiDispatcher;
		if (dispatcher == null)
			return;

		dispatcher.BeginInvoke(() =>
		{
			UpdateSettingsSnapshots(update);
			_widgetPreviewRefreshAction?.Invoke();
		});
	}

	public static void PushSettings(AppSettings settings)
	{
		Dispatcher? dispatcher = _uiDispatcher;
		if (dispatcher == null)
			return;

		int committedVersion = Volatile.Read(ref _committedSettingsVersion);
		dispatcher.BeginInvoke(DispatcherPriority.Send, () =>
		{
			AdvanceSettingsVersion(committedVersion);
			if (committedVersion < _latestSettingsVersion)
				return;

			if (_pushedSettings != null)
				_pushedSettings = settings;

			if (_settingsContextSnapshot is { } snapshot)
				_settingsContextSnapshot = (settings, snapshot.Item2, snapshot.Item3);

			if (_settingsWindow is { IsVisible: true } && _lockDesktopWidgetsRow is { } row)
				SetToggleChecked(row, settings.LockDesktopWidgets);
		});
	}

	private static void UpdateSettingsSnapshots(Func<AppSettings, AppSettings> update)
	{
		if (_pushedSettings is { } pushed)
			_pushedSettings = update(pushed);

		if (_settingsContextSnapshot is { } snapshot)
			_settingsContextSnapshot = (update(snapshot.Item1), snapshot.Item2, snapshot.Item3);
	}

	private static Func<AppSettings, AppSettings> CreateVersionedSettingsUpdate(Func<AppSettings, AppSettings> update)
	{
		int version = ++_latestSettingsVersion;
		return settings =>
		{
			try
			{
				return update(settings);
			}
			finally
			{
				Volatile.Write(ref _committedSettingsVersion, version);
			}
		};
	}
}
