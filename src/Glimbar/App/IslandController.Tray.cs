using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Windowing;
using Glimbar.Shell.Taskbar;
using Glimbar.Platform.Interop;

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
		list.Add(new TrayMenuItem(10, GlimbarLocalization.Translate("Switch audio output")));
		if (_settings.ObsEnabled)
		{
			var obs = _obsClient.ObsState;
			string label = !obs.Connected ? "OBS: waiting for OBS…" : obs.Recording ? "OBS: stop recording" : "OBS: start recording";
			list.Add(new TrayMenuItem(12, GlimbarLocalization.Translate(label)));
		}
		list.Add(TrayMenuItem.Separator);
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
			case 10:
				SwitchDefaultAudioOutput();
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
