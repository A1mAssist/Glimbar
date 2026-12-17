using System;
using Glimbar.Windowing;
using Glimbar.Platform;
using Glimbar.Scene;
using Glimbar.Rendering;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Platform.Graphics;
using Glimbar.Services.Integrations;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void HandlePointerDrag(IslandWindow window, Hit hit, float x, float y)
	{
		if (hit.Kind == IslandHit.NoticeScrollbar)
		{
			if (_noticePressState is not { } drag || drag.Press != window.PressOrigin)
			{
				drag = (window.PressOrigin, _noticeScrollOffset);
				_noticePressState = drag;
			}
			_noticeScrollOffset = window.Renderer.DragNoticeScroll(drag.Press.Y, y, drag.From);
			InvalidateIsland();
			return;
		}
		if (hit.Kind == IslandHit.ProxyScroll)
		{
			_proxyNodeScroll = window.Renderer.ProxyScrollOffset(y, _proxyNodeScroll);
			InvalidateIsland();
			return;
		}
		float sliderValue = window.Renderer.GetSliderValue(hit.Kind, x, y);
		if (sliderValue < 0f)
		{
			return;
		}
		if (hit.Kind == IslandHit.MusicVolume)
		{
			_audioOutputService.QueueVolumeChange(sliderValue);
			ScheduleSettledRedraw();
			return;
		}
		if (hit.Kind == IslandHit.NightLightStrength)
		{
			SetNightLightStrength(sliderValue);
			return;
		}
		if (hit.Kind == IslandHit.BrightnessSlider)
		{
			_brightnessDragWindow = window;
			_displayBrightnessController.SetTargetMonitor(Win32NativeApi.GetMonitorDeviceName(window.Monitor));
			_displayBrightnessController.QueueBrightnessChange((int)MathF.Round(sliderValue * 100f));
		}
		else
		{
			_audioOutputService.QueueVolumeChange(sliderValue);
		}
		InvalidateIsland();
	}

	private void ScheduleSettledRedraw()
	{
		_musicVolumeVisibleUntil = _uptimeStopwatch.Elapsed.TotalSeconds + 0.9;
		foreach (IslandWindow item in _islandWindows)
		{
			item.NeedsRedraw = true;
		}
		InvalidateIsland();
	}

	private void HandleIslandMouseWheel(IslandWindow window, int delta)
	{
		if (_settings.ReverseIslandScroll)
		{
			delta = -delta;
		}
		if (window.PanelController.Mode == IslandMode.Hud && _hudKind == HudKind.Notification)
		{
			AccumulateNoticeWheel(delta);
			return;
		}
		if (window.PanelController.Mode != IslandMode.Expanded)
		{
			return;
		}
		if (window.PanelController.CurrentPanel == CardPanel.Media)
		{
			_musicWheelRemainder += delta;
			VolumeSnapshot volume = _audioOutputService.VolumeSnapshot;
			float level = volume.Muted ? 0f : volume.Level;
			bool unmute = false;
			bool changed = false;
			while (Math.Abs(_musicWheelRemainder) >= 120)
			{
				int wheelDelta = Math.Sign(_musicWheelRemainder) * 120;
				_musicWheelRemainder -= wheelDelta;
				level = LyricStyleCatalog.QuantizeLevel(level, wheelDelta);
				unmute |= volume.Muted && wheelDelta > 0;
				changed = true;
			}
			if (changed)
			{
				_audioOutputService.QueueVolumeChange(level, unmute);
				ScheduleSettledRedraw();
			}
			return;
		}
		if (HandleProxyWheel(window, delta))
		{
			return;
		}
		if (ScrollControlList(window, delta))
		{
			return;
		}
		if (window.PanelController.CurrentPanel == CardPanel.Launcher && window.PanelController.ActiveCaptureKind is { } kind)
		{
			AccumulateCaptureWheel(window, kind, delta);
		}
		else if (!ScrollShelfOrClipboard(window, -delta / 120f))
		{
			var (contentHeight, viewportHeight) = window.Renderer.NoticeScrollMetrics;
			if (window.PanelController.CurrentPanel == CardPanel.Notifications && ScrollGeometry.CanScroll(contentHeight, viewportHeight))
			{
				_panelWheelRemainder = 0;
				_noticeScrollOffset = ScrollGeometry.ScrollByWheel(_noticeScrollOffset, delta, 52f, contentHeight, viewportHeight);
			}
			else
			{
				_panelWheelRemainder += delta;
				if (Math.Abs(_panelWheelRemainder) < 120)
					return;
				int direction = _panelWheelRemainder > 0 ? -1 : 1;
				_panelWheelRemainder = 0;
				if (window.PanelController.CurrentPanel == CardPanel.Agents && window.Renderer.AgentCount > window.Renderer.VisibleAgentRows)
				{
					_agentPanelScroll = Math.Clamp(_agentPanelScroll + direction, 0, window.Renderer.AgentCount - window.Renderer.VisibleAgentRows);
				}
				else
				{
					window.PanelController.CyclePanel(direction);
					if (window.PanelController.CurrentPanel != CardPanel.Proxy)
					{
						_proxyNodeListOpen = false;
						_proxyNodeScroll = 0;
					}
					window.LogPanelAction($"the wheel turned it to the {window.PanelController.CurrentPanel} tab");
				}
			}
		}
		InvalidateIsland();
	}

	private void HandleIslandWheelScroll(IslandWindow window, int delta)
	{
		if (window.PanelController.Mode == IslandMode.Expanded)
		{
			if (_settings.ReverseIslandScroll)
			{
				delta = -delta;
			}
			if (window.PanelController.CurrentPanel == CardPanel.Proxy && HandleProxyWheel(window, delta))
			{
				_redraw.Request();
				return;
			}
			if (!ScrollNoticeGroup(window, delta) && ScrollShelfOrClipboard(window, (float)delta / 120f))
			{
				_redraw.Request();
			}
		}
	}

	private bool ScrollShelfOrClipboard(IslandWindow window, float delta)
	{
		switch (window.PanelController.CurrentPanel)
		{
			case CardPanel.Shelf:
				if (_shelfService.Items.Count > window.Renderer.VisibleShelfSlots)
				{
					_shelfScroll = Math.Clamp(_shelfScroll + delta, 0f, _shelfService.Items.Count - window.Renderer.VisibleShelfSlots);
					return true;
				}
				break;
			case CardPanel.Clipboard:
				if (window.Renderer.ClipboardScrollUnitCount > window.Renderer.VisibleClipboardUnits)
				{
					_clipboardScroll = Math.Clamp(_clipboardScroll + delta, 0f, window.Renderer.ClipboardScrollUnitCount - window.Renderer.VisibleClipboardUnits);
					return true;
				}
				break;
		}
		return false;
	}

	private static void EnsureIslandOnTop(IslandWindow window)
	{
		ForegroundWindowWatcher foregroundWatcher = window.ForegroundWatcher;
		int zOrderTarget = global::Glimbar.Core.Security.OcclusionRule.ResolveZOrder(foregroundWatcher.CurrentOcclusion == Occlusion.Fullscreen, foregroundWatcher.ExclusiveFullscreen, foregroundWatcher.GetFullscreenProcessId(), foregroundWatcher.TopWindowProcessId);
		if (window.Overlay.ShouldBringToTop(zOrderTarget))
		{
			window.Overlay.BringToTop();
			window.NeedsRedraw = true;
			AppLogger.Log("Island was under another window; put back on top.");
		}
	}

	private void OpenPendingCardPanel()
	{
		int selectedPanelIndex = _selectedHudNoticeIndex;
		if (selectedPanelIndex >= 0)
		{
			_selectedHudNoticeIndex = -1;
			ForEachCardPanel((CardPanelController cardPanel) =>
			{
				cardPanel.SetTilesEnabled(_tileBoard.Count > 0);
			});
			IslandWindow.PanelController.SelectPanel((CardPanel)selectedPanelIndex);
			if (DemoMode is "camera" or "call")
			{
				_callPreview = true;
			}
			if (DemoMode != "timer")
			{
				IslandWindow.SetOpenWithGracePeriod(true, _uptimeStopwatch.Elapsed.TotalSeconds, "the demo");
			}
			_redraw.Request();
		}
	}
}
