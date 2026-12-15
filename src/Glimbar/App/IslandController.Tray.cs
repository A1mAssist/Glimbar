using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Clipboard;
using Glimbar.Windowing;
using Glimbar.Platform.Windows;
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
		const int moreOptions = 100;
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
		list.Add(new TrayMenuItem(10, GlimbarLocalization.Translate("Switch audio output")));
		list.Add(TrayMenuItem.Separator);
		list.Add(new TrayMenuItem(moreOptions, GlimbarLocalization.Translate("More options…")));
		list.Add(new TrayMenuItem(8, GlimbarLocalization.Translate("Settings…")));
		list.Add(new TrayMenuItem(9, GlimbarLocalization.Translate("Quit Glimbar")));
		UiDispatcher.Post(() => IslandWindowHost.ShowTrayMenu(_settings, list,
			command => PostToMainThread(() => HandleOwnTrayMenuCommand(command)), anchorPoint: anchor,
			onCommandAtItem: (command, row) =>
			{
				PixelRect opener = row.Width > 0 && row.Height > 0 ? row : new PixelRect(anchor.X, anchor.Y, 1, 1);
				PostToMainThread(() =>
				{
					if (command == moreOptions)
						ShowOwnTrayMoreMenu(opener);
					else
						HandleOwnTrayMenuCommand(command);
				});
			},
			dismissed: () => PostToMainThread(() => SetTaskbarMenuOpen(false))));
	}

	private void ShowOwnTrayMoreMenu(PixelRect opener)
	{
		SetTaskbarMenuOpen(true);
		List<TrayMenuItem> list = new List<TrayMenuItem>();
		list.Add(new TrayMenuItem(1, GlimbarLocalization.Translate("Run at startup"), StartupRegistration.ReadEnabledState()));
		list.Add(new TrayMenuItem(2, GlimbarLocalization.Translate("Slim strip under maximized windows"), _settings.SlimWhenCovered));
		list.Add(new TrayMenuItem(3, GlimbarLocalization.Translate("Hide in fullscreen apps and games"), _settings.HideInFullscreen));
		list.Add(new TrayMenuItem(5, GlimbarLocalization.Translate("Gamer overlay in fullscreen games"), _settings.GamerOverlay));
		list.Add(new TrayMenuItem(4, GlimbarLocalization.Translate("Show volume in the island (hide Windows popup)"), _settings.IslandVolumeEnabled));
		list.Add(TrayMenuItem.Separator);
		string? powerMode = PowerModeService.GetActiveModeName();
		list.Add(new TrayMenuItem(11, (powerMode != null) ? GlimbarLocalization.TranslateFormat("Power mode: {0}", GlimbarLocalization.Translate(powerMode)) : GlimbarLocalization.Translate("Power mode unavailable")));
		if (_settings.ObsEnabled)
		{
			var obs = _obsClient.ObsState;
			string label = !obs.Connected ? "OBS: waiting for OBS…" : obs.Recording ? "OBS: stop recording" : "OBS: start recording";
			list.Add(new TrayMenuItem(12, GlimbarLocalization.Translate(label)));
		}
		list.Add(TrayMenuItem.Separator);
		list.Add(new TrayMenuItem(14, GlimbarLocalization.Translate("Getting started…")));
		list.Add(new TrayMenuItem(15, GlimbarLocalization.Translate("Take the tour")));
		UiDispatcher.Post(() => IslandWindowHost.ShowTrayMenu(_settings, list,
			command => PostToMainThread(() => HandleOwnTrayMenuCommand(command)), submenuOf: opener,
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
			case 10:
				SwitchDefaultAudioOutput();
				break;
			case 11:
				ShowPowerModeNotice();
				break;
			case 12:
				if (_obsClient.ObsState.Connected)
				{
					_obsClient.ToggleRecording();
				}
				else
				{
					OpenSettingsSection("Streaming", "OBS Studio");
				}
				break;
			case 1:
				if (!StartupRegistration.SetEnabled(!StartupRegistration.ReadEnabledState()).Succeeded)
					ShowNotification(GlimbarLocalization.Translate("Run at startup"),
						GlimbarLocalization.Translate("Couldn't change the startup setting. Try again."), glyph: NoticeGlyph.Warning);
				break;
			case 2:
				{
					AppSettings slimSettings = _settings with { };
					slimSettings.SlimWhenCovered = !_settings.SlimWhenCovered;
					ReplaceSettings(slimSettings);
					break;
				}
			case 3:
				{
					AppSettings fullscreenSettings = _settings with { };
					fullscreenSettings.HideInFullscreen = !_settings.HideInFullscreen;
					ReplaceSettings(fullscreenSettings);
					break;
				}
			case 5:
				{
					AppSettings overlaySettings = _settings with { };
					overlaySettings.GamerOverlay = !_settings.GamerOverlay;
					ReplaceSettings(overlaySettings);
					break;
				}
			case 4:
				ReplaceSettings(_settings.WithIslandVolume(!_settings.IslandVolumeEnabled));
				break;
			case 14:
				ShowOnboardingSettings();
				break;
			case 15:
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
