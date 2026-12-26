using System;
using System.Collections.Generic;
using System.Diagnostics;
using Glimbar.App.Features.AltTab;
using Glimbar.App.Features.Diagnostics;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Media;
using Glimbar.App.Runtime;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Security;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Graphics;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using Glimbar.Taskbar;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Taskbar;

internal sealed class TaskbarPreviewCoordinator
{
	private readonly RuntimeSettingsStore _settingsStore;
  private readonly TaskbarOverlayCoordinator _taskbarOverlays;
  private readonly TaskbarSceneCoordinator _taskbarScenes;
  private readonly TaskbarLayoutCoordinator _taskbarLayout;
  private readonly TaskbarMenuCoordinator _taskbarMenu;
  private readonly TaskbarInputCoordinator _taskbarInput;
  private readonly AltTabRingCoordinator _altTabRing;
  private readonly HudCoordinator _hud;
  private readonly MediaCoordinator _media;
  private readonly PerformanceDiagnosticsCoordinator _performance;
	private readonly Stopwatch _uptimeStopwatch;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly Action<Action> _postToMainThread;
	private DisplayCoordinator _display = null!;

	private readonly HysteresisLabel _hoverLabel = new();
	private readonly LegacyPeekRecovery _legacyPeek = new();
	private readonly PreviewWindowList _previewWindows = new(static (handle, title, active) =>
		new PreviewWindow(handle, title, active, TaskbarActivator.IsMinimized(handle)));
	private ForegroundWindowWatcher? _previewWatcher;
	private TaskbarPreviewController? _taskbarPreviewController;
	private TaskbarThumbnailCache? _taskbarThumbnailCache;
	private PreviewTarget? _hoveredPreviewTarget;
	private PreviewTarget? _activePreviewTarget;
	private int _previewErrorCount;
	private double _previewRetryAt;

	internal TaskbarPreviewCoordinator(
		RuntimeSettingsStore settingsStore,
    TaskbarOverlayCoordinator taskbarOverlays,
    TaskbarSceneCoordinator taskbarScenes,
    TaskbarLayoutCoordinator taskbarLayout,
    TaskbarMenuCoordinator taskbarMenu,
    TaskbarInputCoordinator taskbarInput,
    AltTabRingCoordinator altTabRing,
    HudCoordinator hud,
    MediaCoordinator media,
    PerformanceDiagnosticsCoordinator performance,
		Stopwatch uptimeStopwatch,
		IReadOnlyList<IslandWindow> islandWindows,
		Action<Action> postToMainThread)
	{
		_settingsStore = settingsStore;
    _taskbarOverlays = taskbarOverlays;
    _taskbarScenes = taskbarScenes;
    _taskbarLayout = taskbarLayout;
    _taskbarMenu = taskbarMenu;
    _taskbarInput = taskbarInput;
    _altTabRing = altTabRing;
    _hud = hud;
    _media = media;
    _performance = performance;
		_uptimeStopwatch = uptimeStopwatch;
		_islandWindows = islandWindows;
		_postToMainThread = postToMainThread;
	}

	internal void AttachDisplay(DisplayCoordinator display) => _display = display;

	internal TaskbarPreviewController? Controller => _taskbarPreviewController;

	internal PreviewTarget? ActiveTarget => _activePreviewTarget;

	private bool CanAttemptTaskbarPreview() => !_altTabRing.TaskViewShowing && _settingsStore.Current.TaskbarPreviews && _taskbarOverlays.PrimaryOverlay != null
		&& _uptimeStopwatch.Elapsed.TotalSeconds >= _previewRetryAt;

	internal static string BuildPreviewKey(TaskbarOverlayController bar, string appKey)
	{
		return $"{bar.GetMonitorHandle():X}|{appKey}";
	}

	internal void TickTaskbarPreview(double nowSeconds, float frameDeltaSeconds, bool hasOpenFlyout, ref bool anyWindowDirty)
	{
		try
		{
			_legacyPeek.Maintain();
			if (!CanAttemptTaskbarPreview())
			{
				_hoverLabel.Reset();
				ClearTaskbarPreview(immediate: true);
				_taskbarPreviewController?.DisposeIfIdle(nowSeconds);
				if (_taskbarPreviewController?.IsOpenOrOnScreen() != true)
					DisposeThumbnailCache();
				return;
			}

			_taskbarThumbnailCache ??= new TaskbarThumbnailCache(_postToMainThread, () =>
			{
				_taskbarPreviewController?.InvalidatePictures();
				_display.InvalidateIsland();
			});
			_taskbarThumbnailCache.Update(nowSeconds, _taskbarPreviewController?.IsOpenOrOnScreen() ?? false,
				_display.HasVisibleFullscreenIsland() || _display.HasForegroundFullscreenContent());
			if (_taskbarPreviewController?.ResetIfRendererLost() == true)
			{
				ClearTaskbarPreview(immediate: true);
			}

			var hovered = GetHoveredPreviewTarget();
      if (hasOpenFlyout || _altTabRing.IsSelecting || _taskbarLayout.HasTaskbarDraggingPin())
			{
				_hoverLabel.Reset();
				hovered = null;
			}

      string? key = _taskbarMenu.IsOpen
				? _hoverLabel.ClearAndRestartDelay(nowSeconds)
				: _hoverLabel.UpdateHover(nowSeconds, hovered?.Key, _taskbarPreviewController?.IsPointerOverPreview() ?? false);
			_hoveredPreviewTarget = hovered;
			UpdateTaskbarPreviewTarget(hovered, key, nowSeconds);

			// A newly created preview and a closing one both need this frame's fade and idle pass.
			if (_taskbarPreviewController is { } preview)
			{
				if (_activePreviewTarget == null && preview.IsOpenOrOnScreen() && _taskbarOverlays.PrimaryOverlay is { } bar)
					SyncPreviewBackdrop(preview, bar);
				preview.ReduceMotion = _islandWindows[0].PanelController.ReduceMotion;
				preview.AdvanceFade(frameDeltaSeconds * AnimationSpeed.GetMultiplier(_settingsStore.Current.AnimationSpeed), nowSeconds);
				preview.DisposeIfIdle(nowSeconds);
			}
			if (hovered != null || key != null)
				anyWindowDirty = true;
			_previewErrorCount = 0;
		}
		catch (Exception exception)
		{
			HandleTaskbarPreviewError("pass", exception, nowSeconds);
		}
	}

	private void UpdateTaskbarPreviewTarget(PreviewTarget? hovered, string? key, double nowSeconds)
	{
		if (key != null)
		{
			// Hysteresis can keep the previous key while the pointer moves between slots.
			if (key == hovered?.Key)
				_activePreviewTarget = hovered;
			if (_activePreviewTarget is { } active && active.Key == key && TryShowPreview(active, nowSeconds))
				return;

			_hoverLabel.Reset();
		}
		ClearTaskbarPreview(immediate: false);
	}

	internal bool IsTaskbarPreviewAnimating()
	{
		return _taskbarPreviewController?.IsFading() ?? false;
	}

	internal bool TickTaskbarPreviewController()
	{
		try
		{
			return _taskbarPreviewController?.Render(_uptimeStopwatch.Elapsed.TotalSeconds) ?? false;
		}
		catch (Exception exception)
		{
			HandleTaskbarPreviewError("frame", exception, _uptimeStopwatch.Elapsed.TotalSeconds);
			return false;
		}
	}

	private PreviewTarget? GetHoveredPreviewTarget()
	{
		PreviewTarget? Check(TaskbarOverlayController bar, out bool stop)
		{
			stop = false;
			int slotIndex = bar.GetHoveredSlotIndex();
			if (slotIndex < 0)
				return null;

			stop = true;
			var slot = bar.GetSlot(slotIndex);
      if (slot.Kind != TaskbarSlotKind.App || _taskbarScenes.GetScene(bar) is not { } scene || slot.Index >= scene.Apps.Count)
				return null;

			var app = scene.Apps[slot.Index];
			if (app.Windows.Count == 0)
				return null;
			if (_hoveredPreviewTarget is { } previous && previous.Bar == bar && previous.AppKey == app.AppKey)
				return previous;
			return new PreviewTarget(BuildPreviewKey(bar, app.AppKey), bar, app.AppKey);
		}

    if (_taskbarOverlays.PrimaryOverlay is { } primary)
		{
			PreviewTarget? target = Check(primary, out bool stop);
			if (stop)
				return target;
		}
    foreach (var bar in _taskbarOverlays.SecondaryOverlays)
		{
			PreviewTarget? target = Check(bar, out bool stop);
			if (stop)
				return target;
		}
		return null;
	}

	private bool IsTaskbarOverlay(TaskbarOverlayController bar)
	{
    if (ReferenceEquals(bar, _taskbarOverlays.PrimaryOverlay))
			return true;
    foreach (var overlay in _taskbarOverlays.SecondaryOverlays)
			if (ReferenceEquals(overlay, bar))
				return true;
		return false;
	}

	private bool TryShowPreview(PreviewTarget target, double nowSeconds)
	{
		var bar = target.Bar;
    if (bar.IsHidden() || !IsTaskbarOverlay(bar) || _taskbarScenes.GetScene(bar) is not { } scene)
			return false;

		int appIndex = IndexOfTaskbarApp(scene, target.AppKey);
		if (appIndex < 0 || scene.Apps[appIndex].Windows.Count == 0)
			return false;
		int slotIndex = bar.FindSlotForApp(appIndex);
		if (slotIndex < 0)
			return false;

		var app = scene.Apps[appIndex];
		var preview = _taskbarPreviewController ??= CreateTaskbarPreviewController();
		preview.ThumbnailCache = _taskbarThumbnailCache;
		preview.TaskbarWindow = bar.Window;
		preview.CardRenderer.SharedIconSizes = bar.TaskbarRenderer.IconSizes;
		SyncPreviewBackdrop(preview, bar);
		WatchPreviewWindows(_islandWindows[0].ForegroundWatcher);
		var windows = _previewWindows.Update(app, nowSeconds, bar.IsDraggingFiles() || TaskbarPreviewController.IsPrimaryButtonDown());
		var anchor = bar.GetPreviewAnchor(slotIndex);
		int gap = (int)MathF.Round(8f * bar.DpiScale);
		int near = anchor.Side == PreviewSide.RightOf ? anchor.DrawnEdge + gap : anchor.DrawnEdge - gap;
		preview.ShowPreview(new PreviewRequest(target.Key, bar.MonitorBounds, bar.DpiScale, anchor.Side, anchor.Centre,
			near, anchor.BarEdge, windows, scene.AppIcons.GetValueOrDefault(app.AppKey),
			scene.LargeIcons?.GetValueOrDefault(app.AppKey), GlimbarLocalization.CurrentLanguage.RightToLeft,
			target.GetMediaControls(_media.Session.Snapshot)));
		SetTaskbarPreviewHighlight(bar, slotIndex);
		return true;
	}

	private void WatchPreviewWindows(ForegroundWindowWatcher? watcher)
	{
		if (ReferenceEquals(watcher, _previewWatcher)) return;
		if (_previewWatcher != null)
			_previewWatcher.TopmostOrderChanged -= _previewWindows.Invalidate;
		_previewWatcher = watcher;
		if (watcher != null)
			watcher.TopmostOrderChanged += _previewWindows.Invalidate;
		_previewWindows.Invalidate();
	}

	private void SyncPreviewBackdrop(TaskbarPreviewController preview, TaskbarOverlayController bar)
	{
		if (!ReferenceEquals(preview.CardRenderer.Theme, bar.TaskbarRenderer.Theme))
		{
			preview.CardRenderer.Theme = bar.TaskbarRenderer.Theme;
			preview.RequestRedraw();
		}
		bool capture = preview.CardRenderer.Theme.Glass && _taskbarLayout.ShouldCaptureTaskbarGlass();
		preview.ConfigureCapture(capture, capture ? PerformanceBudget.ClampFrameInterval(
			_performance.GetMotionFrameStepIntervalSeconds(), false, _settingsStore.Current.Motion, _display.IsOnBatteryPower()) : 0);
	}

	internal static bool MediaMatchesTaskbarApp(string appKey, string mediaAppId)
	{
		string key = NormalizeAppIdentity(appKey);
		string media = NormalizeAppIdentity(mediaAppId);
		if (key.Length == 0 || media.Length == 0)
			return false;
		if (key == media || key == WithoutExe(media) || WithoutExe(key) == media)
			return true;
		string keySegment = LastIdentitySegment(key);
		string mediaSegment = LastIdentitySegment(media);
		if (keySegment.Length > 0 && (keySegment == media || keySegment == mediaSegment || keySegment == WithoutExe(media)))
			return true;
		if (mediaSegment.Length > 0 && (mediaSegment == key || mediaSegment == WithoutExe(key) || mediaSegment == keySegment))
			return true;
		foreach (string processName in BrowserCatalog.GetProcessNames(mediaAppId))
		{
			if (processName.Length > 0 && (key == processName || key == processName + ".exe" || keySegment == processName))
				return true;
		}
		return false;
	}

	private static string NormalizeAppIdentity(string value) => value.Trim().ToLowerInvariant();

	private static string WithoutExe(string value) => value.EndsWith(".exe", StringComparison.Ordinal) ? value[..^4] : value;

	private static string LastIdentitySegment(string normalized)
	{
		string segment = normalized;
		int appSeparator = segment.LastIndexOf('!');
		if (appSeparator >= 0)
			segment = segment[(appSeparator + 1)..];
		int pathSeparator = segment.LastIndexOfAny(new char[2] { '\\', '/' });
		if (pathSeparator >= 0)
			segment = segment[(pathSeparator + 1)..];
		return WithoutExe(segment);
	}

	internal static int IndexOfTaskbarApp(TaskbarScene scene, string appKey)
	{
		for (int index = 0; index < scene.Apps.Count; index++)
		{
			if (scene.Apps[index].AppKey == appKey)
				return index;
		}
		return -1;
	}

	private TaskbarPreviewController CreateTaskbarPreviewController()
	{
		var preview = new TaskbarPreviewController
		{
			OnCloseRequested = () => Win32NativeApi.PostMessage(_islandWindows[0].Overlay.Handle, 16u, 0, 0)
		};
		preview.ActivationRequested += ActivatePreviewWindow;
		preview.CloseRequested += HandlePreviewWindowClosed;
		preview.MediaControlRequested += HandlePreviewMediaControl;
		return preview;
	}

	private void HandlePreviewMediaControl(PreviewAction action)
	{
		switch (action)
		{
			case PreviewAction.Previous:
        _media.Session.SkipPrevious();
				break;
			case PreviewAction.PlayPause:
        _media.Session.TogglePlayPause();
				break;
			case PreviewAction.Next:
        _media.Session.SkipNext();
				break;
		}
		_display.InvalidateIsland();
	}

	private void ClearTaskbarPreview(bool immediate)
	{
		_taskbarPreviewController?.HidePreview(immediate);
		WatchPreviewWindows(null);
		if (_activePreviewTarget == null)
			return;

		_activePreviewTarget = null;
		SetTaskbarPreviewHighlight(null, -1);
	}

	private void SetTaskbarPreviewHighlight(TaskbarOverlayController? owner, int slotIndex)
	{
		if (_taskbarOverlays.PrimaryOverlay is { } primary)
			SetTaskbarPreviewHighlight(primary, owner, slotIndex);
		foreach (var bar in _taskbarOverlays.SecondaryOverlays)
			SetTaskbarPreviewHighlight(bar, owner, slotIndex);
	}

	private static void SetTaskbarPreviewHighlight(TaskbarOverlayController bar, TaskbarOverlayController? owner, int slotIndex)
	{
		bool selected = bar == owner;
		bar.IsPreviewOpen = selected;
		bar.SetPreviewSlotIndex(selected ? slotIndex : -1);
	}

	internal void DisposeTaskbarPreview()
	{
		_hoverLabel.Reset();
		WatchPreviewWindows(null);
		_hoveredPreviewTarget = null;
		_activePreviewTarget = null;
		_taskbarPreviewController?.Dispose();
		_taskbarPreviewController = null;
		DisposeThumbnailCache();
	}

	private void DisposeThumbnailCache()
	{
		_taskbarThumbnailCache?.Dispose();
		_taskbarThumbnailCache = null;
	}

	internal void HandleTaskbarAppHover(TaskbarApp app)
	{
    if (!CanAttemptTaskbarPreview() || _taskbarOverlays.ActiveOverlay is not { } bar)
		{
      _taskbarInput.ActivateTaskbarApp(app);
			return;
		}

		string key = BuildPreviewKey(bar, app.AppKey);
		if (app.Windows.Count > 1)
		{
      int slotIndex = bar.FindSlotForApp(IndexOfTaskbarApp(_taskbarScenes.GetScene(bar)!, app.AppKey));
			if (slotIndex >= 0)
			{
				if (_hoverLabel.ToggleForcedLabel(key, _uptimeStopwatch.Elapsed.TotalSeconds))
					_activePreviewTarget = new PreviewTarget(key, bar, app.AppKey);
				else
					ClearTaskbarPreview(immediate: false);
				_taskbarOverlays.EnsureShellHost();
				return;
			}
		}
		_hoverLabel.SuppressLabel(key);
		ClearTaskbarPreview(immediate: false);
    _taskbarInput.ActivateTaskbarApp(app);
	}

	internal void ResetTaskbarHover(string? title = null)
	{
		if ((title ?? _hoverLabel.CurrentLabel) is { } key)
			_hoverLabel.SuppressLabel(key);
		ClearTaskbarPreview(immediate: true);
	}

	private void ActivatePreviewWindow(nint windowHandle)
	{
		if (_hoverLabel.CurrentLabel is { } key)
			_hoverLabel.SuppressLabel(key);
		ClearTaskbarPreview(immediate: false);
		TaskbarActivator.ActivateWindow(windowHandle);
	}

	private void HandlePreviewWindowClosed(nint windowHandle)
	{
		_taskbarPreviewController?.ClosePreviewWindow(windowHandle);
    _taskbarOverlays.ShellHost?.CloseTaskWindow(windowHandle);
    _hud.RunAfterDelay(3000, () =>
		{
			_taskbarPreviewController?.ResolvePreviewWindowClose(windowHandle);
			_previewWindows.Invalidate();
			_display.InvalidateIsland();
		});
	}

	private void HandleTaskbarPreviewError(string operation, Exception error, double nowSeconds)
	{
		_taskbarPreviewController?.CancelPeek();
		_previewErrorCount++;
		if (_previewErrorCount == 1)
		{
			AppLogger.Log($"Taskbar previews: {operation} failed: {error}");
		}
		try
		{
			if (_taskbarPreviewController?.ResetIfRendererLost() == true)
			{
				return;
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar previews: letting go of a lost device: " + exception.Message);
		}
		if (_previewErrorCount < 5)
		{
			return;
		}
		AppLogger.Log("Taskbar previews: they keep failing; resting a minute");
		_previewErrorCount = 0;
		_previewRetryAt = nowSeconds + 60.0;
		try
		{
			DisposeTaskbarPreview();
		}
		catch (Exception disposeError)
		{
			AppLogger.Log("Taskbar previews: taking them down: " + disposeError.Message);
			_taskbarPreviewController = null;
		}
		SetTaskbarPreviewHighlight(null, -1);
	}
}

internal sealed record PreviewTarget(string Key, TaskbarOverlayController Bar, string AppKey)
{
	private string? _mediaAppId;
	private bool _matchesMedia;

	internal PreviewMediaControls? GetMediaControls(MediaSnapshot media)
	{
		if (!media.HasSession) return null;
		if (_mediaAppId != media.AppId)
		{
			_matchesMedia = TaskbarPreviewCoordinator.MediaMatchesTaskbarApp(AppKey, media.AppId);
			_mediaAppId = media.AppId;
		}
		return _matchesMedia ? new PreviewMediaControls(media.IsPlaying, media.CanSkipPrevious, media.CanSkipNext) : null;
	}
}
