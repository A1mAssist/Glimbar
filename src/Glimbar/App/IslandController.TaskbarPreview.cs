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

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private TaskbarWindowPeek? _taskbarPreviewPeek;

	private bool CanAttemptTaskbarPreview() => _settings.TaskbarPreviews && _primaryTaskbarOverlay != null
		&& _uptimeStopwatch.Elapsed.TotalSeconds >= _previewRetryAt;

	private static string BuildPreviewKey(TaskbarOverlayController bar, string appKey)
	{
		return $"{bar.GetMonitorHandle():X}|{appKey}";
	}

	private void TickTaskbarPreview(double nowSeconds, float frameDeltaSeconds, bool hasOpenFlyout, ref bool anyWindowDirty)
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

			_taskbarThumbnailCache ??= new TaskbarThumbnailCache(PostToMainThread, () =>
			{
				_taskbarPreviewController?.RequestRedraw();
				InvalidateIsland();
			});
			_taskbarThumbnailCache.Update(nowSeconds, _taskbarPreviewController?.IsOpenOrOnScreen() ?? false,
				HasVisibleFullscreenIsland() || HasForegroundFullscreenContent());
			if (_taskbarPreviewController?.ResetIfRendererLost() == true)
				_activePreviewTarget = null;

			var hovered = GetHoveredPreviewTarget();
			if (hasOpenFlyout || _ringController?.IsSelecting() == true || HasTaskbarDraggingPin())
			{
				_hoverLabel.Reset();
				hovered = null;
			}

			string? key = _taskbarMenuOpen
				? _hoverLabel.ClearAndRestartDelay(nowSeconds)
				: _hoverLabel.UpdateHover(nowSeconds, hovered?.Key, _taskbarPreviewController?.IsPointerOverPreview() ?? false);
			UpdateTaskbarPreviewTarget(hovered, key);

			// A newly created preview and a closing one both need this frame's fade and idle pass.
			if (_taskbarPreviewController is { } preview)
			{
				preview.ReduceMotion = IslandWindow.PanelController.ReduceMotion;
				preview.AdvanceFade(frameDeltaSeconds * AnimationSpeed.GetMultiplier(_settings.AnimationSpeed), nowSeconds);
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

	private bool IsTaskbarPreviewAnimating()
	{
		return _taskbarPreviewController?.IsFading() ?? false;
	}

	private bool TickTaskbarPreviewController()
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
		foreach (var bar in GetTaskbarOverlays())
		{
			int slotIndex = bar.GetHoveredSlotIndex();
			if (slotIndex < 0)
				continue;

			var slot = bar.GetSlot(slotIndex);
			if (slot.Kind != TaskbarSlotKind.App || GetTaskbarScene(bar) is not { } scene || slot.Index >= scene.Apps.Count)
				return null;

			var app = scene.Apps[slot.Index];
			return app.Windows.Count == 0 ? null
				: new PreviewTarget(BuildPreviewKey(bar, app.AppKey), bar, app.AppKey, bar.GetPreviewAnchor(slotIndex));
		}
		return null;
	}

	private bool TryShowPreview(PreviewTarget target)
	{
		var bar = target.Bar;
		if (bar.IsHidden() || !GetTaskbarOverlays().Contains(bar) || GetTaskbarScene(bar) is not { } scene)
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
		preview.ConfigureCapture(ShouldCaptureTaskbarGlass(), PerformanceBudget.ClampFrameInterval(
			GetMotionFrameStepIntervalSeconds(), false, _settings.Motion, IsOnBatteryPower()));

		var windows = app.Windows.Select(window => new PreviewWindow(window.Handle,
			window.Title.Length > 0 ? window.Title : app.Name, window.IsActive,
			TaskbarActivator.IsMinimized(window.Handle) || _taskbarPreviewPeek?.IsHoldingMinimized(window.Handle) == true)).ToList();
		var media = _mediaSession.Snapshot;
		PreviewMediaControls? mediaControls = _settings.TaskbarMediaControls && media.HasSession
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

	private static int IndexOfTaskbarApp(TaskbarScene scene, string appKey)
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
			OnCloseRequested = () => Win32NativeApi.PostMessage(IslandWindow.Overlay.Handle, 16u, 0, 0)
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
		peek.SetTarget(windowHandle);
		if (windowHandle != 0)
			_taskbarPreviewController?.BringOverlayToTop();
	}

	private void HandlePreviewMediaControl(PreviewAction action)
	{
		switch (action)
		{
			case PreviewAction.Previous:
				_mediaSession.SkipPrevious();
				break;
			case PreviewAction.PlayPause:
				_mediaSession.TogglePlayPause();
				break;
			case PreviewAction.Next:
				_mediaSession.SkipNext();
				break;
		}
		InvalidateIsland();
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
		foreach (var bar in GetTaskbarOverlays())
		{
			bool selected = bar == owner;
			bar.IsPreviewOpen = selected;
			bar.SetPreviewSlotIndex(selected ? bar.FindSlotForApp(appIndex) : -1);
		}
	}

	private void DisposeTaskbarPreview()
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

	private void HandleTaskbarAppHover(TaskbarApp app)
	{
		if (!CanAttemptTaskbarPreview() || ActiveTaskbarOverlay is not { } bar)
		{
			ActivateTaskbarApp(app);
			return;
		}

		string key = BuildPreviewKey(bar, app.AppKey);
		if (app.Windows.Count > 1)
		{
			int slotIndex = bar.FindSlotForApp(IndexOfTaskbarApp(GetTaskbarScene(bar)!, app.AppKey));
			if (slotIndex >= 0)
			{
				if (_hoverLabel.ToggleForcedLabel(key, _uptimeStopwatch.Elapsed.TotalSeconds))
					_activePreviewTarget = new PreviewTarget(key, bar, app.AppKey, bar.GetPreviewAnchor(slotIndex));
				else
					ClearTaskbarPreview(immediate: false);
				EnsureTaskbarShellHost();
				return;
			}
		}
		_hoverLabel.SuppressLabel(key);
		ClearTaskbarPreview(immediate: false);
		ActivateTaskbarApp(app);
	}

	private void ResetTaskbarHover(string? title = null)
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
		_taskbarShellHost?.CloseTaskWindow(windowHandle);
		RunAfterDelay(3000, () =>
		{
			_taskbarPreviewController?.ResolvePreviewWindowClose(windowHandle);
			InvalidateIsland();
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
