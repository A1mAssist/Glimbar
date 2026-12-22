using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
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
	private readonly Dictionary<nint, bool> _previewMinimized = new();
	private TaskbarWindowPeek? _taskbarPreviewPeek;
	private TaskbarPreviewController? _taskbarPreviewController;
	private TaskbarThumbnailCache? _taskbarThumbnailCache;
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
		_taskbarPreviewPeek = new TaskbarWindowPeek();
	}

	internal void AttachDisplay(DisplayCoordinator display) => _display = display;

	internal TaskbarPreviewController? Controller => _taskbarPreviewController;

	internal PreviewTarget? ActiveTarget => _activePreviewTarget;

  private bool CanAttemptTaskbarPreview() => _settingsStore.Current.TaskbarPreviews && _taskbarOverlays.PrimaryOverlay != null
		&& _uptimeStopwatch.Elapsed.TotalSeconds >= _previewRetryAt;

	internal static string BuildPreviewKey(TaskbarOverlayController bar, string appKey)
	{
		return $"{bar.GetMonitorHandle():X}|{appKey}";
	}

	internal void TickTaskbarPreview(double nowSeconds, float frameDeltaSeconds, bool hasOpenFlyout, ref bool anyWindowDirty)
	{
		try
		{
			_taskbarPreviewPeek?.Maintain();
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
				_display.InvalidateIsland();
			});
			_taskbarThumbnailCache.Update(nowSeconds, _taskbarPreviewController?.IsOpenOrOnScreen() ?? false,
				_display.HasVisibleFullscreenIsland() || _display.HasForegroundFullscreenContent());
			if (_taskbarPreviewController?.ResetIfRendererLost() == true)
			{
				_activePreviewTarget = null;
				_previewMinimized.Clear();
				SetTaskbarPreviewHighlight(null, -1);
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
			UpdateTaskbarPreviewTarget(hovered, key);

			// A newly created preview and a closing one both need this frame's fade and idle pass.
			if (_taskbarPreviewController is { } preview)
			{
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

	private void UpdateTaskbarPreviewTarget(PreviewTarget? hovered, string? key)
	{
		if (key != null)
		{
			// Hysteresis can keep the previous key while the pointer moves between slots.
			if (key != _activePreviewTarget?.Key)
			{
				_previewMinimized.Clear();
				_activePreviewTarget = key == hovered?.Key ? hovered : null;
			}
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
			return app.Windows.Count == 0 ? null
				: new PreviewTarget(BuildPreviewKey(bar, app.AppKey), bar, app.AppKey, bar.GetPreviewAnchor(slotIndex));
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

	private bool TryShowPreview(PreviewTarget target)
	{
		var bar = target.Bar;
    if (bar.IsHidden() || !IsTaskbarOverlay(bar) || _taskbarScenes.GetScene(bar) is not { } scene)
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
		AppSettings settings = _settingsStore.Current;
    preview.ConfigureCapture(_taskbarLayout.ShouldCaptureTaskbarGlass(), PerformanceBudget.ClampFrameInterval(
      _performance.GetMotionFrameStepIntervalSeconds(), false, settings.Motion, _display.IsOnBatteryPower()));

		var windows = app.Windows.Select(window => new PreviewWindow(window.Handle,
			window.Title.Length > 0 ? window.Title : app.Name, window.IsActive,
			GetPreviewMinimized(window.Handle))).ToList();
    var media = _media.Session.Snapshot;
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

	private bool GetPreviewMinimized(nint handle)
	{
		if (_taskbarPreviewPeek is { } peek && peek.IsBusyWith(handle))
		{
			if (_previewMinimized.TryGetValue(handle, out bool known))
				return known;
			return peek.IsHoldingMinimized(handle) || peek.IsPendingMinimized(handle)
				|| TaskbarActivator.IsMinimized(handle);
		}
		bool minimized = TaskbarActivator.IsMinimized(handle);
		_previewMinimized[handle] = minimized;
		return minimized;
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
		_taskbarPreviewPeek ??= new TaskbarWindowPeek();
		var preview = new TaskbarPreviewController
		{
			OnCloseRequested = () => Win32NativeApi.PostMessage(_islandWindows[0].Overlay.Handle, 16u, 0, 0)
		};
		preview.ActivationRequested += ActivatePreviewWindow;
		preview.CloseRequested += HandlePreviewWindowClosed;
		preview.MediaControlRequested += HandlePreviewMediaControl;
		preview.PeekWindowChanged += HandlePreviewPeekWindowChanged;
		return preview;
	}

	private bool HandlePreviewPeekWindowChanged(nint windowHandle)
	{
		if (_taskbarPreviewPeek is not { } peek)
			return false;
		var preview = _taskbarPreviewController;
		if (windowHandle != 0)
			preview?.BringOverlayToTop();
		return peek.SetTarget(windowHandle, preview?.OverlayHandle ?? 0);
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
		_previewMinimized.Clear();
		if (_activePreviewTarget == null)
			return;

		_activePreviewTarget = null;
		SetTaskbarPreviewHighlight(null, -1);
	}

	private void SetTaskbarPreviewHighlight(TaskbarOverlayController? owner, int appIndex)
	{
    if (_taskbarOverlays.PrimaryOverlay is { } primary)
			SetTaskbarPreviewHighlight(primary, owner, appIndex);
    foreach (var bar in _taskbarOverlays.SecondaryOverlays)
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
		_previewMinimized.Clear();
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
					_activePreviewTarget = new PreviewTarget(key, bar, app.AppKey, bar.GetPreviewAnchor(slotIndex));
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
		_taskbarPreviewPeek?.Commit();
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
			_display.InvalidateIsland();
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
