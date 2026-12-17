using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Windowing;
using Glimbar.Shell.Taskbar;
using Glimbar.Platform.Interop;
using Glimbar.Scene;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void HandleTrayMouseButtonUp(uint message)
	{
		bool showMenu;
		switch (message)
		{
			case 514u:
				OpenSettingsWindow();
				return;
			case 123u:
			case 517u:
				showMenu = true;
				break;
			default:
				showMenu = false;
				break;
		}
		if (showMenu)
		{
			ShowTrayMenu();
		}
	}

	public void RestoreTaskbarAndRemoveTrayIcon()
	{
		try
		{
			foreach (TaskbarOverlayController item in GetTaskbarOverlays())
			{
				item.ReleaseAppBar();
			}
			_taskbarWorkAreaBroker.Release();
			_taskbarGuard.RestoreOnQuit();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar on the way out: " + exception.Message);
		}
		_trayIconReader.Dispose();
	}

	private void ApplyTaskbarAutoHide()
	{
		_taskbarGuard.ApplyAutoHideMode((_settings.HideTaskbar || _primaryTaskbarOverlay != null) ? TaskbarGuard.TaskbarAutoHideMode.Hidden : ((_settings.AutoHideTaskbarOnSide && _islandWindows.Any((IslandWindow islandWindow) => islandWindow.HasSideAnchor)) ? TaskbarGuard.TaskbarAutoHideMode.AutoHide : TaskbarGuard.TaskbarAutoHideMode.Normal), HasForegroundFullscreenContent());
	}

	private void ShowTrayMenu()
	{
		SetTaskbarMenuOpen(true);
		PixelPoint anchor = Win32NativeApi.GetCursorPos(out PixelPoint cursor) ? cursor : default;
		List<TrayMenuItem> list = new List<TrayMenuItem>();
		list.Add(new TrayMenuItem(13, GlimbarLocalization.Translate("New reminder…")));
		string timerLabel;
		if (_focusTimer.IsActive())
		{
			timerLabel = (_focusTimer.IsPaused ? GlimbarLocalization.Translate("Resume timer") : GlimbarLocalization.Translate("Pause timer"));
		}
		else
		{
			timerLabel = GlimbarLocalization.Translate("Start focus timer");
		}
		list.Add(new TrayMenuItem(6, timerLabel));
		list.Add(TrayMenuItem.Separator);
		list.Add(new TrayMenuItem(16, GlimbarLocalization.Translate(_hiddenByUser ? "Show island" : "Hide island")));
		string maximizedOption = _settings.MaximizedWindowMode switch
		{
			MaximizedIslandMode.Visible => "Stay visible",
			MaximizedIslandMode.Slim => "Slim strip",
			_ => "Hide until hover"
		};
		list.Add(new TrayMenuItem(2, GlimbarLocalization.TranslateFormat("Under maximized windows: {0}",
			GlimbarLocalization.Translate(maximizedOption))));
		list.Add(new TrayMenuItem(4, GlimbarLocalization.Translate("Volume in the island"), _settings.IslandVolumeEnabled));
		list.Add(TrayMenuItem.Separator);
		list.Add(new TrayMenuItem(1, GlimbarLocalization.Translate("Run at startup"), StartupRegistration.ReadEnabledState()));
		list.Add(new TrayMenuItem(17, GlimbarLocalization.Translate("Glimbar tour")));
		list.Add(new TrayMenuItem(8, GlimbarLocalization.Translate("Settings…")));
		list.Add(new TrayMenuItem(9, GlimbarLocalization.Translate("Quit Glimbar")));
		UiDispatcher.Post(() => IslandWindowHost.ShowTrayMenu(_settings, list,
			command => PostToMainThread(() => HandleOwnTrayMenuCommand(command)), anchorPoint: anchor,
			dismissed: () => PostToMainThread(() => SetTaskbarMenuOpen(false))));
	}

	private void HandleOwnTrayMenuCommand(int command)
	{
		SetTaskbarMenuOpen(false);
		switch (command)
		{
			case 13:
				ShowNewReminderInput("");
				break;
			case 6:
				ToggleFocusTimer();
				break;
			case 16:
				_hiddenByUser = !_hiddenByUser;
				InvalidateIsland();
				break;
			case 2:
				{
					MaximizedIslandMode next = _settings.MaximizedWindowMode switch
					{
						MaximizedIslandMode.Visible => MaximizedIslandMode.Slim,
						MaximizedIslandMode.Slim => MaximizedIslandMode.Hidden,
						_ => MaximizedIslandMode.Visible
					};
					ReplaceSettings(_settings.WithMaximizedWindowMode(next));
					break;
				}
			case 4:
				ReplaceSettings(_settings.WithIslandVolume(!_settings.IslandVolumeEnabled));
				break;
			case 1:
				if (!StartupRegistration.SetEnabled(!StartupRegistration.ReadEnabledState()).Succeeded)
					ShowNotification(GlimbarLocalization.Translate("Run at startup"),
						GlimbarLocalization.Translate("Couldn't change the startup setting. Try again."), glyph: NoticeGlyph.Warning);
				break;
			case 17:
				StartOnboardingTour();
				break;
			case 8:
				OpenSettingsWindow();
				break;
			case 9:
				RequestShutdown("Quit from the tray menu");
				break;
		}
		_redraw.Request();
	}
}
