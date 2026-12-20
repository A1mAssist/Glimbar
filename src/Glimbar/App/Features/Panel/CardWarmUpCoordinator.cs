using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Glimbar.App.Features.Diagnostics;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Loop;
using Glimbar.App.Features.Media;
using Glimbar.App.Features.Wallpaper;
using Glimbar.App.Features.Widgets;
using Glimbar.App.Runtime;
using Glimbar.Core.Widgets;
using Glimbar.Core.Activities;
using Glimbar.Platform;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Rendering;
using Glimbar.Platform.Windows;
using SkiaSharp;
using Glimbar.Core.Widgets.Data;
using Glimbar.Services.Integrations;

namespace Glimbar.App.Features.Panel;

internal sealed class CardWarmUpCoordinator : IDisposable
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly bool _isLowEndHardware;
	private readonly WallpaperCoordinator _wallpaper;
	private readonly HudCoordinator _hud;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly MemoryCoordinator _memory;
	private readonly WidgetCoordinator _widgets;
	private readonly IslandMetrics _islandMetrics;
	private readonly MediaCoordinator _media;
	private readonly bool _traceRenderLoop;
	private PanelSnapshotCoordinator _panelSnapshot = null!;
	private FrameLoopCoordinator _frameLoop = null!;

	private readonly Dictionary<IslandWindow, CardWarmUpSession> _sessions = new Dictionary<IslandWindow, CardWarmUpSession>();
	private bool _complete;
	private bool _started;
	private volatile bool _windowReady;
	private double _nextCheckAt = double.PositiveInfinity;

	internal CardWarmUpCoordinator(
		RuntimeSettingsStore settingsStore,
		bool isLowEndHardware,
		WallpaperCoordinator wallpaper,
		HudCoordinator hud,
		IReadOnlyList<IslandWindow> islandWindows,
		MemoryCoordinator memory,
		WidgetCoordinator widgets,
		IslandMetrics islandMetrics,
		MediaCoordinator media,
		bool traceRenderLoop)
	{
		_settingsStore = settingsStore;
		_isLowEndHardware = isLowEndHardware;
		_wallpaper = wallpaper;
		_hud = hud;
		_islandWindows = islandWindows;
		_memory = memory;
		_widgets = widgets;
		_islandMetrics = islandMetrics;
		_media = media;
		_traceRenderLoop = traceRenderLoop;
	}

	internal void AttachCollaborators(PanelSnapshotCoordinator panelSnapshot, FrameLoopCoordinator frameLoop)
	{
		_panelSnapshot = panelSnapshot;
		_frameLoop = frameLoop;
	}

	internal bool Started => _started;

	internal bool WindowReady
	{
		get => _windowReady;
		set => _windowReady = value;
	}

	internal bool IsActive(double nowSeconds) => !_complete && nowSeconds < 180;

	internal void WarmUpCardPanels(double nowSeconds, bool anyWindowDirty, bool anyWindowBusy)
	{
		if (_complete)
		{
			CompleteCardWarmUp(nowSeconds, anyWindowDirty, anyWindowBusy);
			return;
		}
		if (!IsActive(nowSeconds))
		{
			ReleaseWarmUpSessions();
			_complete = true;
			AppLogger.Log("Warm-up: given up; tabs not drawn ahead are drawn when first opened");
			return;
		}
		if (nowSeconds < (_isLowEndHardware ? 10 : 4) || _wallpaper.IsRevealBlocked(nowSeconds)
			|| anyWindowDirty || anyWindowBusy || _hud.VisibleUntil > nowSeconds
			|| _islandWindows.Any(window => window.CurrentOcclusion == Occlusion.Fullscreen)) return;

		if (!_started)
		{
			_started = true;
			if (_traceRenderLoop) AppLogger.Log("Memory: swept before the warm-up");
			_memory.CollectBeforeWarmUp(nowSeconds);
			return;
		}
		foreach (var removed in _sessions.Keys.Where(window => !_islandWindows.Contains(window)).ToList())
		{
			_sessions[removed].Dispose();
			_sessions.Remove(removed);
		}

		// One panel per idle frame keeps warm-up from delaying user input on other monitors.
		foreach (var window in _islandWindows)
		{
			if (window.CompositionRenderer.IsDeviceLost() || window.IsHidden || window.IsFullscreenOrGame
				|| window.PanelController.IsAnimating || window.PanelController.Mode == IslandMode.Expanded) continue;
			if (!_sessions.TryGetValue(window, out var session)
				|| session.DeviceGeneration != window.CompositionRenderer.DeviceGeneration)
			{
				session?.Dispose();
				session = CreateCardWarmUpSession(window);
				_sessions[window] = session;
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

		_complete = _islandWindows.Count > 0 && _islandWindows.All(window =>
			!window.CompositionRenderer.IsDeviceLost() && _sessions.TryGetValue(window, out var session)
			&& session.Steps.Count == 0 && session.DeviceGeneration == window.CompositionRenderer.DeviceGeneration);
		if (!_complete) return;
		ReleaseWarmUpSessions();
		AppLogger.Log("Warm-up: every tab drawn once ahead of the first hover");
		_memory.TrimWorkingSet();
		_nextCheckAt = nowSeconds + 1;
	}

	private void ReleaseWarmUpSessions()
	{
		foreach (var session in _sessions.Values) session.Dispose();
		_sessions.Clear();
	}

	private void CompleteCardWarmUp(double nowSeconds, bool anyWindowDirty, bool anyWindowBusy)
	{
		if (nowSeconds < _nextCheckAt) return;
		bool busy = anyWindowDirty || anyWindowBusy || _islandWindows.Any(window =>
			window.PanelController.IsAnimating || window.PanelController.Mode == IslandMode.Expanded);
		if (busy && nowSeconds < _nextCheckAt + 5) return;
		_nextCheckAt = double.PositiveInfinity;
		if (busy) return;
		_memory.TrimWorkingSet();
		if (_traceRenderLoop) AppLogger.Log("Memory: handed back at startup, the start has settled");
	}

	internal void WarmUpSingleCardPanel(double nowSeconds, IslandWindow? window)
	{
		if (!_windowReady || !_complete || window == null)
		{
			return;
		}
		_windowReady = false;
		if (window.CompositionRenderer.IsDeviceLost() || window.IsHidden || window.IsFullscreenOrGame || window.PanelController.Mode == IslandMode.Expanded)
		{
			return;
		}
		CardPanel cardPanel = (window.PanelController.IsPanelAvailable(window.PanelController.CurrentPanel) ? window.PanelController.CurrentPanel : CardPanel.Media);
		long timestamp = Stopwatch.GetTimestamp();
		using var warmUp = new CardWarmUpSession(window.CompositionRenderer.DeviceGeneration,
			window.Renderer.CreateWarmUpRenderer(), new Queue<WarmUpStep>([new WarmUpStep(cardPanel, false)]));
		ExecuteWarmUpStep(window, warmUp, nowSeconds);
		if (_traceRenderLoop)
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
		// A second pass lands on the real renderer's warmed media caches instead of rebuilding them on first hover.
		if (available.Contains(CardPanel.Media)) steps.Enqueue(new WarmUpStep(CardPanel.Media, false));
		return steps;
	}

	private CardWarmUpSession CreateCardWarmUpSession(IslandWindow window)
	{
		var steps = PlanCardWarmUp(CardPanelController.TabOrder.Where(window.PanelController.IsPanelAvailable));
		AppSettings settings = _settingsStore.Current;
		if (_widgets.GetEnabledWidgetTiles(settings).Contains(WidgetTiles.Photos))
		{
			_widgets.LoadPhotoIfDue();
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
			var content = _panelSnapshot.Build(nowSeconds);
			if (step.WithSampleData) content = PopulateDemoPanelContent(content, now);
			var hud = _frameLoop.BuildHudContent();
			var media = _media.Session.Snapshot;
			SKImage? artwork = _media.Artwork;
			bool warmLiveMedia = step.Panel == CardPanel.Media && media.HasSession && artwork is not null
				&& window.PanelController.PrimaryActivity == IslandActivity.Media
				&& window.PanelController.CompanionActivity == IslandActivity.None;
			var renderer = warmLiveMedia ? window.Renderer : session.Renderer;
			using var frame = window.AcquireBackdropFrame();
			SKPoint? previousPointer = renderer.Pointer;
			double openingAt = warmLiveMedia ? nowSeconds : nowSeconds + 0.05;
			try
			{
				renderer.IslandBackdrop = frame.Backdrop;
				renderer.WindowOrigin = window.Renderer.WindowOrigin;
				window.CompositionRenderer.RenderOffscreen(canvas =>
				{
					renderer.Pointer = null;
					renderer.DrawFrame(canvas, window.Scale, window.StageWidth, open, media, artwork, hud, content, now, nowSeconds);
					if (!warmLiveMedia)
						renderer.Pointer = new SKPoint(window.StageWidth / 2f, 70f);
					renderer.DrawFrame(canvas, window.Scale, window.StageWidth, opening, media, artwork, hud, content, now, openingAt);
				});
			}
			finally
			{
				renderer.IslandBackdrop = null;
				renderer.Pointer = previousPointer;
				if (warmLiveMedia)
					window.NeedsRedraw = true;
			}
			if (_traceRenderLoop)
			{
				AppLogger.Log($"Warm-up: {step.Panel}{(step.WithSampleData ? " (sample data)" : "")} in {Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds:0} ms");
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Warm-up: " + exception.Message);
			session.Steps.Clear();
			session.Dispose();
			if (window.CompositionRenderer.IsDeviceLost()) _sessions.Remove(window);
		}
	}

	private CardPanelController CreateWarmUpPanel(CardPanelController source, CardPanel panel, bool animate)
	{
		var copy = new CardPanelController(_islandMetrics);
		copy.SetNotchShape(source.IsNotchShape);
		copy.SetCornerRoundness(source.CornerRoundness);
		copy.SetTopGap(source.TopGap);
		copy.SetSidePlacement(source.IsSidePlacement);
		copy.ReduceMotion = source.ReduceMotion;
		copy.AgentsEnabled = source.AgentsEnabled;
		copy.ProxyEnabled = source.ProxyEnabled;
		copy.SetTilesEnabled(source.TilesEnabled);
		copy.SetMediaSessionAvailable(source.HasMediaSession);
		copy.SetMediaPlaying(source.IsMediaPlaying);
		copy.SetCompactMediaTitleWidth(source.CompactMediaTitleWidth);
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

	public void Dispose()
	{
		ReleaseWarmUpSessions();
		_complete = true;
	}
}
