using System;
using System.Collections.Generic;
using Glimbar.Windowing;
using Glimbar.Platform;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Rendering;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Integrations;
using Glimbar.App.Features.Agents;
using Glimbar.App.Features.Capture;
using Glimbar.App.Features.Clipboard;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Demo;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Media;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.Proxy;
using Glimbar.App.Features.Shelf;
using Glimbar.Platform.Graphics;
using Glimbar.Services.Integrations;
using SkiaSharp;

namespace Glimbar.App.Features.Panel;

internal sealed class PanelCoordinator
{
	private readonly Func<AppSettings> _settings;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly ShelfCoordinator _shelf;
	private readonly ClipboardCoordinator _clipboard;
	private readonly AudioCoordinator _audio;
	private readonly DisplayBrightnessController _displayBrightnessController;
	private readonly Func<double> _elapsedSeconds;
	private readonly Action _requestRedraw;
	private readonly Action _invalidateIsland;
  private readonly MediaCoordinator _media;
	private readonly NotificationCoordinator _notifications;
  private readonly QuickSettingsCoordinator _quickSettings;
	private readonly Action<IslandWindow> _setBrightnessDragWindow;
  private readonly HudCoordinator _hud;
  private readonly ProxyCoordinator _proxy;
  private readonly ControlListCoordinator _controlList;
  private readonly CaptureCoordinator _capture;
  private readonly AgentsCoordinator _agents;
	private readonly Func<bool> _hasTiles;
	private readonly Action<bool> _setPanelsTilesEnabled;
	private readonly Action<CardPanel> _selectIslandPanel;
  private readonly DemoCoordinator _demo;
	private readonly Action<double> _openIslandWithGrace;

	private int _panelWheelRemainder;
	private int _musicWheelRemainder;
	private volatile int _selectedHudNoticeIndex = -1;

	internal int SelectedHudNoticeIndex { get => _selectedHudNoticeIndex; set => _selectedHudNoticeIndex = value; }

	internal PanelCoordinator(
		Func<AppSettings> settings,
		IReadOnlyList<IslandWindow> islandWindows,
		ShelfCoordinator shelf,
		ClipboardCoordinator clipboard,
		AudioCoordinator audio,
		DisplayBrightnessController displayBrightnessController,
		Func<double> elapsedSeconds,
		Action requestRedraw,
		Action invalidateIsland,
    MediaCoordinator media,
		NotificationCoordinator notifications,
    QuickSettingsCoordinator quickSettings,
		Action<IslandWindow> setBrightnessDragWindow,
    HudCoordinator hud,
    ProxyCoordinator proxy,
    ControlListCoordinator controlList,
    CaptureCoordinator capture,
    AgentsCoordinator agents,
		Func<bool> hasTiles,
		Action<bool> setPanelsTilesEnabled,
		Action<CardPanel> selectIslandPanel,
    DemoCoordinator demo,
		Action<double> openIslandWithGrace)
	{
		_settings = settings;
		_islandWindows = islandWindows;
		_shelf = shelf;
		_clipboard = clipboard;
		_audio = audio;
		_displayBrightnessController = displayBrightnessController;
		_elapsedSeconds = elapsedSeconds;
		_requestRedraw = requestRedraw;
		_invalidateIsland = invalidateIsland;
    _media = media;
		_notifications = notifications;
    _quickSettings = quickSettings;
		_setBrightnessDragWindow = setBrightnessDragWindow;
    _hud = hud;
    _proxy = proxy;
    _controlList = controlList;
    _capture = capture;
    _agents = agents;
		_hasTiles = hasTiles;
		_setPanelsTilesEnabled = setPanelsTilesEnabled;
		_selectIslandPanel = selectIslandPanel;
    _demo = demo;
		_openIslandWithGrace = openIslandWithGrace;
	}

	internal float ShelfScroll
	{
		get => _shelf.PanelScroll;
	}

	internal void HandlePointerDrag(IslandWindow window, Hit hit, float x, float y)
	{
		if (hit.Kind == IslandHit.NoticeScrollbar)
		{
			_notifications.DragScrollbar(window, y);
			_invalidateIsland();
			return;
		}
		if (hit.Kind == IslandHit.ProxyScroll)
		{
      _proxy.ScrollNodes(window, y);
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
			_audio.QueueVolumeChange(sliderValue);
			ScheduleSettledRedraw();
			return;
		}
		if (hit.Kind == IslandHit.NightLightStrength)
		{
      _quickSettings.SetNightLightStrength(sliderValue);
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
			_audio.QueueVolumeChange(sliderValue);
		}
		_invalidateIsland();
	}

	internal void ScheduleSettledRedraw()
	{
    _media.NoteMusicVolumeActivity();
		foreach (IslandWindow item in _islandWindows)
		{
			item.NeedsRedraw = true;
		}
		_invalidateIsland();
	}

	internal void HandleNoticeScrollbarClick(IslandWindow window, float y)
	{
		_notifications.HandleScrollbarClick(window, y);
	}

	internal void HandleIslandMouseWheel(IslandWindow window, int delta)
	{
		if (_settings().ReverseIslandScroll)
		{
			delta = -delta;
		}
    if (window.PanelController.Mode == IslandMode.Hud && _hud.IsShowing(HudKind.Notification))
		{
			_notifications.HandleHudWheel(delta);
			return;
		}
		if (window.PanelController.Mode != IslandMode.Expanded)
		{
			return;
		}
		if (window.PanelController.CurrentPanel == CardPanel.Media)
		{
			_musicWheelRemainder += delta;
			VolumeSnapshot volume = _audio.VolumeSnapshot;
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
				_audio.QueueVolumeChange(level, unmute);
				ScheduleSettledRedraw();
			}
			return;
		}
    if (_proxy.HandleWheel(window, delta))
		{
			return;
		}
    if (_controlList.ScrollBy(window, delta))
		{
			return;
		}
		if (window.PanelController.CurrentPanel == CardPanel.Launcher && window.PanelController.ActiveCaptureKind is { } kind)
		{
      _capture.AccumulateWheel(window, kind, delta);
		}
		else if (!ScrollShelfOrClipboard(window, -delta / 120f))
		{
			var (contentHeight, viewportHeight) = window.Renderer.NoticeScrollMetrics;
			if (window.PanelController.CurrentPanel == CardPanel.Notifications && ScrollGeometry.CanScroll(contentHeight, viewportHeight))
			{
				_panelWheelRemainder = 0;
				_notifications.ScrollPanel(delta, contentHeight, viewportHeight);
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
          _agents.ScrollPanel(direction, window.Renderer.AgentCount - window.Renderer.VisibleAgentRows);
				}
				else
				{
					window.PanelController.CyclePanel(direction);
					if (window.PanelController.CurrentPanel != CardPanel.Proxy)
            _proxy.ResetNodeList();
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
      if (window.PanelController.CurrentPanel == CardPanel.Proxy && _proxy.HandleWheel(window, delta))
			{
				_requestRedraw();
				return;
			}
			if (!_notifications.ScrollGroup(window, delta) && ScrollShelfOrClipboard(window, (float)delta / 120f))
			{
				_requestRedraw();
			}
		}
	}

	internal bool ScrollShelfOrClipboard(IslandWindow window, float delta)
	{
		return window.PanelController.CurrentPanel switch
		{
			CardPanel.Shelf => _shelf.Scroll(window, delta),
			CardPanel.Clipboard => _clipboard.Scroll(window, delta),
			_ => false
		};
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
		int selectedPanelIndex = _selectedHudNoticeIndex;
		if (selectedPanelIndex >= 0)
		{
			_selectedHudNoticeIndex = -1;
			_setPanelsTilesEnabled(_hasTiles());
			_selectIslandPanel((CardPanel)selectedPanelIndex);
      if (_demo.Mode is "camera" or "call")
			{
        _audio.SetCallPreview(true);
			}
      if (_demo.Mode != "timer")
			{
				_openIslandWithGrace(_elapsedSeconds());
			}
			_requestRedraw();
		}
	}
}
