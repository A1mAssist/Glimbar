using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Glimbar.Windowing;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets.Data;
using Glimbar.Scene;
using Glimbar.Rendering;
using Glimbar.Platform.Windows;
using Glimbar.Platform.Graphics;
using Glimbar.Core.UiSupport;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private static float ComputeOverlayStripWidth(AppSettings settings, IslandWindow window)
	{
		bool showPeriod = !TimeFormatSetting.Uses24HourClock(TimeFormatSetting.TimeFormatMode, CultureInfo.CurrentCulture);
		float width = OverlayStripMetrics.MeasureWidth(settings.OverlayItems, false, false, showPeriod, settings.OverlayBars);
		return window.AvailableStageWidth > 0 ? Math.Min(window.AvailableStageWidth, width) : width;
	}

	private void CreateIslandWindows()
	{
		var monitors = Win32NativeApi.EnumerateMonitors();
		if (monitors.Count == 0) throw new InvalidOperationException("No monitors found.");

		int primary = Win32NativeApi.FindMonitorIndex(monitors, _settings.Monitor);
		AddIslandWindow(monitors[primary], true);
		if (_settings.AllMonitors)
		{
			for (int index = 0; index < monitors.Count; index++)
				if (index != primary) AddIslandWindow(monitors[index], false);
		}
		_islandScreenFacts.Capture(CollectScreenFacts());
	}

	private void AddIslandWindow(MonitorInfo monitor, bool primary)
	{
		IslandWindow window = new IslandWindow(_islandMetrics, monitor, primary);
		try
		{
			InitializeIslandWindow(window);
		}
		catch
		{
			try
			{
				window.Dispose();
			}
			catch (Exception exception)
			{
				AppLogger.Log("Half-built island: " + exception.Message);
			}
			throw;
		}
		window.SetScreenshotSessionActive(_screenshotSessionActive);
		_islandWindows.Add(window);
		window.SetExcludedFromCapture(_captureExclusionEnabled);
	}

	private void InitializeIslandWindow(IslandWindow window)
	{
		window.Initialize(_settings);
		window.EnsurePetSession(IdleFaceCatalog.ParsePetKind(_settings.IdlePet));
		window.ForegroundWatcher.ForegroundChanged += () =>
		{
			if (window.IsPrimary)
			{
				RefreshScreenshotSession(force: true);
			}
			if (_settings.DesktopWidgets.Count != 0) RequestWidgetVisibilityCheck();
			else if (_primaryTaskbarOverlay != null) RedrawPrimaryIsland();
		};
		window.ForegroundWatcher.OcclusionChanged += _ =>
		{
			if (_settings.DesktopWidgets.Count != 0) RequestWidgetVisibilityCheck();
		};
		window.HitClicked += HandleIslandClick;
		window.HitDragged += HandlePointerDrag;
		window.CompactActivityDismissed += (target, activity) =>
		{
			if (target.PanelController.DismissActivity(activity))
			{
				target.NeedsRedraw = true;
				_redraw.Request();
			}
		};
		window.MouseWheel += HandleIslandMouseWheel;
		window.NoticeSwiped += (_, direction) => SelectNotice(direction);
		window.CanSwipeNotice = direction => _visibleHudNotices.CanMoveSelection(direction);
		window.HorizontalMouseWheel += HandleIslandWheelScroll;
		window.ShelfItemDragStarted += (_, visibleIndex) =>
		{
			int index = MapShelfIndex(visibleIndex);
			if (index >= 0)
				ShelfService.StartDrag(_shelfSelection.VisiblePaths(GetShelfPaths(), _shelfService.Items[index].Path));
		};
		window.CaptureCardDragStarted += (sourceWindow, index) =>
		{
			if (sourceWindow.PanelController.ActiveCaptureKind is not { } kind) return;
			var captures = _captureLibraryWatcher.GetCaptures(kind);
			if ((uint)index < (uint)captures.Count)
				ShelfService.StartDrag([captures[index].Path]);
		};
		window.WidgetDragStarted += PlaceDesktopWidget;
		window.RightClicked += target =>
		{
			if (!TrySelectCaptureCard(target) && !HandleControlsPanelHit(target))
				HandleShelfItemClick(target);
		};
		window.CanLongPress = IsControlListHit;
		window.HitLongPressed += (_, hit) => OpenControlList(MapIslandHitToControlListKind(hit.Kind));
		window.ControlListDragged += SmoothScrollControlList;

		var theme = ThemePalette.Resolve(ResolveEffectiveSurface(_settings), _settings.Accent, _settings.AccentCustom);
		ApplyRendererPreferences(window.Renderer, _settings, theme);
		window.SetAcrylicEnabled(window.Renderer.Theme.Acrylic);
		window.Renderer.ShareSheetAvailable = _shareSheetService.IsAvailable;
		window.HoverDelay = global::Glimbar.Core.Media.Lyrics.HoverDelays.FromMilliseconds(_settings.HoverDelayMs);
		ApplyAccessibilitySettings(window);
		ApplyPanelGeometry(window.PanelController, _settings);
		ApplyPanelAvailability(window.PanelController, _settings, DemoMode == "agents", DemoMode == "proxy");
		InitializePanelState(window.PanelController);
	}

	private void InitializePanelState(CardPanelController controller)
	{
		controller.LastPanel = _lastCardPanel = (Enum.TryParse<CardPanel>(_settings.LastPanel, out var result) ? result : CardPanel.Media);
		var media = _mediaSession.Snapshot;
		controller.SetMediaSessionAvailable(media.HasSession);
		controller.SetMediaPlaying(media.HasSession && media.IsPlaying);
		controller.SetFocusTimerActive(_focusTimer.IsActive());
		controller.UpdateWidgetColumnCount(_remindersExpanded ? 2 : global::Glimbar.Core.Widgets.Data.WidgetArrangementBuilder.GetColumnCountForList(GetEnabledWidgetTiles(_settings)));
		controller.SetTickerStripVisible(global::Glimbar.Core.Widgets.Data.PriceAlert.Parse(_settings.TickerSymbols).Symbols.Length > 0);
	}

	private void RebuildIslandLayout(bool fullRebuild = true)
	{
		if (fullRebuild)
		{
			TickTaskbarGuard();
			RequestGraphicsAdapterRecheck();
			_hoverRepeatGate.ArmRepeat(_uptimeStopwatch.Elapsed.TotalSeconds);
			ScreenCaptureService.ResetCaptureBackends();
			_taskbarGuard.NotifyDisplayChanged();
		}
		RestoreDesktopWidgets();
		try
		{
			_displayBrightnessController.ScanMonitors(true);
			List<MonitorInfo> list = Win32NativeApi.EnumerateMonitors();
			if (list.Count == 0)
			{
				return;
			}
			int monitorIndex = Win32NativeApi.FindMonitorIndex(list, _settings.Monitor);
			NativeRect monitorBounds = list[monitorIndex].Bounds;
			if (fullRebuild)
			{
				AppLogger.Log($"Display changed: the island's screen is {monitorBounds.Right - monitorBounds.Left}x{monitorBounds.Bottom - monitorBounds.Top} at ({monitorBounds.Left},{monitorBounds.Top}), {list.Count} screen(s)");
			}
			IslandWindow.Reposition(list[monitorIndex], _settings);
			_displayBrightnessController.SetTargetMonitor(Win32NativeApi.GetMonitorDeviceName(IslandWindow.Monitor));
			List<ScreenFacts> screenFacts = CollectScreenFacts();
			if (!fullRebuild || !_islandScreenFacts.IsUnchanged(screenFacts) || !PinAppsToTaskbar(list, monitorIndex))
			{
				_islandScreenFacts.Invalidate();
				foreach (IslandWindow item in _islandWindows.Skip(1))
				{
					item.Dispose();
				}
				_islandWindows.RemoveRange(1, _islandWindows.Count - 1);
				bool allWindowsAdded = true;
				if (_settings.AllMonitors)
				{
					for (int otherIndex = 0; otherIndex < list.Count; otherIndex++)
					{
						if (otherIndex != monitorIndex)
						{
							allWindowsAdded &= TryAddIslandWindow(list[otherIndex]);
						}
					}
				}
				if (!allWindowsAdded)
				{
					RecordDisplayRebuildFailure((Exception?)null);
					return;
				}
				_islandScreenFacts.Capture(screenFacts);
			}
			_displayRebuildFailures = 0;
			_displayRetryDelay = 0.0;
		}
		catch (Exception exception)
		{
			RecordDisplayRebuildFailure(exception);
		}
		finally
		{
			_nextWidgetVisibilityCheckAt = 0;
			_redraw.Request();
		}
	}

	private bool PinAppsToTaskbar(IReadOnlyList<MonitorInfo> paths, int index)
	{
		List<IslandWindow> list = _islandWindows.Skip(1).ToList();
		ILookup<string, MonitorInfo>? secondaryMonitors = (_settings.AllMonitors ? paths.Where((MonitorInfo _, int monitorIndex) => monitorIndex != index).ToLookup((MonitorInfo monitor) => Win32NativeApi.GetMonitorDeviceName(in monitor)) : null);
		if (list.Count != (secondaryMonitors?.Sum((IGrouping<string, MonitorInfo> source) => source.Count()) ?? 0))
		{
			return false;
		}
		if (secondaryMonitors == null)
		{
			return true;
		}
		if (!list.All((IslandWindow islandWindow) => secondaryMonitors[Win32NativeApi.GetMonitorDeviceName(islandWindow.Monitor)].Count() == 1))
		{
			return false;
		}
		foreach (IslandWindow item in list)
		{
			item.Reposition(secondaryMonitors[Win32NativeApi.GetMonitorDeviceName(item.Monitor)].Single(), _settings);
		}
		return true;
	}

	private void CheckPrimaryMonitorBounds()
	{
		try
		{
			List<MonitorInfo> list = Win32NativeApi.EnumerateMonitors();
			if (list.Count != 0)
			{
				if (_primaryTaskbarOverlay != null)
				{
					TickTaskbarGuard();
				}
				NativeRect newBounds = list[Win32NativeApi.FindMonitorIndex(list, _settings.Monitor)].Bounds;
				NativeRect currentBounds = IslandWindow.Monitor.Bounds;
				if (newBounds.Left != currentBounds.Left || newBounds.Top != currentBounds.Top || newBounds.Right != currentBounds.Right || newBounds.Bottom != currentBounds.Bottom)
				{
					AppLogger.Log($"Screen size changed after the display change ({currentBounds.Right - currentBounds.Left}x{currentBounds.Bottom - currentBounds.Top} to {newBounds.Right - newBounds.Left}x{newBounds.Bottom - newBounds.Top}): placing the island again");
					RebuildIslandLayout(true);
				}
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Screen size recheck: " + exception.Message);
		}
	}

	private void RecordDisplayRebuildFailure(Exception? exception)
	{
		_displayRebuildFailures++;
		_displayRetryDelay = ((_displayRetryDelay <= 0.0) ? 1.0 : Math.Min(30.0, _displayRetryDelay * 2.0));
		_displayRebuildAt = _uptimeStopwatch.Elapsed.TotalSeconds + _displayRetryDelay;
		_displayRebuildPending = true;
		if (_displayRebuildFailures == 1 || _displayRebuildFailures % 10 == 0)
		{
			AppLogger.Log($"Display rebuild failed ({_displayRebuildFailures} in a row), trying again in {_displayRetryDelay:0} s" + ((exception == null) ? "" : (": " + exception)));
		}
	}

	private bool TryAddIslandWindow(MonitorInfo monitor)
	{
		try
		{
			AddIslandWindow(monitor, false);
			return true;
		}
		catch (Exception exception)
		{
			int failureCount = _displayRebuildFailures + 1;
			if (RepeatedEventLog.ShouldWrite(failureCount))
			{
				AppLogger.Log($"Island for a monitor could not be built (rebuild {failureCount}): " + ((failureCount == 1) ? exception.ToString() : exception.Message));
			}
			return false;
		}
	}

	private void ForEachCardPanel(Action<CardPanelController> action)
	{
		foreach (IslandWindow item in _islandWindows)
		{
			action(item.PanelController);
		}
	}

	private void InvalidateIsland()
	{
		_redraw.Request();
		RedrawPrimaryIsland();
	}

	private void RedrawPrimaryIsland()
	{
		if (_islandWindows.Count > 0)
		{
			IslandWindow.Overlay.PostWakeMessage();
		}
	}
}
