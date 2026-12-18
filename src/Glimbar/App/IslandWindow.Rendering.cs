using System;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.UiSupport;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.App;

internal sealed partial class IslandWindow
{
	private const int BackdropCooldownMs = 1000;
	private const int OcclusionIntervalMs = 250;
	private const int DeviceRetryDelayMs = 1000;
	private const int FrameFailureLimit = 120;
	private AcrylicWindowTarget? _acrylic;
	private ScreenCaptureService? _glassCapture;
	private (int X, int Y, int W, int H)? _glassCrop;
	private bool _glassCropSet;
	private bool _glassCaptureFailed;
	private bool _suspendBackdrop;
	private bool _freezeBackdrop;
	private bool _suppressGlass;
	private long _useFullBackdropUntilMs;
	private long _lastOcclusionCheckMs;
	private int _frameFailures;
	private long _retryDeviceAtMs;
	private int _lastDeviceError;

	public int DeviceRecoveryAttempts { get; private set; }
	public bool HasUnexpectedDeviceError => DeviceRecoveryAttempts > 0 && !StallRescuePolicy.IsRescueException(_lastDeviceError);
	public bool HasGlassCapture => _glassCapture != null;
	public CapturedFrame AcquireBackdropFrame() => _glassCapture?.AcquireFrame() ?? default;
	public void SetBackdropSuspended(bool suspended) => _suspendBackdrop = suspended;

	public void SetBackdropFrozen(bool frozen)
	{
		_freezeBackdrop = frozen;
		if (_glassCapture != null)
			_glassCapture.FreezeBackdrop = frozen;
	}

	public void UpdateGlassCapture(bool enabled, double targetFps, bool paused = false, string profile = "", bool onBattery = false)
	{
		if (!enabled)
		{
			if (_glassCapture != null)
			{
				_glassCapture.Dispose();
				_glassCapture = null;
				_glassCrop = null;
				_glassCropSet = false;
				Renderer.IslandBackdrop = null;
				NeedsRedraw = true;
			}
			return;
		}
		if (_glassCapture == null)
		{
			if (Overlay.Handle == 0 || _glassCaptureFailed)
				return;
			try
			{
				_glassCapture = new ScreenCaptureService(_leftPx, _topPx, _widthPx, _heightPx)
				{
					UseVolumeBasedBlur = true,
					FreezeBackdrop = _freezeBackdrop
				};
				_glassCrop = null;
				_glassCropSet = false;
				_glassCapture.BackdropChanged += RequestFrame;
			}
			catch (Exception error)
			{
				_glassCaptureFailed = true;
				AppLogger.Log("Liquid Glass could not start, the island keeps the plain tint: " + error.Message);
				return;
			}
		}

		bool crop = CanCropBackdrop();
		bool hidden = PanelController.Mode == IslandMode.Hidden && !PanelController.IsAnimating;
		_glassCapture.TargetFps = PerformanceBudget.ClampFrameInterval(targetFps, crop, profile, onBattery, PanelController.Mode == IslandMode.Slim);
		_glassCapture.SetPaused(paused || IsHidden || _suspendBackdrop || hidden);
		(int X, int Y, int W, int H)? cropBounds = crop ? GetBackdropCrop() : null;
		if (!_glassCropSet || _glassCrop != cropBounds)
		{
			_glassCapture.SetCrop(cropBounds);
			_glassCrop = cropBounds;
			_glassCropSet = true;
		}
	}

	private (int X, int Y, int W, int H) GetBackdropCrop()
	{
		var island = GetVisibleIslandScreenBounds();
		int padding = (int)MathF.Ceiling(40f * Scale + 3f * DisplayColorFilter.BlurLook.Sigma);
		return RectClip.ExpandAndClip((island.Left, island.Top, island.Right, island.Bottom),
			(_leftPx, _topPx, _widthPx, _heightPx), padding, padding);
	}

	private bool CanCropBackdrop()
	{
		long now = Environment.TickCount64;
		bool stable = !_pointerNearby && !IsOpen && !PanelController.IsAnimating && !Renderer.NeedsRedraw &&
			PanelController.Mode is IslandMode.Idle or IslandMode.Compact or IslandMode.Slim;
		if (!stable)
			_useFullBackdropUntilMs = now + BackdropCooldownMs;
		return now >= _useFullBackdropUntilMs;
	}

	public void SetAcrylicEnabled(bool enabled)
	{
		if (enabled == (_acrylic != null) || Overlay.Handle == 0)
			return;
		if (enabled)
		{
			_acrylic = AcrylicWindowTarget.TryCreate(Overlay.Handle);
			try
			{
				UpdateAcrylicShape();
			}
			catch (Exception error)
			{
				AppLogger.Log("Acrylic could not follow the island, the island keeps the plain tint: " + error.Message);
				_acrylic?.Dispose();
				_acrylic = null;
			}
		}
		else
		{
			_acrylic?.Dispose();
			_acrylic = null;
		}
		NeedsRedraw = true;
	}

	private void UpdateAcrylicShape()
	{
		if (_acrylic == null)
			return;
		var (rect, radius, notch, visible) = Renderer.GetWindowShape(PanelController, StageWidth);
		var pixels = new SKRect(rect.Left * Scale, rect.Top * Scale, rect.Right * Scale, rect.Bottom * Scale);
		_acrylic.UpdateShape(pixels, radius * Scale, notch, visible && !IsHidden, PanelController.Presence);
		if (Renderer.TryGetCompanionWindowShape(out SKRect companion, out float companionRadius, out float companionOpacity))
		{
			SKRect companionPixels = new(companion.Left * Scale, companion.Top * Scale, companion.Right * Scale, companion.Bottom * Scale);
			_acrylic.UpdateCompanionShape(companionPixels, companionRadius * Scale, !IsHidden, companionOpacity);
		}
		else
		{
			_acrylic.UpdateCompanionShape(default, 0f, visible: false, opacity: 0f);
		}
	}

	public void RenderFrame(Action<SKCanvas> draw)
	{
		NeedsRedraw = false;
		using var frame = AcquireBackdropFrame();
		long now = Environment.TickCount64;
		if (HasGlassCapture)
		{
			if (now - _lastOcclusionCheckMs >= OcclusionIntervalMs)
			{
				_lastOcclusionCheckMs = now;
				_suppressGlass = Overlay.IsBackdropCaptureRestricted(GetVisibleIslandScreenBounds());
			}
			Renderer.WindowOrigin = new SKPointI(_leftPx, _topPx);
		}
		try
		{
			Renderer.IslandBackdrop = _suppressGlass ? null : frame.Backdrop;
			Renderer.UpdateSurfaceMode(PanelController);
			Renderer.UseCpuChroma = CompositionRenderer.UsesSoftwareAdapter || D3D12CompositionRenderer.IsSoftwareRenderingForced();
			CompositionRenderer.UseDisplayPixelGeometry = Renderer.UseDisplayPixelGeometry;
			if (_pendingBounds.HasValue && now - _resizeRequestedAtMs > ResizeTimeoutMs)
				ApplyPendingBounds();
			PresentFrame(draw);
		}
		finally
		{
			Renderer.IslandBackdrop = null;
		}
	}

	private void PresentFrame(Action<SKCanvas> draw)
	{
		try
		{
			CompositionRenderer.RenderFrame(draw, _pendingBounds.HasValue ? ApplyPendingBounds : null);
			_frameFailures = 0;
			if (CompositionRenderer.LastFrameSkipped)
				NeedsRedraw = true;
			else
				UpdateAcrylicShape();
		}
		catch (Exception error)
		{
			NeedsRedraw = true;
			if (CompositionRenderer.IsDeviceLost())
				TryRecoverDevice();
			else if (++_frameFailures > FrameFailureLimit)
				throw;
			else if (_frameFailures == 1)
				AppLogger.Log("Frame failed, recovering: " + error.Message);
		}
	}

	private void TryRecoverDevice()
	{
		long now = Environment.TickCount64;
		if (now < _retryDeviceAtMs)
			return;
		_retryDeviceAtMs = now + DeviceRetryDelayMs;
		try
		{
			CompositionRenderer.RecreateDevice();
			Renderer.ResetGlassSurfaceShader();
			DeviceRecoveryAttempts = 0;
		}
		catch (Exception error)
		{
			DeviceRecoveryAttempts++;
			_lastDeviceError = (error.InnerException ?? error).HResult;
			if (RepeatedEventLog.ShouldWrite(DeviceRecoveryAttempts))
			{
				string detail = DeviceRecoveryAttempts == 1 ? error.ToString() : error.Message;
				AppLogger.Log($"The graphics device is still away ({DeviceRecoveryAttempts} tries): {detail}");
			}
		}
	}

	public void RefreshDisplayAdapter()
	{
		if (CompositionRenderer.GetPreferredAdapterChange() is not { } reason)
			return;
		try
		{
			CompositionRenderer.SwitchAdapter(reason);
			Renderer.ResetGlassSurfaceShader();
		}
		catch (Exception error)
		{
			AppLogger.Log("Graphics: the island could not move to its screen's chip yet: " + error.Message);
		}
		NeedsRedraw = true;
	}
}
