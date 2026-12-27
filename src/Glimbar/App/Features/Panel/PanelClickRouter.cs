using System;
using Glimbar.Core.Integrations;
using Glimbar.Core.Widgets;
using Glimbar.Rendering;
using Glimbar.Scene;

namespace Glimbar.App.Features.Panel;

internal sealed class PanelClickRouter(
	PanelCoordinator input,
	Func<double> elapsedSeconds,
	Action requestRedraw,
	Action resetProxyNodeList,
	Action<IslandWindow, float> proxyScrollNodes,
	Action<IslandWindow, Hit> proxyHandleClick,
	Action<string, string> openSettingsSection,
	Action<IslandWindow, IslandHit, float> handleMediaClick,
	Action<IslandWindow, Hit> handleShelfClick,
	Action<Hit> handleClipboardClick,
	Action<IslandWindow> activateCurrentHudNotice,
	Action<IslandWindow, Hit> handleNoticeClick,
	Action clearNotices,
	Action<IslandHit> handleTimerClick,
	Action<Hit> handleWidgetClick,
	Action<Hit> handleRemindersClick,
	Action<IslandWindow, Hit> handleAgentsPanelHit,
	Action<int> setPinnedAppSlot,
	Action<IslandWindow, Hit> handleCapturePanelHit,
	Action<Hit> handleControlClick,
	Action<IslandWindow, Hit> handleCallClick,
	Action<IslandWindow, IslandHit> handleCaptureShortcut)
{
	internal void HandleIslandClick(IslandWindow window, Hit hit, float x, float y)
	{
		switch (hit.Kind)
		{
			case IslandHit.Pet:
				window.PokePet(elapsedSeconds());
				window.NeedsRedraw = true;
				return;
			case IslandHit.Companion:
				if (window.PanelController.SwapCompanion())
				{
					window.Renderer.StartPressBounce(IslandHit.Companion);
					window.NeedsRedraw = true;
				}
				return;
			case IslandHit.ActivitySwitch or IslandHit.ActivityPin or IslandHit.ActivityUnpin
				or IslandHit.ActivityHide or IslandHit.ActivityRestore:
				if (window.PanelController.HandleActivityAction(hit))
				{
					window.NeedsRedraw = true;
					if (hit.Kind == IslandHit.ActivitySwitch) window.CloseUntilPointerLeaves();
				}
				return;
			case IslandHit.Tab:
				window.PanelController.SelectPanel((CardPanel)hit.Index);
				if ((CardPanel)hit.Index != CardPanel.Proxy)
					resetProxyNodeList();
				window.LogPanelAction($"a click turned it to the {window.PanelController.CurrentPanel} tab");
				break;
			case IslandHit.StatsOpen or IslandHit.StatsBack:
				window.PanelController.SetStatsDetailsOpen(hit.Kind == IslandHit.StatsOpen);
				break;
			case IslandHit.WidgetSettings:
				window.CloseUntilPointerLeaves();
				openSettingsSection("Widgets", hit.Index == (int)WidgetTiles.Clock ? "Clock" : "Widgets");
				break;
			case IslandHit.PrivacyDot:
				window.CloseUntilPointerLeaves();
				openSettingsSection("Activities", "Activity alerts");
				break;

			case IslandHit.MusicVolume or IslandHit.BrightnessSlider or IslandHit.VolumeSlider or IslandHit.AppVolumeSlider or IslandHit.NightLightStrength:
				input.HandlePointerDrag(window, hit, x, y);
				break;
			case IslandHit.ProxyScroll:
				proxyScrollNodes(window, y);
				break;
			case IslandHit.PlayPause or IslandHit.Next or IslandHit.Previous or IslandHit.Progress
				or IslandHit.Lyrics or IslandHit.MusicMute or IslandHit.MusicSource:
				handleMediaClick(window, hit.Kind, x);
				break;
			case IslandHit.StripPrevious or IslandHit.StripNext:
				input.ScrollShelfOrClipboard(window, hit.Kind == IslandHit.StripPrevious ? -2f : 2f);
				break;
			case IslandHit.ShelfItem or IslandHit.ShelfPin or IslandHit.ShelfRemove or IslandHit.ShelfClear or IslandHit.ShelfSelect
				or IslandHit.ShelfSelectAll or IslandHit.ShelfShare or IslandHit.ShelfToPhone or IslandHit.ShelfFromPhone:
				handleShelfClick(window, hit);
				break;
			case IslandHit.ClipboardItem or IslandHit.ClipboardRemove or IslandHit.ClipboardPin or IslandHit.ClipboardText
				or IslandHit.ClipboardClear or IslandHit.ClipboardFilter or IslandHit.ClipboardLayout
				or IslandHit.ClipboardSnippet or IslandHit.SnippetItem or IslandHit.SnippetRemove:
				handleClipboardClick(hit);
				break;

			case IslandHit.Notification:
				activateCurrentHudNotice(window);
				break;
			case IslandHit.NoticeItem or IslandHit.NoticeOpen or IslandHit.NoticeIcon or IslandHit.NoticeRemove
				or IslandHit.NoticeRead or IslandHit.NoticeSnooze
				or IslandHit.NoticeStackPrevious or IslandHit.NoticeStackNext or IslandHit.NoticeStackCollapse:
				handleNoticeClick(window, hit);
				break;
			case IslandHit.NoticeClear:
				clearNotices();
				break;
			case IslandHit.NoticeScrollbar:
				input.HandleNoticeScrollbarClick(window, y);
				break;

			case IslandHit.TimerToggle or IslandHit.TimerReset or IslandHit.TimerShorter or IslandHit.TimerLonger:
				handleTimerClick(hit.Kind);
				break;
			case IslandHit.RemindersOpen or IslandHit.RemindersClose or IslandHit.ReminderAdd or IslandHit.ReminderNew
				or IslandHit.ReminderSnooze or IslandHit.ReminderDismiss or IslandHit.ReminderDone:
				handleRemindersClick(hit);
				break;
			case IslandHit.TodoToggle or IslandHit.TodoAdd or IslandHit.PhotoOpen or IslandHit.NoteOpen
				or IslandHit.TextWidgetEdit or IslandHit.CalcOpen or IslandHit.SiteOpen:
				handleWidgetClick(hit);
				break;

			case IslandHit.AgentPill or IslandHit.AgentRow or IslandHit.AgentsClear or IslandHit.AgentBack
				or IslandHit.AgentReply or IslandHit.AgentStop or IslandHit.AgentNew or IslandHit.AgentTerminal:
				handleAgentsPanelHit(window, hit);
				break;
			case IslandHit.LaunchSlot:
				setPinnedAppSlot(hit.Index);
				break;
			case IslandHit.Screenshot or IslandHit.Snip or IslandHit.ScreenRecord or IslandHit.StopRecording:
				handleCaptureShortcut(window, hit.Kind);
				break;
			case IslandHit.CaptureBack or IslandHit.CaptureTab or IslandHit.CaptureGridToggle or IslandHit.CaptureCard
				or IslandHit.CaptureCopy or IslandHit.CaptureFolder or IslandHit.CaptureOpen or IslandHit.CaptureTake
				or IslandHit.CapturePrevious or IslandHit.CaptureNext:
				handleCapturePanelHit(window, hit);
				break;
			case IslandHit.ControlMore or IslandHit.ControlListRow or IslandHit.ControlListClose or IslandHit.ControlListLink
				or IslandHit.PowerPlanChip or IslandHit.PowerModeChip or IslandHit.NightLightToggle or IslandHit.FocusToggle
				or IslandHit.MuteToggle or IslandHit.AppMute or IslandHit.BluetoothToggle or IslandHit.WiFiToggle:
				handleControlClick(hit);
				break;
			case IslandHit.MicToggle or IslandHit.CallOutput or IslandHit.CallInput or IslandHit.DevicePick
				or IslandHit.DevicePickerClose or IslandHit.CallPreview or IslandHit.CallTestSound
				or IslandHit.CallTestMic or IslandHit.CallJoin:
				handleCallClick(window, hit);
				break;
			case IslandHit.ProxyMode or IslandHit.ProxyList or IslandHit.ProxyNode
				or IslandHit.ProxyDelay or IslandHit.ProxyRetry or IslandHit.ProxySettings:
				proxyHandleClick(window, hit);
				break;
		}

		// Stale rows and unhandled hits still need the post-click redraw.
		requestRedraw();
	}

}
