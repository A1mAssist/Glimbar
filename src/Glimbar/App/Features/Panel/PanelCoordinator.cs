using System;
using System.Collections.Generic;
using System.Diagnostics;
using Glimbar.Windowing;
using Glimbar.Platform;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Rendering;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Integrations;
using Glimbar.App.Features.Agents;
using Glimbar.App.Features.Background;
using Glimbar.App.Features.Capture;
using Glimbar.App.Features.Clipboard;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Demo;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Media;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.Proxy;
using Glimbar.App.Features.Shelf;
using Glimbar.App.Runtime;
using Glimbar.Platform.Graphics;
using Glimbar.Services.Integrations;
using SkiaSharp;

namespace Glimbar.App.Features.Panel;

internal sealed class PanelCoordinator
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly ShelfCoordinator _shelf;
	private readonly ClipboardCoordinator _clipboard;
	private readonly AudioCoordinator _audio;
	private readonly DisplayBrightnessController _displayBrightnessController;
	private readonly Stopwatch _uptimeStopwatch;
  private readonly MediaCoordinator _media;
	private readonly NotificationCoordinator _notifications;
  private readonly QuickSettingsCoordinator _quickSettings;
  private readonly HudCoordinator _hud;
  private readonly ProxyCoordinator _proxy;
  private readonly ControlListCoordinator _controlList;
  private readonly CaptureCoordinator _capture;
  private readonly AgentsCoordinator _agents;
  private readonly DemoCoordinator _demo;
	private DisplayCoordinator _display = null!;
	private RedrawRequest _redraw = null!;
	private BackgroundServicesCoordinator _backgroundServices = null!;

	private int _panelWheelRemainder;
	private int _musicWheelRemainder;
	private volatile int _selectedHudNoticeIndex = -1;

	internal int SelectedHudNoticeIndex { get => _selectedHudNoticeIndex; set => _selectedHudNoticeIndex = value; }

	internal PanelCoordinator(
		RuntimeSettingsStore settingsStore,
		IReadOnlyList<IslandWindow> islandWindows,
		ShelfCoordinator shelf,
		ClipboardCoordinator clipboard,
		AudioCoordinator audio,
		DisplayBrightnessController displayBrightnessController,
		Stopwatch uptimeStopwatch,
    MediaCoordinator media,
		NotificationCoordinator notifications,
    QuickSettingsCoordinator quickSettings,
    HudCoordinator hud,
    ProxyCoordinator proxy,
    ControlListCoordinator controlList,
    CaptureCoordinator capture,
    AgentsCoordinator agents,
    DemoCoordinator demo)
	{
		_settingsStore = settingsStore;
		_islandWindows = islandWindows;
		_shelf = shelf;
		_clipboard = clipboard;
		_audio = audio;
		_displayBrightnessController = displayBrightnessController;
		_uptimeStopwatch = uptimeStopwatch;
    _media = media;
		_notifications = notifications;
    _quickSettings = quickSettings;
    _hud = hud;
    _proxy = proxy;
    _controlList = controlList;
    _capture = capture;
    _agents = agents;
    _demo = demo;
	}

	internal void AttachCollaborators(DisplayCoordinator display, RedrawRequest redraw, BackgroundServicesCoordinator backgroundServices)
	{
		_display = display;
		_redraw = redraw;
		_backgroundServices = backgroundServices;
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
			_display.InvalidateIsland();
			return;
		}
		if (hit.Kind == IslandHit.ProxyScroll)
		{
      _proxy.ScrollNodes(window, y);
			_display.InvalidateIsland();
			return;
		}
		float sliderValue = window.Renderer.GetSliderValue(hit.Kind, x, y, hit.Index);
		if (sliderValue < 0f)
		{
			return;
		}
		if (hit.Kind == IslandHit.AppVolumeSlider)
		{
			_audio.SetAppVolume(hit.Index, sliderValue);
			return;
		}
		if (hit.Kind == IslandHit.MusicVolume)
		{
			_audio.QueueVolumeChange(sliderValue, true);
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
			_backgroundServices.SetBrightnessDragWindow(window);
			_displayBrightnessController.SetTargetMonitor(Win32NativeApi.GetMonitorDeviceName(window.Monitor));
			_displayBrightnessController.QueueBrightnessChange((int)MathF.Round(sliderValue * 100f));
		}
		else
		{
			_audio.QueueVolumeChange(sliderValue, true);
		}
		_display.InvalidateIsland();
	}

	internal void ScheduleSettledRedraw()
	{
		_media.NoteMusicVolumeActivity();
		foreach (IslandWindow item in _islandWindows)
		{
			if (item.PanelController.Mode is IslandMode.Expanded or IslandMode.Hud)
				item.NeedsRedraw = true;
		}
		_display.RedrawPrimaryIsland();
	}

	internal void HandleNoticeScrollbarClick(IslandWindow window, float y)
	{
		_notifications.HandleScrollbarClick(window, y);
	}

	internal void HandleIslandMouseWheel(IslandWindow window, int delta)
	{
		if (_settingsStore.Current.ReverseIslandScroll)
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
			float level = Math.Clamp(volume.Level, 0f, 1f);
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
		_display.InvalidateIsland();
	}

	internal void HandleIslandWheelScroll(IslandWindow window, int delta)
	{
		if (window.PanelController.Mode == IslandMode.Expanded)
		{
			if (_settingsStore.Current.ReverseIslandScroll)
			{
				delta = -delta;
			}
      if (window.PanelController.CurrentPanel == CardPanel.Proxy && _proxy.HandleWheel(window, delta))
			{
				_redraw.Request();
				return;
			}
			if (!_notifications.ScrollGroup(window, delta) && ScrollShelfOrClipboard(window, (float)delta / 120f))
			{
				_redraw.Request();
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
			_display.ForEachCardPanel(cardPanel => cardPanel.SetTilesEnabled(_backgroundServices.HasTiles));
			_islandWindows[0].PanelController.SelectPanel((CardPanel)selectedPanelIndex);
      if (_demo.Mode is "camera" or "call")
			{
        _audio.SetCallPreview(true);
			}
      if (_demo.Mode != "timer")
			{
				_islandWindows[0].SetOpenWithGracePeriod(true, _uptimeStopwatch.Elapsed.TotalSeconds, "the demo");
			}
			_redraw.Request();
		}
	}
}
