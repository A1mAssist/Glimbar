using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Glimbar.Core.Widgets;
using Glimbar.Platform;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Rendering;
using Glimbar.Platform.Windows;
using SkiaSharp;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private bool IsCardWarmUpActive(double nowSeconds) => !_cardWarmUpComplete && nowSeconds < 180;

	private void WarmUpCardPanels(double nowSeconds, bool anyWindowDirty, bool anyWindowBusy)
	{
		if (_cardWarmUpComplete)
		{
			CompleteCardWarmUp(nowSeconds, anyWindowDirty, anyWindowBusy);
			return;
		}
		if (!IsCardWarmUpActive(nowSeconds))
		{
			ReleaseWarmUpSessions();
			_cardWarmUpComplete = true;
			AppLogger.Log("Warm-up: given up; tabs not drawn ahead are drawn when first opened");
			return;
		}
		if (nowSeconds < (IsLowEndHardware ? 10 : 4) || _wallpaper.IsRevealBlocked(nowSeconds)
			|| anyWindowDirty || anyWindowBusy || _hudVisibleUntil > nowSeconds
			|| _islandWindows.Any(window => window.CurrentOcclusion == Occlusion.Fullscreen)) return;

		if (!_cardWarmUpStarted)
		{
			_cardWarmUpStarted = true;
			if (TraceRenderLoop) AppLogger.Log("Memory: swept before the warm-up");
			_memory.CollectGarbageNow(nowSeconds);
			return;
		}
		foreach (var removed in _cardWarmUpSessions.Keys.Where(window => !_islandWindows.Contains(window)).ToList())
		{
			_cardWarmUpSessions[removed].Dispose();
			_cardWarmUpSessions.Remove(removed);
		}

		// One panel per idle frame keeps warm-up from delaying user input on other monitors.
		foreach (var window in _islandWindows)
		{
			if (window.CompositionRenderer.IsDeviceLost() || window.IsHidden || window.IsFullscreenOrGame
				|| window.PanelController.IsAnimating || window.PanelController.Mode == IslandMode.Expanded) continue;
			if (!_cardWarmUpSessions.TryGetValue(window, out var session)
				|| session.DeviceGeneration != window.CompositionRenderer.DeviceGeneration)
			{
				session?.Dispose();
				session = CreateCardWarmUpSession(window);
				_cardWarmUpSessions[window] = session;
			}
			if (session.Steps.Count == 0)
			{
				session.Dispose();
				continue;
			}
			ExecuteWarmUpStep(window, session, nowSeconds);
			if (session.Steps.Count == 0) session.Dispose();
			return;
		}

		_cardWarmUpComplete = _islandWindows.Count > 0 && _islandWindows.All(window =>
			!window.CompositionRenderer.IsDeviceLost() && _cardWarmUpSessions.TryGetValue(window, out var session)
			&& session.Steps.Count == 0 && session.DeviceGeneration == window.CompositionRenderer.DeviceGeneration);
		if (!_cardWarmUpComplete) return;
		ReleaseWarmUpSessions();
		AppLogger.Log("Warm-up: every tab drawn once ahead of the first hover");
		_memory.TrimWorkingSet();
		_nextCardWarmUpCheckAt = nowSeconds + 1;
	}

	private void ReleaseWarmUpSessions()
	{
		foreach (var session in _cardWarmUpSessions.Values) session.Dispose();
		_cardWarmUpSessions.Clear();
	}

	private void CompleteCardWarmUp(double nowSeconds, bool anyWindowDirty, bool anyWindowBusy)
	{
		if (nowSeconds < _nextCardWarmUpCheckAt) return;
		bool busy = anyWindowDirty || anyWindowBusy || _islandWindows.Any(window =>
			window.PanelController.IsAnimating || window.PanelController.Mode == IslandMode.Expanded);
		if (busy && nowSeconds < _nextCardWarmUpCheckAt + 5) return;
		_nextCardWarmUpCheckAt = double.PositiveInfinity;
		if (busy) return;
		_memory.TrimWorkingSet();
		if (TraceRenderLoop) AppLogger.Log("Memory: handed back at startup, the start has settled");
	}

	private void WarmUpSingleCardPanel(double nowSeconds, IslandWindow? window)
	{
		if (!_memory.CardWarmUpWindowReady || !_cardWarmUpComplete || window == null)
		{
			return;
		}
		_memory.CardWarmUpWindowReady = false;
		if (window.CompositionRenderer.IsDeviceLost() || window.IsHidden || window.IsFullscreenOrGame || window.PanelController.Mode == IslandMode.Expanded)
		{
			return;
		}
		CardPanel cardPanel = (window.PanelController.IsPanelAvailable(window.PanelController.CurrentPanel) ? window.PanelController.CurrentPanel : CardPanel.Media);
		long timestamp = Stopwatch.GetTimestamp();
		using var warmUp = new CardWarmUpSession(window.CompositionRenderer.DeviceGeneration,
			window.Renderer.CreateWarmUpRenderer(), new Queue<WarmUpStep>([new WarmUpStep(cardPanel, false)]));
		ExecuteWarmUpStep(window, warmUp, nowSeconds);
		if (TraceRenderLoop)
		{
			AppLogger.Log($"Warm-up again on approach: {cardPanel} in {Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds:0} ms");
		}
	}

	internal static Queue<WarmUpStep> PlanCardWarmUp(IEnumerable<CardPanel> panels)
	{
		var available = panels.ToList();
		var priority = available.Where(panel => panel is CardPanel.Media or CardPanel.Widgets).Order().ToArray();
		var steps = new Queue<WarmUpStep>(priority.Concat(available.Except(priority)).Select(panel => new WarmUpStep(panel, false)));
		if (available.Contains(CardPanel.Widgets)) steps.Enqueue(new WarmUpStep(CardPanel.Widgets, true));
		return steps;
	}

	private CardWarmUpSession CreateCardWarmUpSession(IslandWindow window)
	{
		var steps = PlanCardWarmUp(CardPanelController.TabOrder.Where(window.PanelController.IsPanelAvailable));
		if (GetEnabledWidgetTiles(_settings).Contains(WidgetTiles.Photos))
		{
			PhotoFolderLoader.LoadNextPhotoIfDue(true, _settings.PhotosFolder);
		}
		return new CardWarmUpSession(window.CompositionRenderer.DeviceGeneration, window.Renderer.CreateWarmUpRenderer(), steps);
	}

	private void ExecuteWarmUpStep(IslandWindow window, CardWarmUpSession session, double nowSeconds)
	{
		var step = session.Steps.Dequeue();
		long timestamp = Stopwatch.GetTimestamp();
		try
		{
			var open = CreateWarmUpPanel(window.PanelController, step.Panel, animate: false);
			var opening = CreateWarmUpPanel(window.PanelController, step.Panel, animate: true);
			var now = DateTimeOffset.Now;
			var content = BuildPanelContent(nowSeconds);
			if (step.WithSampleData) content = PopulateDemoPanelContent(content, now);
			var hud = new HudContent(_hudKind, _audioOutputService.VolumeSnapshot, _powerStatusMonitor.Snapshot,
				_displayBrightnessController.Snapshot, _connectedBluetoothDevice, CurrentHudNotification, _hudMessage, _screenColour);
			var media = _mediaSession.Snapshot;
			var renderer = session.Renderer;
			using var frame = window.AcquireBackdropFrame();
			try
			{
				renderer.IslandBackdrop = frame.Backdrop;
				renderer.WindowOrigin = window.Renderer.WindowOrigin;
				window.CompositionRenderer.RenderOffscreen(canvas =>
				{
					renderer.Pointer = null;
					renderer.DrawFrame(canvas, window.Scale, window.StageWidth, open, media, _mediaArtwork, hud, content, now, nowSeconds);
					renderer.Pointer = new SKPoint(window.StageWidth / 2f, 70f);
					renderer.DrawFrame(canvas, window.Scale, window.StageWidth, opening, media, _mediaArtwork, hud, content, now, nowSeconds + 0.05);
				});
			}
			finally
			{
				renderer.IslandBackdrop = null;
			}
			if (TraceRenderLoop)
			{
				AppLogger.Log($"Warm-up: {step.Panel}{(step.WithSampleData ? " (sample data)" : "")} in {Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds:0} ms");
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Warm-up: " + exception.Message);
			session.Steps.Clear();
			session.Dispose();
			if (window.CompositionRenderer.IsDeviceLost()) _cardWarmUpSessions.Remove(window);
		}
	}

	private CardPanelController CreateWarmUpPanel(CardPanelController source, CardPanel panel, bool animate)
	{
		var copy = new CardPanelController(_islandMetrics);
		copy.SetNotchShape(source.IsNotchShape);
		copy.SetCornerRoundness(source.CornerRoundness);
		copy.SetTopGap(source.TopGap);
		copy.ReduceMotion = source.ReduceMotion;
		copy.AgentsEnabled = source.AgentsEnabled;
		copy.ProxyEnabled = source.ProxyEnabled;
		copy.SetTilesEnabled(source.TilesEnabled);
		copy.SetMediaSessionAvailable(source.HasMediaSession);
		copy.SetMediaPlaying(source.IsMediaPlaying);
		copy.SetTickerStripVisible(source.ShowTickerStrip);
		copy.UpdateWidgetColumnCount(source.WidgetColumnCount);
		copy.SetShelfRowCount(source.ShelfRowCount);
		copy.SelectPanel(panel);
		copy.SetOpenRequested(true);
		if (animate)
		{
			for (int frame = 0; frame < 90 && copy.Expansion < 0.55f; frame++) copy.AdvanceAnimations(1f / 60f);
		}
		else
		{
			copy.SnapToTargets();
		}
		return copy;
	}

	private static PanelContent PopulateDemoPanelContent(PanelContent content, DateTimeOffset now)
	{
		PanelContent result = content;
		result.Weather = new WeatherSnapshot("Warm-up", 18.0, 21.0, 12.0, WeatherIcon.PartlyCloudy, false, now, false, "");
		result.Stats = new StatsSnapshot(34f, 12f, 56f, 120000.0, 20000.0, 8.9, 16.0, 62f, 54f);
		result.Events = [new CalendarEvent("Warm-up", now.AddMinutes(30.0), now.AddMinutes(60.0), false, "")];
		return result;
	}
}
