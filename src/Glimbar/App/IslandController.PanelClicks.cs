using Glimbar.Core.Integrations;
using Glimbar.Core.Widgets;
using Glimbar.Rendering;
using Glimbar.Scene;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void HandleIslandClick(IslandWindow window, Hit hit, float x, float y)
	{
		switch (hit.Kind)
		{
			case IslandHit.Pet:
				window.PokePet(_uptimeStopwatch.Elapsed.TotalSeconds);
				break;
			case IslandHit.Companion:
				if (window.PanelController.SwapCompanion())
				{
					window.Renderer.StartPressBounce(IslandHit.Companion);
					window.NeedsRedraw = true;
				}
				break;
			case IslandHit.Tab:
				window.PanelController.SelectPanel((CardPanel)hit.Index);
				if ((CardPanel)hit.Index != CardPanel.Proxy)
					_proxyCoordinator.ResetNodeList();
				window.LogPanelAction($"a click turned it to the {window.PanelController.CurrentPanel} tab");
				break;
			case IslandHit.WidgetSettings:
				window.CloseUntilPointerLeaves();
				OpenSettingsSection("Widgets", hit.Index == (int)WidgetTiles.Clock ? "Clock" : "Widgets");
				break;
			case IslandHit.PrivacyDot:
				window.CloseUntilPointerLeaves();
				OpenSettingsSection("Island", "Live activities");
				break;

			case IslandHit.MusicVolume or IslandHit.BrightnessSlider or IslandHit.VolumeSlider or IslandHit.NightLightStrength:
				HandlePointerDrag(window, hit, x, y);
				break;
			case IslandHit.ProxyScroll:
				_proxyCoordinator.ScrollNodes(window, y);
				break;
			case IslandHit.PlayPause or IslandHit.Next or IslandHit.Previous or IslandHit.Progress
				or IslandHit.Lyrics or IslandHit.MusicMute or IslandHit.MusicSource:
				HandleMediaClick(window, hit.Kind, x);
				break;
			case IslandHit.StripPrevious or IslandHit.StripNext:
				ScrollShelfOrClipboard(window, hit.Kind == IslandHit.StripPrevious ? -2f : 2f);
				break;
			case IslandHit.ShelfItem or IslandHit.ShelfRemove or IslandHit.ShelfClear or IslandHit.ShelfSelect
				or IslandHit.ShelfSelectAll or IslandHit.ShelfShare or IslandHit.ShelfToPhone or IslandHit.ShelfFromPhone:
				HandleShelfClick(window, hit);
				break;
			case IslandHit.ClipboardItem or IslandHit.ClipboardRemove or IslandHit.ClipboardPin or IslandHit.ClipboardText
				or IslandHit.ClipboardClear or IslandHit.ClipboardFilter or IslandHit.ClipboardLayout
				or IslandHit.ClipboardSnippet or IslandHit.SnippetItem or IslandHit.SnippetRemove:
				HandleClipboardClick(hit);
				break;

			case IslandHit.Notification:
				ActivateCurrentHudNotice();
				break;
			case IslandHit.NoticeItem or IslandHit.NoticeOpen or IslandHit.NoticeIcon or IslandHit.NoticeRemove
				or IslandHit.NoticeStackPrevious or IslandHit.NoticeStackNext or IslandHit.NoticeStackCollapse:
				HandleNoticeClick(window, hit);
				break;
			case IslandHit.NoticeClear:
				_selectedNotice = null;
				_noticeQueue.Clear();
				break;
			case IslandHit.NoticeScrollbar:
				HandleNoticeScrollbarClick(window, y);
				break;

			case IslandHit.TimerToggle or IslandHit.TimerReset or IslandHit.TimerShorter or IslandHit.TimerLonger:
				HandleTimerClick(hit.Kind);
				break;
			case IslandHit.RemindersOpen or IslandHit.RemindersClose or IslandHit.ReminderAdd or IslandHit.ReminderNew
				or IslandHit.ReminderSnooze or IslandHit.ReminderDismiss or IslandHit.ReminderDone:
				_reminders.HandleClick(hit);
				break;
			case IslandHit.TodoToggle or IslandHit.TodoAdd or IslandHit.PhotoOpen or IslandHit.NoteOpen
				or IslandHit.TextWidgetEdit or IslandHit.CalcOpen or IslandHit.SiteOpen:
				HandleWidgetClick(hit);
				break;

			case IslandHit.AgentPill or IslandHit.AgentRow or IslandHit.AgentsClear or IslandHit.AgentBack
				or IslandHit.AgentReply or IslandHit.AgentStop or IslandHit.AgentNew or IslandHit.AgentTerminal:
				_agents.HandlePanelHit(window, hit);
				break;
			case IslandHit.LaunchSlot:
				SetPinnedAppSlot(hit.Index);
				break;
			case IslandHit.Screenshot or IslandHit.Snip or IslandHit.ScreenRecord or IslandHit.StopRecording:
				HandleCaptureShortcut(window, hit.Kind);
				break;
			case IslandHit.CaptureBack or IslandHit.CaptureTab or IslandHit.CaptureGridToggle or IslandHit.CaptureCard
				or IslandHit.CaptureCopy or IslandHit.CaptureFolder or IslandHit.CaptureOpen or IslandHit.CaptureTake
				or IslandHit.CapturePrevious or IslandHit.CaptureNext:
				HandleCapturePanelHit(window, hit);
				break;
			case IslandHit.ControlMore or IslandHit.ControlListRow or IslandHit.ControlListClose or IslandHit.ControlListLink
				or IslandHit.PowerPlanChip or IslandHit.PowerModeChip or IslandHit.NightLightToggle or IslandHit.FocusToggle
				or IslandHit.MuteToggle or IslandHit.BluetoothToggle or IslandHit.WiFiToggle:
				switch (hit.Kind)
				{
					case IslandHit.ControlMore:
						_controlList.Open((ControlListKind)hit.Index);
						break;
					case IslandHit.ControlListRow:
						_controlList.ActivateRow(hit.Index);
						break;
					case IslandHit.ControlListClose:
						_controlList.Close();
						break;
					case IslandHit.ControlListLink:
						_controlList.OpenSettings();
						break;
					case IslandHit.PowerPlanChip:
						_controlList.ActivatePowerPlanChip(hit.Index);
						break;
					case IslandHit.PowerModeChip:
						_power.SelectPowerMode(hit.Index);
						break;
					case IslandHit.NightLightToggle:
						_quickSettings.ToggleNightLight();
						break;
					case IslandHit.FocusToggle:
						_quickSettings.ToggleFocusAssist();
						break;
					case IslandHit.MuteToggle:
						_audio.QueueMuteToggle();
						break;
					case IslandHit.BluetoothToggle:
						_connectivity.ToggleBluetoothPower();
						break;
					case IslandHit.WiFiToggle:
						_connectivity.ToggleWifiPower();
						break;
				}
				break;
			case IslandHit.MicToggle or IslandHit.CallOutput or IslandHit.CallInput or IslandHit.DevicePick
				or IslandHit.DevicePickerClose or IslandHit.CallPreview or IslandHit.CallTestSound
				or IslandHit.CallTestMic or IslandHit.CallJoin:
				_audio.HandleCallClick(window, hit, index =>
					index >= 0 && index < _calendarEvents.Count ? _calendarEvents[index].Link : null);
				break;
			case IslandHit.ProxyMode or IslandHit.ProxyList or IslandHit.ProxyNode
				or IslandHit.ProxyDelay or IslandHit.ProxyRetry or IslandHit.ProxySettings:
				_proxyCoordinator.HandleClick(window, hit);
				break;
		}

		// Stale rows and unhandled hits still need the post-click redraw.
		_redraw.Request();
	}

	private void HandleNoticeScrollbarClick(IslandWindow window, float y)
	{
		if (_noticePressState?.Press != window.PressOrigin)
			_noticeScrollOffset = window.Renderer.PageNoticeScroll(y, _noticeScrollOffset);
		_noticePressState = null;
	}

	private void HandleCaptureShortcut(IslandWindow window, IslandHit kind)
	{
		switch (kind)
		{
			case IslandHit.Screenshot:
				SwitchCaptureKind(window, CaptureKind.Screenshot);
				break;
			case IslandHit.Snip:
				SwitchCaptureKind(window, CaptureKind.Snip);
				break;
			case IslandHit.ScreenRecord:
				SwitchCaptureKind(window, CaptureKind.Recording);
				break;
			case IslandHit.StopRecording:
				if (_screenRecorder.IsRecording())
				{
					ToggleScreenRecording();
					OpenRecordingLauncher(window);
				}
				break;
		}
	}
}
