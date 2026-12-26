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
	private GlassBackdropUnderlay? _glassUnderlay;
	private readonly SKPath _glassRegionPath = new();
	private ScreenCaptureService? _glassCapture;
	private (int X, int Y, int W, int H)? _glassCrop;
	private bool _glassCropSet;
	private long _glassCaptureRetryAtMs;
	private int _glassCaptureFailures;
	private bool _glassCaptureWanted;
	private double _glassCaptureTargetFps;
	private bool _glassCapturePaused;
	private string _glassCaptureProfile = "";
	private bool _glassCaptureOnBattery;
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
	public void SetBackdropSuspended(bool suspended)
	{
		if (_suspendBackdrop == suspended)
			return;
		_suspendBackdrop = suspended;
		RefreshGlassCaptureState();
	}

	private void RefreshGlassCaptureState()
	{
		if (_glassCaptureWanted)
			UpdateGlassCapture(true, _glassCaptureTargetFps, _glassCapturePaused, _glassCaptureProfile, _glassCaptureOnBattery);
	}

	private static SKRect ToGlassPixels(SKRect bounds, float scale) =>
		new(bounds.Left * scale, bounds.Top * scale, bounds.Right * scale, bounds.Bottom * scale);

	private void EnsureGlassBackdropMode()
	{
		bool wants = GlassBackdropUnderlay.IsSupported && ThemePalette.UsesGlassBlur(Renderer.Theme.Name);
		if (wants && _glassUnderlay == null && Overlay.Handle != 0)
		{
			_glassUnderlay = GlassBackdropUnderlay.TryCreate(Overlay.Handle);
			if (_glassUnderlay != null)
			{
				_glassUnderlay.SetBounds(_leftPx, _topPx, _widthPx, _heightPx);
				_glassUnderlay.SyncCaptureExclusion(Overlay.Handle);
				Overlay.SetUnderlayWindow(_glassUnderlay.Handle);
				Renderer.NativeGlassBackdrop = true;
				AppLogger.Log("Glass: Windows draws the live blurred backdrop under the island");
			}
			else
			{
				Renderer.NativeGlassBackdrop = false;
			}
		}
		else if (!wants && _glassUnderlay != null)
		{
			Overlay.SetUnderlayWindow(0);
			_glassUnderlay.Dispose();
			_glassUnderlay = null;
			Renderer.NativeGlassBackdrop = false;
		}
	}

#pragma warning disable CS0618 // Reusing the region path avoids allocating on every animation frame.
	private void UpdateGlassUnderlayShape()
	{
		if (_glassUnderlay == null)
			return;
		var shape = Renderer.GetWindowShape();
		bool shown = !IsHidden && _overlayShown;
		SKPath? outline = shown && shape.MainActive ? shape.Outline : null;
		Span<GlassBackdropShape> shapes = stackalloc GlassBackdropShape[2];
		int count = 0;
		if (shown && shape.MainActive)
			shapes[count++] = outline is null ? shape.Main : GlassBackdropShape.RoundedRect(outline.Bounds, 0f, shape.Main.Opacity);
		if (shown && shape.CompanionActive)
		{
			shapes[count++] = shape.Companion;
			// A fading companion can briefly overlap the switch to an attached notch.
			if (outline is not null)
			{
				_glassRegionPath.Reset();
				_glassRegionPath.AddPath(outline);
				_glassRegionPath.AddRoundRect(shape.Companion.Bounds, shape.Companion.Radius, shape.Companion.Radius);
				outline = _glassRegionPath;
			}
		}
		_glassUnderlay.UpdateShapes(shapes[..count], outline);
	}
#pragma warning restore CS0618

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
			_glassCaptureWanted = false;
			_glassCaptureFailures = 0;
			_glassCaptureRetryAtMs = 0;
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
		_glassCaptureWanted = true;
		_glassCaptureTargetFps = targetFps;
		_glassCapturePaused = paused;
		_glassCaptureProfile = profile;
		_glassCaptureOnBattery = onBattery;
		if (_glassCapture == null)
		{
			long now = Environment.TickCount64;
			if (Overlay.Handle == 0 || now < _glassCaptureRetryAtMs)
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
				_glassCaptureFailures = 0;
				NeedsRedraw = true;
			}
			catch (Exception error)
			{
				_glassCaptureFailures++;
				int retryDelayMs = Math.Min(30_000, 1000 << Math.Min(_glassCaptureFailures - 1, 5));
				_glassCaptureRetryAtMs = now + retryDelayMs;
				if (_glassCaptureFailures == 1 || _glassCaptureFailures % 5 == 0)
					AppLogger.Log($"Liquid Glass could not start ({_glassCaptureFailures} tries), trying again in {retryDelayMs / 1000} s: {error.Message}");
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

	public void RetryGlassCaptureIfDue()
	{
		if (!_glassCaptureWanted || _glassCapture != null || Environment.TickCount64 < _glassCaptureRetryAtMs)
			return;
		UpdateGlassCapture(true, _glassCaptureTargetFps, _glassCapturePaused, _glassCaptureProfile, _glassCaptureOnBattery);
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
		bool stable = !_pointerOnSurface && !IsOpen && !PanelController.IsAnimating && !Renderer.NeedsRedraw &&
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
			if (_acrylic == null)
				FallbackFromAcrylic();
			try
			{
				if (_acrylic != null)
					UpdateAcrylicShape();
			}
			catch (Exception error)
			{
				AppLogger.Log("Acrylic could not follow the island, the island keeps the plain tint: " + error.Message);
				_acrylic?.Dispose();
				_acrylic = null;
				FallbackFromAcrylic();
			}
		}
		else
		{
			_acrylic?.Dispose();
			_acrylic = null;
		}
		NeedsRedraw = true;
	}

	private void FallbackFromAcrylic()
	{
		if (!Renderer.Theme.Acrylic)
			return;
		ThemePalette previous = Renderer.Theme;
		Renderer.Theme = new ThemePalette(ThemePalette.DefaultSurfaceKey, new SKColor(11, 11, 12),
			false, previous.Accent, previous.Edge);
	}

	private void UpdateAcrylicShape()
	{
		if (_acrylic == null)
			return;
		var shape = Renderer.GetWindowShape();
		// Windows 10 clips the entire foreground window, including opaque album artwork.
		bool region = _acrylic.ClipsWindow;
		_acrylic.UpdateShape(shape.Main.Bounds, shape.Main.Radius, shape.IsNotch,
			!IsHidden && (shape.MainActive || region), shape.Main.Opacity, Renderer.Side, shape.Outline);
		_acrylic.UpdateCompanionShape(shape.Companion.Bounds, shape.Companion.Radius,
			!IsHidden && (shape.CompanionActive || region), shape.Companion.Opacity);
		if (!_acrylic.IsHealthy)
		{
			_acrylic.Dispose();
			_acrylic = null;
			FallbackFromAcrylic();
			NeedsRedraw = true;
		}
	}

	public void RenderFrame(Action<SKCanvas> draw)
	{
		NeedsRedraw = false;
		EnsureGlassBackdropMode();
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
			UpdateGlassUnderlayShape();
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
