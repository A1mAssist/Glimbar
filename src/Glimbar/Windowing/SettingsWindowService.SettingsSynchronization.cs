using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Clipboard;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	public void SelectPowerPlanRow(string section)
	{
		Dispatcher? dispatcher = _uiThreadService.ExistingDispatcher;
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

	public void RefreshClipboardSnippets(IReadOnlyList<Snippet> snippets)
	{
		Dispatcher? dispatcher = _uiThreadService.ExistingDispatcher;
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

	public void RefreshSettingsSnapshot(Func<AppSettings, AppSettings> update)
	{
		Dispatcher? dispatcher = _uiThreadService.ExistingDispatcher;
		if (dispatcher == null)
			return;

		dispatcher.BeginInvoke(() =>
		{
			UpdateSettingsSnapshots(update);
			_widgetPreviewRefreshAction?.Invoke();
		});
	}

	internal void RefreshScheduledAppearance()
	{
		_uiThreadService.ExistingDispatcher?.BeginInvoke(() =>
		{
			if (_settingsPageId is { } page && SidebarPage(page) is "Appearance" or "Island" or "MenuBar" or "Taskbar" or "Launchpad" or "Widgets")
				RefreshSettingsWindow();
		});
	}

	public void PushSettings(AppSettings settings)
	{
		Dispatcher? dispatcher = _uiThreadService.ExistingDispatcher;
		if (dispatcher == null)
			return;

		int committedVersion = Volatile.Read(ref _committedSettingsVersion);
		dispatcher.BeginInvoke(DispatcherPriority.Send, () =>
		{
			AdvanceSettingsVersion(committedVersion);
			if (committedVersion < _latestSettingsVersion)
				return;

			if (_pushedSettings is { } previous)
			{
				_pushedSettings = settings;
				// Context menus can change these while either preview is open.
				if (previous.TaskbarClockSeconds != settings.TaskbarClockSeconds || previous.TaskbarFocusTimer != settings.TaskbarFocusTimer)
				{
					_refreshTaskbarRows?.Invoke();
					_refreshMenuRows?.Invoke();
					_taskbarPreview?.ApplySettings(settings, previous);
					_menuPreview?.ApplySettings(settings, previous);
				}
			}

			if (_settingsContextSnapshot is { } snapshot)
				_settingsContextSnapshot = (settings, snapshot.Item2, snapshot.Item3);

			if (_settingsWindow is { IsVisible: true } && _lockDesktopWidgetsRow is { } row)
				SetToggleChecked(row, settings.LockDesktopWidgets);
		});
	}

	private void UpdateSettingsSnapshots(Func<AppSettings, AppSettings> update)
	{
		if (_pushedSettings is { } pushed)
			_pushedSettings = update(pushed);

		if (_settingsContextSnapshot is { } snapshot)
			_settingsContextSnapshot = (update(snapshot.Item1), snapshot.Item2, snapshot.Item3);
	}

	private Func<AppSettings, AppSettings> CreateVersionedSettingsUpdate(Func<AppSettings, AppSettings> update)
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
