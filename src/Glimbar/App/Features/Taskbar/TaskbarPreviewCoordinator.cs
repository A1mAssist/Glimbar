using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Security;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using Glimbar.Taskbar;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Taskbar;

internal sealed class TaskbarPreviewCoordinator
{
	private readonly Func<AppSettings> _settings;
	private readonly Func<TaskbarOverlayController?> _primaryTaskbarOverlay;
	private readonly IReadOnlyList<TaskbarOverlayController> _secondaryTaskbarOverlays;
	private readonly Func<TaskbarOverlayController?> _activeTaskbarOverlay;
	private readonly Func<TaskbarOverlayController, TaskbarScene?> _getTaskbarScene;
	private readonly Func<bool> _reduceMotion;
	private readonly Func<nint> _islandOverlayHandle;
	private readonly Func<double> _uptimeSeconds;
	private readonly Func<bool> _altTabSelecting;
	private readonly Func<bool> _hasTaskbarDraggingPin;
	private readonly Func<bool> _taskbarMenuOpen;
	private readonly Func<bool> _hasVisibleFullscreenIsland;
	private readonly Func<bool> _hasForegroundFullscreenContent;
	private readonly Action<Action> _postToMainThread;
	private readonly Action _invalidateIsland;
	private readonly Action<int, Action> _runAfterDelay;
	private readonly Action<nint> _closeTaskWindow;
	private readonly Action<TaskbarApp> _activateTaskbarApp;
	private readonly Action _ensureTaskbarShellHost;
	private readonly Func<MediaSnapshot> _mediaSnapshot;
	private readonly Action _skipPrevious;
	private readonly Action _togglePlayPause;
	private readonly Action _skipNext;
	private readonly Func<bool> _shouldCaptureTaskbarGlass;
	private readonly Func<double> _motionFrameStepSeconds;
	private readonly Func<bool> _isOnBatteryPower;

	private readonly HysteresisLabel _hoverLabel = new();
	private TaskbarWindowPeek? _taskbarPreviewPeek;
	private TaskbarPreviewController? _taskbarPreviewController;
	private TaskbarThumbnailCache? _taskbarThumbnailCache;
	private PreviewTarget? _activePreviewTarget;
	private int _previewErrorCount;
	private double _previewRetryAt;

	internal TaskbarPreviewCoordinator(
		Func<AppSettings> settings,
		Func<TaskbarOverlayController?> primaryTaskbarOverlay,
		IReadOnlyList<TaskbarOverlayController> secondaryTaskbarOverlays,
		Func<TaskbarOverlayController?> activeTaskbarOverlay,
		Func<TaskbarOverlayController, TaskbarScene?> getTaskbarScene,
		Func<bool> reduceMotion,
		Func<nint> islandOverlayHandle,
		Func<double> uptimeSeconds,
		Func<bool> altTabSelecting,
		Func<bool> hasTaskbarDraggingPin,
		Func<bool> taskbarMenuOpen,
		Func<bool> hasVisibleFullscreenIsland,
		Func<bool> hasForegroundFullscreenContent,
		Action<Action> postToMainThread,
		Action invalidateIsland,
		Action<int, Action> runAfterDelay,
		Action<nint> closeTaskWindow,
		Action<TaskbarApp> activateTaskbarApp,
		Action ensureTaskbarShellHost,
		Func<MediaSnapshot> mediaSnapshot,
		Action skipPrevious,
		Action togglePlayPause,
		Action skipNext,
		Func<bool> shouldCaptureTaskbarGlass,
		Func<double> motionFrameStepSeconds,
		Func<bool> isOnBatteryPower)
	{
		_settings = settings;
		_primaryTaskbarOverlay = primaryTaskbarOverlay;
		_secondaryTaskbarOverlays = secondaryTaskbarOverlays;
		_activeTaskbarOverlay = activeTaskbarOverlay;
		_getTaskbarScene = getTaskbarScene;
		_reduceMotion = reduceMotion;
		_islandOverlayHandle = islandOverlayHandle;
		_uptimeSeconds = uptimeSeconds;
		_altTabSelecting = altTabSelecting;
		_hasTaskbarDraggingPin = hasTaskbarDraggingPin;
		_taskbarMenuOpen = taskbarMenuOpen;
		_hasVisibleFullscreenIsland = hasVisibleFullscreenIsland;
		_hasForegroundFullscreenContent = hasForegroundFullscreenContent;
		_postToMainThread = postToMainThread;
		_invalidateIsland = invalidateIsland;
		_runAfterDelay = runAfterDelay;
		_closeTaskWindow = closeTaskWindow;
		_activateTaskbarApp = activateTaskbarApp;
		_ensureTaskbarShellHost = ensureTaskbarShellHost;
		_mediaSnapshot = mediaSnapshot;
		_skipPrevious = skipPrevious;
		_togglePlayPause = togglePlayPause;
		_skipNext = skipNext;
		_shouldCaptureTaskbarGlass = shouldCaptureTaskbarGlass;
		_motionFrameStepSeconds = motionFrameStepSeconds;
		_isOnBatteryPower = isOnBatteryPower;
	}

	internal TaskbarPreviewController? Controller => _taskbarPreviewController;

	internal PreviewTarget? ActiveTarget => _activePreviewTarget;

	private bool CanAttemptTaskbarPreview() => _settings().TaskbarPreviews && _primaryTaskbarOverlay() != null
		&& _uptimeSeconds() >= _previewRetryAt;

	internal static string BuildPreviewKey(TaskbarOverlayController bar, string appKey)
	{
		return $"{bar.GetMonitorHandle():X}|{appKey}";
	}

	internal void TickTaskbarPreview(double nowSeconds, float frameDeltaSeconds, bool hasOpenFlyout, ref bool anyWindowDirty)
	{
		try
		{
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
				_taskbarPreviewController?.RequestRedraw();
				_invalidateIsland();
			});
			_taskbarThumbnailCache.Update(nowSeconds, _taskbarPreviewController?.IsOpenOrOnScreen() ?? false,
				_hasVisibleFullscreenIsland() || _hasForegroundFullscreenContent());
			if (_taskbarPreviewController?.ResetIfRendererLost() == true)
				_activePreviewTarget = null;

			var hovered = GetHoveredPreviewTarget();
			if (hasOpenFlyout || _altTabSelecting() || _hasTaskbarDraggingPin())
			{
				_hoverLabel.Reset();
				hovered = null;
			}

			string? key = _taskbarMenuOpen()
				? _hoverLabel.ClearAndRestartDelay(nowSeconds)
				: _hoverLabel.UpdateHover(nowSeconds, hovered?.Key, _taskbarPreviewController?.IsPointerOverPreview() ?? false);
			UpdateTaskbarPreviewTarget(hovered, key);

			// A newly created preview and a closing one both need this frame's fade and idle pass.
			if (_taskbarPreviewController is { } preview)
			{
				preview.ReduceMotion = _reduceMotion();
				preview.AdvanceFade(frameDeltaSeconds * AnimationSpeed.GetMultiplier(_settings().AnimationSpeed), nowSeconds);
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

	private void UpdateTaskbarPreviewTarget(PreviewTarget? hovered, string? key)
	{
		if (key != null)
		{
			// Hysteresis can keep the previous key while the pointer moves between slots.
			if (key != _activePreviewTarget?.Key)
				_activePreviewTarget = key == hovered?.Key ? hovered : null;
			if (_activePreviewTarget != null && TryShowPreview(_activePreviewTarget))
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
			return _taskbarPreviewController?.Render(_uptimeSeconds()) ?? false;
		}
		catch (Exception exception)
		{
			HandleTaskbarPreviewError("frame", exception, _uptimeSeconds());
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
			if (slot.Kind != TaskbarSlotKind.App || _getTaskbarScene(bar) is not { } scene || slot.Index >= scene.Apps.Count)
				return null;

			var app = scene.Apps[slot.Index];
			return app.Windows.Count == 0 ? null
				: new PreviewTarget(BuildPreviewKey(bar, app.AppKey), bar, app.AppKey, bar.GetPreviewAnchor(slotIndex));
		}

		if (_primaryTaskbarOverlay() is { } primary)
		{
			PreviewTarget? target = Check(primary, out bool stop);
			if (stop)
				return target;
		}
		foreach (var bar in _secondaryTaskbarOverlays)
		{
			PreviewTarget? target = Check(bar, out bool stop);
			if (stop)
				return target;
		}
		return null;
	}

	private bool IsTaskbarOverlay(TaskbarOverlayController bar)
	{
		if (ReferenceEquals(bar, _primaryTaskbarOverlay()))
			return true;
		foreach (var overlay in _secondaryTaskbarOverlays)
			if (ReferenceEquals(overlay, bar))
				return true;
		return false;
	}

	private bool TryShowPreview(PreviewTarget target)
	{
		var bar = target.Bar;
		if (bar.IsHidden() || !IsTaskbarOverlay(bar) || _getTaskbarScene(bar) is not { } scene)
			return false;

		int appIndex = IndexOfTaskbarApp(scene, target.AppKey);
		if (appIndex < 0 || scene.Apps[appIndex].Windows.Count == 0)
			return false;

		var app = scene.Apps[appIndex];
		var preview = _taskbarPreviewController ??= CreateTaskbarPreviewController();
		preview.ThumbnailCache = _taskbarThumbnailCache;
		if (!ReferenceEquals(preview.CardRenderer.Theme, bar.TaskbarRenderer.Theme))
		{
			preview.CardRenderer.Theme = bar.TaskbarRenderer.Theme;
			preview.RequestRedraw();
		}
		AppSettings settings = _settings();
		preview.ConfigureCapture(_shouldCaptureTaskbarGlass(), PerformanceBudget.ClampFrameInterval(
			_motionFrameStepSeconds(), false, settings.Motion, _isOnBatteryPower()));

		var windows = app.Windows.Select(window => new PreviewWindow(window.Handle,
			window.Title.Length > 0 ? window.Title : app.Name, window.IsActive,
			TaskbarActivator.IsMinimized(window.Handle) || _taskbarPreviewPeek?.IsHoldingMinimized(window.Handle) == true)).ToList();
		var media = _mediaSnapshot();
		PreviewMediaControls? mediaControls = media.HasSession
			&& MediaMatchesTaskbarApp(app.AppKey, media.AppId)
			? new PreviewMediaControls(media.IsPlaying, media.CanSkipPrevious, media.CanSkipNext)
			: null;
		var anchor = target.Anchor;
		int gap = (int)MathF.Round(8f * bar.DpiScale);
		int near = anchor.Side == PreviewSide.RightOf ? anchor.DrawnEdge + gap : anchor.DrawnEdge - gap;
		preview.ShowPreview(new PreviewRequest(target.Key, bar.MonitorBounds, bar.DpiScale, anchor.Side, anchor.Centre,
			near, anchor.BarEdge, windows, scene.AppIcons.GetValueOrDefault(app.AppKey),
			scene.LargeIcons?.GetValueOrDefault(app.AppKey), GlimbarLocalization.CurrentLanguage.RightToLeft, mediaControls));
		SetTaskbarPreviewHighlight(bar, appIndex);
		return true;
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
		_taskbarPreviewPeek = new TaskbarWindowPeek();
		var preview = new TaskbarPreviewController
		{
			OnCloseRequested = () => Win32NativeApi.PostMessage(_islandOverlayHandle(), 16u, 0, 0)
		};
		preview.ActivationRequested += ActivatePreviewWindow;
		preview.CloseRequested += HandlePreviewWindowClosed;
		preview.MediaControlRequested += HandlePreviewMediaControl;
		preview.PeekWindowChanged += HandlePreviewPeekWindowChanged;
		return preview;
	}

	private void HandlePreviewPeekWindowChanged(nint windowHandle)
	{
		if (_taskbarPreviewPeek is not { } peek)
			return;
		var preview = _taskbarPreviewController;
		peek.SetTarget(windowHandle, preview?.OverlayHandle ?? 0);
		if (windowHandle != 0)
			preview?.BringOverlayToTop();
	}

	private void HandlePreviewMediaControl(PreviewAction action)
	{
		switch (action)
		{
			case PreviewAction.Previous:
				_skipPrevious();
				break;
			case PreviewAction.PlayPause:
				_togglePlayPause();
				break;
			case PreviewAction.Next:
				_skipNext();
				break;
		}
		_invalidateIsland();
	}

	private void ClearTaskbarPreview(bool immediate)
	{
		_taskbarPreviewController?.HidePreview(immediate);
		if (_activePreviewTarget == null)
			return;

		_activePreviewTarget = null;
		SetTaskbarPreviewHighlight(null, -1);
	}

	private void SetTaskbarPreviewHighlight(TaskbarOverlayController? owner, int appIndex)
	{
		if (_primaryTaskbarOverlay() is { } primary)
			SetTaskbarPreviewHighlight(primary, owner, appIndex);
		foreach (var bar in _secondaryTaskbarOverlays)
			SetTaskbarPreviewHighlight(bar, owner, appIndex);
	}

	private static void SetTaskbarPreviewHighlight(TaskbarOverlayController bar, TaskbarOverlayController? owner, int appIndex)
	{
		bool selected = bar == owner;
		bar.IsPreviewOpen = selected;
		bar.SetPreviewSlotIndex(selected ? bar.FindSlotForApp(appIndex) : -1);
	}

	internal void DisposeTaskbarPreview()
	{
		_hoverLabel.Reset();
		_activePreviewTarget = null;
		_taskbarPreviewController?.Dispose();
		_taskbarPreviewController = null;
		_taskbarPreviewPeek?.Dispose();
		_taskbarPreviewPeek = null;
		DisposeThumbnailCache();
	}

	private void DisposeThumbnailCache()
	{
		_taskbarThumbnailCache?.Dispose();
		_taskbarThumbnailCache = null;
	}

	internal void HandleTaskbarAppHover(TaskbarApp app)
	{
		if (!CanAttemptTaskbarPreview() || _activeTaskbarOverlay() is not { } bar)
		{
			_activateTaskbarApp(app);
			return;
		}

		string key = BuildPreviewKey(bar, app.AppKey);
		if (app.Windows.Count > 1)
		{
			int slotIndex = bar.FindSlotForApp(IndexOfTaskbarApp(_getTaskbarScene(bar)!, app.AppKey));
			if (slotIndex >= 0)
			{
				if (_hoverLabel.ToggleForcedLabel(key, _uptimeSeconds()))
					_activePreviewTarget = new PreviewTarget(key, bar, app.AppKey, bar.GetPreviewAnchor(slotIndex));
				else
					ClearTaskbarPreview(immediate: false);
				_ensureTaskbarShellHost();
				return;
			}
		}
		_hoverLabel.SuppressLabel(key);
		ClearTaskbarPreview(immediate: false);
		_activateTaskbarApp(app);
	}

	internal void ResetTaskbarHover(string? title = null)
	{
		if ((title ?? _hoverLabel.CurrentLabel) is { } key)
			_hoverLabel.SuppressLabel(key);
		ClearTaskbarPreview(immediate: true);
	}

	private void ActivatePreviewWindow(nint windowHandle)
	{
		_taskbarPreviewPeek?.Commit();
		if (_hoverLabel.CurrentLabel is { } key)
			_hoverLabel.SuppressLabel(key);
		ClearTaskbarPreview(immediate: false);
		TaskbarActivator.ActivateWindow(windowHandle);
	}

	private void HandlePreviewWindowClosed(nint windowHandle)
	{
		_taskbarPreviewController?.ClosePreviewWindow(windowHandle);
		_closeTaskWindow(windowHandle);
		_runAfterDelay(3000, () =>
		{
			_taskbarPreviewController?.ResolvePreviewWindowClose(windowHandle);
			_invalidateIsland();
		});
	}

	private void HandleTaskbarPreviewError(string operation, Exception error, double nowSeconds)
	{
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

internal sealed record PreviewTarget
{
	public string Key { get; set; }
	public TaskbarOverlayController Bar { get; set; }
	public string AppKey { get; set; }
	public PreviewAnchor Anchor { get; set; }

	public PreviewTarget(string key, TaskbarOverlayController bar, string appKey, PreviewAnchor anchor)
	{
		Key = key;
		Bar = bar;
		AppKey = appKey;
		Anchor = anchor;
	}

	public void Deconstruct(out string key, out TaskbarOverlayController bar, out string appKey,
		out PreviewAnchor anchor)
	{
		key = Key;
		bar = Bar;
		appKey = AppKey;
		anchor = Anchor;
	}
}
