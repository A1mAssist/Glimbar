using System;
using System.Collections.Generic;
using Glimbar.Windowing;
using Glimbar.Platform;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Rendering;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Integrations;
using Glimbar.Platform.Graphics;
using Glimbar.Services.Integrations;
using SkiaSharp;

namespace Glimbar.App.Features.Panel;

internal sealed class PanelCoordinator
{
	private readonly Func<AppSettings> _settings;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly ShelfService _shelfService;
	private readonly AudioOutputService _audioOutputService;
	private readonly DisplayBrightnessController _displayBrightnessController;
	private readonly Func<double> _elapsedSeconds;
	private readonly Action _requestRedraw;
	private readonly Action _invalidateIsland;
	private readonly Action<double> _setMusicVolumeVisibleUntil;
	private readonly Func<float> _getNoticeScrollOffset;
	private readonly Action<float> _setNoticeScrollOffset;
	private readonly Func<float> _getClipboardScroll;
	private readonly Action<float> _setClipboardScroll;
	private readonly Action<float> _setNightLightStrength;
	private readonly Action<IslandWindow> _setBrightnessDragWindow;
	private readonly Func<bool> _isNotificationHud;
	private readonly Action<int> _accumulateNoticeWheel;
	private readonly Func<IslandWindow, int, bool> _scrollNoticeGroup;
	private readonly Func<IslandWindow, int, bool> _proxyHandleWheel;
	private readonly Action _resetProxyNodeList;
	private readonly Action<IslandWindow, float> _proxyScrollNodes;
	private readonly Func<IslandWindow, int, bool> _scrollControlList;
	private readonly Action<IslandWindow, CaptureKind, int> _accumulateCaptureWheel;
	private readonly Action<int, int> _scrollAgentsPanel;
	private readonly Func<int> _getSelectedHudNoticeIndex;
	private readonly Action<int> _setSelectedHudNoticeIndex;
	private readonly Func<bool> _hasTiles;
	private readonly Action<bool> _setPanelsTilesEnabled;
	private readonly Action<CardPanel> _selectIslandPanel;
	private readonly Func<string?> _demoMode;
	private readonly Action _setCallPreview;
	private readonly Action<double> _openIslandWithGrace;

	private int _panelWheelRemainder;
	private int _musicWheelRemainder;
	private float _shelfScroll;
	private (SKPoint Press, float From)? _noticePressState;

	internal PanelCoordinator(
		Func<AppSettings> settings,
		IReadOnlyList<IslandWindow> islandWindows,
		ShelfService shelfService,
		AudioOutputService audioOutputService,
		DisplayBrightnessController displayBrightnessController,
		Func<double> elapsedSeconds,
		Action requestRedraw,
		Action invalidateIsland,
		Action<double> setMusicVolumeVisibleUntil,
		Func<float> noticeScrollOffset,
		Action<float> setNoticeScrollOffset,
		Func<float> clipboardScroll,
		Action<float> setClipboardScroll,
		Action<float> setNightLightStrength,
		Action<IslandWindow> setBrightnessDragWindow,
		Func<bool> isNotificationHud,
		Action<int> accumulateNoticeWheel,
		Func<IslandWindow, int, bool> scrollNoticeGroup,
		Func<IslandWindow, int, bool> proxyHandleWheel,
		Action resetProxyNodeList,
		Action<IslandWindow, float> proxyScrollNodes,
		Func<IslandWindow, int, bool> scrollControlList,
		Action<IslandWindow, CaptureKind, int> accumulateCaptureWheel,
		Action<int, int> scrollAgentsPanel,
		Func<int> selectedHudNoticeIndex,
		Action<int> setSelectedHudNoticeIndex,
		Func<bool> hasTiles,
		Action<bool> setPanelsTilesEnabled,
		Action<CardPanel> selectIslandPanel,
		Func<string?> demoMode,
		Action setCallPreview,
		Action<double> openIslandWithGrace)
	{
		_settings = settings;
		_islandWindows = islandWindows;
		_shelfService = shelfService;
		_audioOutputService = audioOutputService;
		_displayBrightnessController = displayBrightnessController;
		_elapsedSeconds = elapsedSeconds;
		_requestRedraw = requestRedraw;
		_invalidateIsland = invalidateIsland;
		_setMusicVolumeVisibleUntil = setMusicVolumeVisibleUntil;
		_getNoticeScrollOffset = noticeScrollOffset;
		_setNoticeScrollOffset = setNoticeScrollOffset;
		_getClipboardScroll = clipboardScroll;
		_setClipboardScroll = setClipboardScroll;
		_setNightLightStrength = setNightLightStrength;
		_setBrightnessDragWindow = setBrightnessDragWindow;
		_isNotificationHud = isNotificationHud;
		_accumulateNoticeWheel = accumulateNoticeWheel;
		_scrollNoticeGroup = scrollNoticeGroup;
		_proxyHandleWheel = proxyHandleWheel;
		_resetProxyNodeList = resetProxyNodeList;
		_proxyScrollNodes = proxyScrollNodes;
		_scrollControlList = scrollControlList;
		_accumulateCaptureWheel = accumulateCaptureWheel;
		_scrollAgentsPanel = scrollAgentsPanel;
		_getSelectedHudNoticeIndex = selectedHudNoticeIndex;
		_setSelectedHudNoticeIndex = setSelectedHudNoticeIndex;
		_hasTiles = hasTiles;
		_setPanelsTilesEnabled = setPanelsTilesEnabled;
		_selectIslandPanel = selectIslandPanel;
		_demoMode = demoMode;
		_setCallPreview = setCallPreview;
		_openIslandWithGrace = openIslandWithGrace;
	}

	internal float ShelfScroll
	{
		get => _shelfScroll;
		set => _shelfScroll = value;
	}

	internal void HandlePointerDrag(IslandWindow window, Hit hit, float x, float y)
	{
		if (hit.Kind == IslandHit.NoticeScrollbar)
		{
			if (_noticePressState is not { } drag || drag.Press != window.PressOrigin)
			{
				drag = (window.PressOrigin, _getNoticeScrollOffset());
				_noticePressState = drag;
			}
			_setNoticeScrollOffset(window.Renderer.DragNoticeScroll(drag.Press.Y, y, drag.From));
			_invalidateIsland();
			return;
		}
		if (hit.Kind == IslandHit.ProxyScroll)
		{
			_proxyScrollNodes(window, y);
			_invalidateIsland();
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
			_setNightLightStrength(sliderValue);
			return;
		}
		if (hit.Kind == IslandHit.BrightnessSlider)
		{
			_setBrightnessDragWindow(window);
			_displayBrightnessController.SetTargetMonitor(Win32NativeApi.GetMonitorDeviceName(window.Monitor));
			_displayBrightnessController.QueueBrightnessChange((int)MathF.Round(sliderValue * 100f));
		}
		else
		{
			_audioOutputService.QueueVolumeChange(sliderValue);
		}
		_invalidateIsland();
	}

	internal void ScheduleSettledRedraw()
	{
		_setMusicVolumeVisibleUntil(_elapsedSeconds() + 0.9);
		foreach (IslandWindow item in _islandWindows)
		{
			item.NeedsRedraw = true;
		}
		_invalidateIsland();
	}

	internal void HandleNoticeScrollbarClick(IslandWindow window, float y)
	{
		if (_noticePressState?.Press != window.PressOrigin)
			_setNoticeScrollOffset(window.Renderer.PageNoticeScroll(y, _getNoticeScrollOffset()));
		_noticePressState = null;
	}

	internal void HandleIslandMouseWheel(IslandWindow window, int delta)
	{
		if (_settings().ReverseIslandScroll)
		{
			delta = -delta;
		}
		if (window.PanelController.Mode == IslandMode.Hud && _isNotificationHud())
		{
			_accumulateNoticeWheel(delta);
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
		if (_proxyHandleWheel(window, delta))
		{
			return;
		}
		if (_scrollControlList(window, delta))
		{
			return;
		}
		if (window.PanelController.CurrentPanel == CardPanel.Launcher && window.PanelController.ActiveCaptureKind is { } kind)
		{
			_accumulateCaptureWheel(window, kind, delta);
		}
		else if (!ScrollShelfOrClipboard(window, -delta / 120f))
		{
			var (contentHeight, viewportHeight) = window.Renderer.NoticeScrollMetrics;
			if (window.PanelController.CurrentPanel == CardPanel.Notifications && ScrollGeometry.CanScroll(contentHeight, viewportHeight))
			{
				_panelWheelRemainder = 0;
				_setNoticeScrollOffset(ScrollGeometry.ScrollByWheel(_getNoticeScrollOffset(), delta, 52f, contentHeight, viewportHeight));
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
					_scrollAgentsPanel(direction, window.Renderer.AgentCount - window.Renderer.VisibleAgentRows);
				}
				else
				{
					window.PanelController.CyclePanel(direction);
					if (window.PanelController.CurrentPanel != CardPanel.Proxy)
						_resetProxyNodeList();
					window.LogPanelAction($"the wheel turned it to the {window.PanelController.CurrentPanel} tab");
				}
			}
		}
		_invalidateIsland();
	}

	internal void HandleIslandWheelScroll(IslandWindow window, int delta)
	{
		if (window.PanelController.Mode == IslandMode.Expanded)
		{
			if (_settings().ReverseIslandScroll)
			{
				delta = -delta;
			}
			if (window.PanelController.CurrentPanel == CardPanel.Proxy && _proxyHandleWheel(window, delta))
			{
				_requestRedraw();
				return;
			}
			if (!_scrollNoticeGroup(window, delta) && ScrollShelfOrClipboard(window, (float)delta / 120f))
			{
				_requestRedraw();
			}
		}
	}

	internal bool ScrollShelfOrClipboard(IslandWindow window, float delta)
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
					_setClipboardScroll(Math.Clamp(_getClipboardScroll() + delta, 0f, window.Renderer.ClipboardScrollUnitCount - window.Renderer.VisibleClipboardUnits));
					return true;
				}
				break;
		}
		return false;
	}

	internal static void EnsureIslandOnTop(IslandWindow window)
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

	internal void OpenPendingCardPanel()
	{
		int selectedPanelIndex = _getSelectedHudNoticeIndex();
		if (selectedPanelIndex >= 0)
		{
			_setSelectedHudNoticeIndex(-1);
			_setPanelsTilesEnabled(_hasTiles());
			_selectIslandPanel((CardPanel)selectedPanelIndex);
			if (_demoMode() is "camera" or "call")
			{
				_setCallPreview();
			}
			if (_demoMode() != "timer")
			{
				_openIslandWithGrace(_elapsedSeconds());
			}
			_requestRedraw();
		}
	}
}
