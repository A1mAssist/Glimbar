using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Common;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Core.Taskbar;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class TaskbarOverlayController
{
	private ScreenCaptureService? _backdropCapture;
	private GlassBackdropUnderlay? _glassUnderlay;
	private Action<SKCanvas>? _drawFrame;
	private (TaskbarScene Scene, TaskbarPointer Pointer, int RevealOffset) _drawState;
	private int _frameFailures;
	private bool _freezeBackdrop;
	private const float BackdropPaddingDip = 40f;
	private const long FullCaptureMilliseconds = 1000L;
	private long _fullCaptureUntil;
	private static readonly bool DumpGlassEnabled = Environment.GetEnvironmentVariable("GLIMBAR_TEST_BAR_GLASS_DUMP") == "1";
	private long _nextGlassDumpTick;
	private long _nextDeviceRecoveryTick;
	private int _deviceRecoveryFailures;
	private bool _compositionReveal = true;
	private bool _compositionRevealFailureLogged;
	private Matrix3x2 _appliedRevealTransform = Matrix3x2.Identity;
	private int _appliedRevealGeneration = -1;
	private bool _lastRenderSkippedForReveal;

	private void HandleBackdropChanged()
	{
		NeedsRedraw = true;
		_overlayWindow.PostWakeMessage();
	}

	public void RefreshCaptureExclusion()
	{
		CaptureExclusionState.ApplyWindowDisplayAffinity(_overlayWindow.Handle);
		_glassUnderlay?.SyncCaptureExclusion(_overlayWindow.Handle);
	}

	private void EnsureGlassBackdropMode()
	{
		bool wants = GlassBackdropUnderlay.IsSupported && ThemePalette.UsesGlassBlur(_taskbarRenderer.Theme.Name) && _overlayWindow.Handle != 0;
		if (wants && _glassUnderlay == null)
		{
			_glassUnderlay = GlassBackdropUnderlay.TryCreate(_overlayWindow.Handle);
			if (_glassUnderlay != null)
			{
				SyncGlassUnderlayBounds();
				_glassUnderlay.SyncCaptureExclusion(_overlayWindow.Handle);
				_overlayWindow.SetUnderlayWindow(_glassUnderlay.Handle);
				_taskbarRenderer.NativeGlassBackdrop = true;
				if (_backdropCapture != null)
				{
					_backdropCapture.Dispose();
					_backdropCapture = null;
					CaptureExclusionState.SetWindowExclusion(_overlayWindow.Handle, false);
				}
				AppLogger.Log("Taskbar glass: Windows draws the live blurred backdrop under the bar");
				NeedsRedraw = true;
			}
			else
			{
				_taskbarRenderer.NativeGlassBackdrop = false;
			}
		}
		else if (!wants && _glassUnderlay != null)
		{
			_overlayWindow.SetUnderlayWindow(0);
			_glassUnderlay.Dispose();
			_glassUnderlay = null;
			_taskbarRenderer.NativeGlassBackdrop = false;
			NeedsRedraw = true;
		}
	}

	private void SyncGlassUnderlayBounds()
	{
		_glassUnderlay?.SetBounds(_windowLeft, _windowTop, GetWindowWidthPixels(), GetWindowHeightPixels());
	}

	private (float Dx, float Dy) GetGlassRevealOffset()
	{
		int offset = _reveal.GetFadedHeight(GetRevealTravelPixels());
		if (_compositionReveal)
			return TaskbarRevealGeometry.GetTranslationPixels(offset, Edge);
		return _side switch
		{
			IslandSide.Left => (-offset, 0f),
			IslandSide.Right => (offset, 0f),
			_ => (0f, offset)
		};
	}

	private SKRect MapGlassRect(SKRect layout, float dx, float dy)
	{
		float dpi = DpiScale;
		return _side switch
		{
			IslandSide.Left => new SKRect(
				_overlayDepthPixels - layout.Bottom * dpi + dx, layout.Left * dpi + dy,
				_overlayDepthPixels - layout.Top * dpi + dx, layout.Right * dpi + dy),
			IslandSide.Right => new SKRect(
				layout.Top * dpi + dx, layout.Left * dpi + dy,
				layout.Bottom * dpi + dx, layout.Right * dpi + dy),
			_ => new SKRect(
				layout.Left * dpi + dx, layout.Top * dpi + dy,
				layout.Right * dpi + dx, layout.Bottom * dpi + dy)
		};
	}

	private SKRect MapGlassEllipse(float centerX, float centerY, float radiusX, float radiusY, float dx, float dy)
	{
		float dpi = DpiScale;
		float x = _side switch
		{
			IslandSide.Left => _overlayDepthPixels - centerY * dpi + dx,
			IslandSide.Right => centerY * dpi + dx,
			_ => centerX * dpi + dx
		};
		float y = _side is IslandSide.Left or IslandSide.Right ? centerX * dpi + dy : centerY * dpi + dy;
		float rx = (_side is IslandSide.Left or IslandSide.Right ? radiusY : radiusX) * dpi;
		float ry = (_side is IslandSide.Left or IslandSide.Right ? radiusX : radiusY) * dpi;
		return new SKRect(x - rx, y - ry, x + rx, y + ry);
	}

	private void UpdateGlassUnderlayShape()
	{
		if (_glassUnderlay == null)
			return;
		if (_waitingForFirstFrame || !IsVisibleOrRevealing())
		{
			_glassUnderlay.Hide();
			return;
		}
		var (dx, dy) = GetGlassRevealOffset();
		SKRect bar = GetBarBounds();
		Span<GlassBackdropShape> shapes = stackalloc GlassBackdropShape[4];
		int count = 0;
		float radiusDip = _taskbarRenderer.IsIslandStyle
			? MathF.Min(bar.Width, bar.Height) / 2f
			: TaskbarOverlayRenderer.CornerRadiusDip;
		shapes[count++] = GlassBackdropShape.RoundedRect(MapGlassRect(bar, dx, dy), radiusDip * DpiScale);
		if (!_taskbarRenderer.IsIslandStyle)
		{
			float flare = MathF.Min(TaskbarOverlayRenderer.FlareRadiusDip, bar.Height / 2f);
			if (flare > 0.05f)
			{
				shapes[count++] = GlassBackdropShape.Ellipse(MapGlassEllipse(bar.Left, bar.Bottom, flare, flare, dx, dy));
				shapes[count++] = GlassBackdropShape.Ellipse(MapGlassEllipse(bar.Right, bar.Bottom, flare, flare, dx, dy));
			}
		}
		if (GetDockSwell() is { } swell)
		{
			float peak = TaskbarOverlayRenderer.GetDockLift(swell, swell.Middle);
			if (peak > 0.05f)
			{
				float influence = TaskbarLayoutMetrics.GetInfluenceRadius(swell);
				float centerX = GetSlotOriginX() + swell.Middle;
				shapes[count++] = GlassBackdropShape.Ellipse(MapGlassEllipse(centerX, bar.Top, influence, peak, dx, dy));
			}
		}
		_glassUnderlay.UpdateShapes(shapes[..count]);
	}

	public void SetBackdropFrozen(bool frozen)
	{
		if (_freezeBackdrop != frozen)
		{
			_freezeBackdrop = frozen;
			if (_backdropCapture != null)
			{
				_backdropCapture.FreezeBackdrop = frozen;
			}
		}
	}

	public void UpdateBackdropCapture(bool enabled, double targetFps, string motionProfile = "", bool onBattery = false)
	{
		if (enabled && _backdropCapture == null)
		{
			ScreenCaptureService capture = new ScreenCaptureService(_windowLeft, _windowTop, GetWindowWidthPixels(), GetWindowHeightPixels());
			capture.UseVolumeBasedBlur = true;
			capture.SetPaused(!IsVisibleOrRevealing());
			capture.FreezeBackdrop = _freezeBackdrop;
			_backdropCapture = capture;
			_backdropCapture.BackdropChanged += HandleBackdropChanged;
			CaptureExclusionState.SetWindowExclusion(_overlayWindow.Handle, true);
		}
		else if (!enabled && _backdropCapture != null)
		{
			_backdropCapture.Dispose();
			_backdropCapture = null;
			CaptureExclusionState.SetWindowExclusion(_overlayWindow.Handle, false);
			NeedsRedraw = true;
		}
		if (_backdropCapture != null)
		{
			_backdropCapture.TargetFps = PerformanceBudget.ClampFrameInterval(targetFps, IsCaptureIdle(), motionProfile, onBattery);
			_backdropCapture.SetCrop(GetBackdropCrop());
		}
	}

	private bool IsCaptureIdle()
	{
		if (!_hidden && !HasPointerInteraction() && _pinDrag == null && _dragSettleKey == null &&
			_dragScaleSpring.IsSettled && _swellAmount < 0.001f && !_slotAnimation.IsMoving && !_dragReorderAnimation.IsMoving)
		{
			return Environment.TickCount64 >= _fullCaptureUntil;
		}
		return false;
	}

	private (int X, int Y, int W, int H)? GetBackdropCrop()
	{
		long tickCount = Environment.TickCount64;
		if (_slotAnimation.IsMoving)
		{
			_fullCaptureUntil = tickCount + FullCaptureMilliseconds;
		}
		if (tickCount < _fullCaptureUntil)
		{
			return null;
		}
		SKRect bounds = GetBarBounds();
		int blurPadding = (int)MathF.Ceiling(3f * DisplayColorFilter.BlurLook.Sigma);
		SKRectI crop = ToScreenBounds(new SKRect((int)(bounds.Left * DpiScale), (int)(bounds.Top * DpiScale), (int)MathF.Ceiling(bounds.Right * DpiScale), _overlayDepthPixels));
		return RectClip.ExpandAndClip((Left: crop.Left, Top: crop.Top, Right: crop.Right, Bottom: crop.Bottom), (X: _windowLeft, Y: _windowTop, W: GetWindowWidthPixels(), H: GetWindowHeightPixels()), (int)MathF.Ceiling(BackdropPaddingDip * DpiScale) + blurPadding, blurPadding + 2);
	}

	private void SaveGlassBackdrop(GlassBackdrop? backdrop)
	{
		if (!DumpGlassEnabled || !IsVertical() || Environment.TickCount64 < _nextGlassDumpTick)
		{
			return;
		}
		_nextGlassDumpTick = Environment.TickCount64 + 2000;
		try
		{
			string directory = Path.Combine(Path.GetTempPath(), "glimbar-bar-glass");
			Directory.CreateDirectory(directory);
			string timestamp = DateTime.Now.ToString("HHmmss", CultureInfo.InvariantCulture);
			if (backdrop is null)
			{
				AppLogger.Log("Taskbar glass dump: no picture");
				return;
			}
			using SKData png = backdrop.Image.Encode(SKEncodedImageFormat.Png, 90);
			File.WriteAllBytes(Path.Combine(directory, "glass-" + timestamp + ".png"), png.ToArray());
			AppLogger.Log($"Taskbar glass dump: {backdrop.Image.Width}x{backdrop.Image.Height} at {backdrop.Origin}, "
				+ $"luminance {backdrop.Luminance:0.00}, scale {backdrop.Scale:0.00}");
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar glass dump: " + exception.Message);
		}
	}

	public void RenderScene(TaskbarScene scene, string? label)
	{
		bool needsRedraw = NeedsRedraw;
		NeedsRedraw = false;
		EnsureGlassBackdropMode();
		if (!IsVisibleOrRevealing())
		{
			_glassUnderlay?.Hide();
			return;
		}
		if (!needsRedraw && !NeedsRenderAnimationFrame() && !_waitingForFirstFrame && _compositionReveal)
		{
			// Reveal movement lives on the composition visual; only a content change needs a new frame.
			ApplyRevealTransform();
			if (!NeedsRedraw)
			{
				UpdateGlassUnderlayShape();
				_lastRenderSkippedForReveal = true;
				return;
			}
		}
		_lastRenderSkippedForReveal = false;
		ApplyRevealTransform();
		NeedsRedraw = false;
		int revealOffset = _compositionReveal ? 0 : _reveal.GetFadedHeight(GetRevealTravelPixels());
		using CapturedFrame frame = _backdropCapture?.AcquireFrame() ?? default(CapturedFrame);
		_taskbarRenderer.Backdrop = frame.Backdrop;
		_taskbarRenderer.ScreenOrigin = new SKPointI(_windowLeft, _windowTop);
		SaveGlassBackdrop(frame.Backdrop);
		int hover = _hoveredSlotIndex >= 0 || _previewSlotIndex >= _layout.Slots.Count ? _hoveredSlotIndex : _previewSlotIndex;
		var offsets = _pinDrag?.GetOffsets(_layout);
		if (_dragReorderAnimation.GetOffsets(_layout) is { } shifted)
		{
			if (offsets == null) offsets = shifted;
			else foreach (var pair in shifted) offsets[pair.Key] = pair.Value;
		}
		int dragged = _pinDrag != null && _pressedSlotIndex >= 0 && _pressedSlotIndex < _layout.Slots.Count
			? _pressedSlotIndex : -1;
		Dictionary<int, float>? moved = offsets;
		float draggedScale = dragged >= 0 ? MathF.Max(1f, _dragScaleSpring.Position) : 1f;
		if (_pinDrag == null && _dragSettleKey is { Length: > 0 } settleKey)
		{
			for (int index = 0; index < _layout.Slots.Count; index++)
			{
				TaskbarSlot slot = _layout.Slots[index].Slot;
				if (slot.Kind != TaskbarSlotKind.App || slot.Key != settleKey) continue;
				dragged = index;
				moved ??= new Dictionary<int, float>();
				moved[index] = _layout.Slots[index].X;
				draggedScale = MathF.Max(1f, _dragScaleSpring.Position);
				break;
			}
		}
		DockSwell? dragSwell = dragged >= 0 && moved is not null && moved.TryGetValue(dragged, out float draggedX)
			? GetDragSwell(draggedX, _layout.Slots[dragged].Slot.Width, draggedScale)
			: null;
		var pointer = new TaskbarPointer(hover, _pressedSlotIndex, _pinDrag is { PullsOff: false } ? null : label, GetLabelX(offsets))
		{
			Dragged = dragged,
			Moved = moved,
			DraggedScale = draggedScale,
			Swell = GetDockSwell(),
			DragSwell = _pinDrag?.PullsOff == true ? null : dragSwell,
			PullsOff = _pinDrag?.PullsOff == true
		};
		if (_trayPreview is { } trayPreview)
		{
			var dragPoint = ScreenToLayout(trayPreview.ScreenPoint.X, trayPreview.ScreenPoint.Y);
			pointer.DragPoint = new SKPoint(dragPoint.X, dragPoint.Y);
			if (trayPreview.ShowGhost)
			{
				pointer.DraggedTrayKey = trayPreview.Id;
				pointer.TrayHideTarget = trayPreview.HideTarget;
			}
			if (trayPreview.OverBar && !trayPreview.HideTarget)
			{
				var trayOffsets = GetTrayDragOffsets(trayPreview.Id, trayPreview.BeforeKey);
				if (trayOffsets != null)
				{
					for (int index = 0; index < _layout.Slots.Count; index++)
						if (_layout.Slots[index].Slot.Kind == TaskbarSlotKind.Tray && _layout.Slots[index].Slot.Key == trayPreview.Id)
							pointer.DraggedTraySlot = index;
					pointer.Moved = trayOffsets;
					pointer.TrayInsertX = GetTrayInsertX(trayPreview.BeforeKey);
				}
				else
				{
					pointer.TrayInsertX = GetTrayInsertX(trayPreview.BeforeKey);
				}
			}
		}
		_lastFrameHadFileDrag = IsDraggingFiles();
		_lastFileDragPoint = _fileDropTarget?.DragPoint ?? default(NativePoint);
		_renderer.UseDisplayPixelGeometry = _taskbarRenderer.CanUseDisplayPixelGeometry();
		_taskbarRenderer.UseCpuChroma = _renderer.UsesSoftwareAdapter || D3D12CompositionRenderer.IsSoftwareRenderingForced();
		try
		{
			// RenderFrame invokes the draw callback synchronously or skips a busy frame.
			_drawState = (scene, pointer, revealOffset);
			_taskbarRenderer.SlotAnimation = _slotAnimation.IsMoving ? _slotAnimation : null;
			_taskbarRenderer.ReduceMotion = ReduceMotion;
			_renderer.RenderFrame(_drawFrame ??= DrawFrame);
			_frameFailures = 0;
			if (_renderer.LastFrameSkipped)
			{
				NeedsRedraw = true;
			}
			else
			{
				_lastRenderedScene = scene;
				if (_waitingForFirstFrame)
					ShowWindow();
			}
		}
		catch (Exception exception)
		{
			NeedsRedraw = true;
			if (_renderer.IsDeviceLost())
			{
				RecoverGraphicsDevice();
			}
			else if (++_frameFailures == 1)
			{
				AppLogger.Log("Taskbar frame failed, recovering: " + exception.Message);
			}
		}
		finally
		{
			_drawState = default;
			_taskbarRenderer.Backdrop = null;
			_taskbarRenderer.SlotAnimation = null;
			UpdateGlassUnderlayShape();
		}
	}

	private void DrawFrame(SKCanvas canvas)
	{
		var (scene, pointer, revealOffset) = _drawState;
		int saveCount = canvas.Save();
		try
		{
			if (revealOffset != 0)
			{
				canvas.Translate(_side switch
				{
					IslandSide.Left => -revealOffset,
					IslandSide.Right => revealOffset,
					_ => 0,
				}, IsVertical() ? 0 : revealOffset);
			}
			if (IsVertical())
			{
				if (_side == IslandSide.Left)
				{
					canvas.Translate(_overlayDepthPixels, 0f);
				}
				canvas.Concat(TaskbarOverlayRenderer.GetEdgeTransform(_side));
			}
			_taskbarRenderer.DrawTaskbar(canvas, DpiScale, GetLayoutWidth(), GetLayoutHeight(), scene, _layout, _slotAnimation.Width, pointer, clear: false);
		}
		finally
		{
			canvas.RestoreToCount(saveCount);
		}
	}

	private float GetLabelX(IReadOnlyDictionary<int, float>? offsets)
	{
		if (offsets != null && _pressedSlotIndex >= 0 && _pressedSlotIndex < _layout.Slots.Count &&
			offsets.TryGetValue(_pressedSlotIndex, out float offset))
		{
			return GetSlotOriginX() + offset + _layout.Slots[_pressedSlotIndex].Slot.Width / 2f;
		}
		if (ActiveFileDrag is { } drag)
		{
			return ScreenToLayout(drag.DragPoint.X, drag.DragPoint.Y).X;
		}
		if (_hoveredSlotIndex < 0 || _hoveredSlotIndex >= _layout.Slots.Count)
		{
			return 0f;
		}
		PlacedSlot placedSlot = _layout.Slots[_hoveredSlotIndex];
		float originX = TaskbarOverlayRenderer.GetSlotOriginX(GetLayoutWidth(), _layout, DpiScale);
		DockSwell? dockSwell = GetDockSwell();
		if (dockSwell is null)
		{
			return originX + placedSlot.X + placedSlot.Slot.Width / 2f;
		}
		return originX + dockSwell.Offsets[_hoveredSlotIndex] + dockSwell.Widths[_hoveredSlotIndex] / 2f;
	}

	private void RecoverGraphicsDevice()
	{
		long tickCount = Environment.TickCount64;
		if (tickCount < _nextDeviceRecoveryTick)
		{
			return;
		}
		_nextDeviceRecoveryTick = tickCount + 1000;
		try
		{
			_renderer.RecreateDevice();
			_compositionReveal = true;
			_appliedRevealGeneration = -1;
			_appliedRevealTransform = Matrix3x2.Identity;
			string text;
			if (_deviceRecoveryFailures <= 0)
			{
				text = "Taskbar: graphics device back";
			}
			else
			{
				text = $"Taskbar: graphics device back after {_deviceRecoveryFailures} failed tries";
			}
			AppLogger.Log(text);
			_deviceRecoveryFailures = 0;
		}
		catch (Exception exception)
		{
			if (_deviceRecoveryFailures++ % 30 == 0)
			{
				AppLogger.Log($"Taskbar graphics device not back yet ({_deviceRecoveryFailures} tries): " + exception.Message);
			}
		}
	}

	private void ApplyRevealTransform(bool force = false)
	{
		if (!_compositionReveal)
		{
			return;
		}
		int offset = _reveal.GetFadedHeight(GetRevealTravelPixels());
		var (dx, dy) = TaskbarRevealGeometry.GetTranslationPixels(offset, Edge);
		Matrix3x2 transform = dx == 0f && dy == 0f ? Matrix3x2.Identity : Matrix3x2.CreateTranslation(dx, dy);
		int generation = _renderer.DeviceGeneration;
		if (!force && generation == _appliedRevealGeneration && transform == _appliedRevealTransform)
		{
			return;
		}
		try
		{
			_renderer.IDCompositionVisual2.SetTransform(transform);
			_renderer.CommitComposition();
			_appliedRevealTransform = transform;
			_appliedRevealGeneration = generation;
			UpdateGlassUnderlayShape();
		}
		catch (Exception exception)
		{
			_compositionReveal = false;
			_appliedRevealTransform = Matrix3x2.Identity;
			_appliedRevealGeneration = -1;
			try
			{
				_renderer.IDCompositionVisual2.SetTransform(Matrix3x2.Identity);
				_renderer.CommitComposition();
			}
			catch
			{
				// Device recovery rebuilds the visual with an identity transform.
			}
			if (!_compositionRevealFailureLogged)
			{
				_compositionRevealFailureLogged = true;
				AppLogger.Log("Taskbar reveal: moving the bar with frames instead: " + exception.Message);
			}
			NeedsRedraw = true;
		}
	}

	public void CheckForAdapterChange()
	{
		if (_renderer.GetPreferredAdapterChange() is string adapter)
		{
			try
			{
				_renderer.SwitchAdapter(adapter);
			}
			catch (Exception exception)
			{
				AppLogger.Log("Graphics: the taskbar could not move to its screen's chip yet: " + exception.Message);
			}
			NeedsRedraw = true;
		}
	}

	public void SimulateDeviceLoss()
	{
		_renderer.SimulateDeviceLoss();
	}

	public bool TryRecoverLostDevice()
	{
		if (!_renderer.IsDeviceLost())
		{
			return false;
		}
		RecoverGraphicsDevice();
		NeedsRedraw = true;
		return true;
	}
}
