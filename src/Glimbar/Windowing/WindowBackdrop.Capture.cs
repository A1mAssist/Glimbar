using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Rendering;
using SkiaSharp;

namespace Glimbar.Windowing;

internal sealed partial class WindowBackdrop
{
	private const int MaxCaptureDimension = 8192;

	private void CaptureFrame()
	{
		int generation = _generation;
		if (_isDisposed || _isPaused)
		{
			return;
		}

		// Keep the source image alive until Skia has finished reading it on the capture thread.
		using CapturedFrame frame = _captureRegion.AcquireFrame();
		if (frame.Backdrop is not { } backdrop)
		{
			return;
		}
		Picture? picture = _useLiquidGlass
			? CaptureLiquidGlassFrame(backdrop, generation)
			: CaptureTintedFrame(backdrop, generation);
		if (picture != null && !_isDisposed && !_isPaused && generation == _generation)
		{
			QueuePicture(picture);
		}
	}

	private byte[] TakePixelBuffer(int bytes)
	{
		byte[]? buffer = Interlocked.Exchange(ref _recycleBuffer, null);
		return buffer?.Length == bytes ? buffer : new byte[bytes];
	}

	private Picture? CaptureTintedFrame(GlassBackdrop backdrop, int generation)
	{
		SKImage image = backdrop.Image;
		byte[] buffer = TakePixelBuffer(checked(image.Width * image.Height * 4));
		var tint = new SKColor(_tintColor.R, _tintColor.G, _tintColor.B);
		if (!TryTint(backdrop, TryGetTargetRect(out var bounds) ? bounds : null, tint, _isCompact, buffer)) return null;
		var source = new PixelRect(backdrop.Origin.X, backdrop.Origin.Y,
			(int)Math.Round(image.Width / backdrop.Scale), (int)Math.Round(image.Height / backdrop.Scale));
		return new Picture(buffer, image.Width, image.Height, source, backdrop.Scale, generation);
	}

	internal static unsafe bool TryTint(GlassBackdrop backdrop, PixelRect? target, SKColor tint, bool compact, Span<byte> buffer)
	{
		SKImage image = backdrop.Image;
		var info = new SKImageInfo(image.Width, image.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
		if (buffer.Length < info.BytesSize) return false;
		fixed (byte* pixels = buffer)
		{
			// Copy once into WPF's format, replacing even transparent pixels in a recycled buffer.
			if (!image.ReadPixels(info, (nint)pixels, info.RowBytes)) return false;
			float luminance = target is { } bounds
				? EstimateLuminance(backdrop, bounds, MemoryMarshal.Cast<byte, uint>(buffer))
				: backdrop.Luminance;
			float opacity = compact
				? Math.Clamp(0.36f + 0.34f * luminance, 0.36f, 0.70f)
				: Math.Clamp(0.58f + 0.32f * luminance, 0.58f, 0.90f);
			using var surface = SKSurface.Create(info, (nint)pixels, info.RowBytes);
			if (surface == null) return false;
			surface.Canvas.DrawColor(tint.WithAlpha((byte)(255 * opacity)), SKBlendMode.SrcOver);
			surface.Canvas.Flush();
			return true;
		}
	}

	private unsafe Picture? CaptureLiquidGlassFrame(GlassBackdrop backdrop, int generation)
	{
		if (!TryGetCaptureBounds(out PixelRect bounds, out float scale))
		{
			return null;
		}
		var info = new SKImageInfo(bounds.Width, bounds.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
		byte[] buffer = TakePixelBuffer(info.BytesSize);
		fixed (byte* pixels = buffer)
		{
			using var surface = SKSurface.Create(info, (nint)pixels, info.RowBytes);
			if (surface == null)
			{
				return null;
			}
			surface.Canvas.Clear(SKColors.Transparent);
			var tint = new SKColor(_tintColor.R, _tintColor.G, _tintColor.B);
			var origin = new SKPointI(bounds.Left, bounds.Top);
			if (!LiquidGlassShader.TryDrawTintedLens(surface.Canvas, SKRect.Create(bounds.Width, bounds.Height),
				(float)(_cornerRadius * scale), scale, backdrop, tint, origin))
			{
				return null;
			}
			if (_showGarland())
			{
				DrawGarland(surface.Canvas, bounds, scale);
			}
			surface.Canvas.Flush();
		}
		return new Picture(buffer, info.Width, info.Height, bounds, 1f, generation);
	}

	private void DrawGarland(SKCanvas canvas, PixelRect rect, float scale)
	{
		float radius = (float)_cornerRadius;
		var bounds = SKRect.Create(rect.Width / scale, rect.Height / scale);
		canvas.Save();
		canvas.Scale(scale);
		using var roundedBounds = new SKRoundRect(bounds, radius);
		canvas.ClipRoundRect(roundedBounds, SKClipOperation.Intersect, antialias: true);
		LightGarlandPainter.DrawCornerSnowBanks(canvas, bounds, radius, 8f, 84f, 1f);
		canvas.Restore();
	}

	private bool TryGetCaptureBounds(out PixelRect rect, out float scale)
	{
		scale = 1;
		if (!TryGetTargetRect(out rect))
		{
			return false;
		}
		var center = new PixelPoint { X = rect.Left + rect.Width / 2, Y = rect.Top + rect.Height / 2 };
		nint monitor = Win32NativeApi.MonitorFromPoint(center, Win32NativeApi.MonitorDefaultToNearest);
		if (monitor != 0 && Win32NativeApi.GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 && dpi != 0)
		{
			scale = dpi / 96f;
		}
		rect = Inset(rect, (int)Math.Round(_inset * scale));
		return rect.Width is > 0 and <= MaxCaptureDimension && rect.Height is > 0 and <= MaxCaptureDimension;
	}

	private static float EstimateLuminance(GlassBackdrop backdrop, PixelRect bounds, ReadOnlySpan<uint> bgra)
	{
		int width = backdrop.Image.Width, height = backdrop.Image.Height;
		float scale = backdrop.Scale;
		SKPointI origin = backdrop.Origin;
		if (bounds.Right <= origin.X || bounds.Bottom <= origin.Y ||
			bounds.Left >= origin.X + width / scale || bounds.Top >= origin.Y + height / scale)
		{
			return backdrop.Luminance;
		}

		int left = Math.Clamp((int)((bounds.Left - origin.X) * scale), 0, width - 1);
		int top = Math.Clamp((int)((bounds.Top - origin.Y) * scale), 0, height - 1);
		int right = Math.Clamp((int)((bounds.Right - origin.X) * scale), left + 1, width);
		int bottom = Math.Clamp((int)((bounds.Bottom - origin.Y) * scale), top + 1, height);
		int stepX = Math.Max(1, (right - left) / 24);
		int stepY = Math.Max(1, (bottom - top) / 16);
		double total = 0;
		int count = 0;
		for (int y = top; y < bottom; y += stepY)
		{
			for (int x = left; x < right; x += stepX)
			{
				uint pixel = bgra[y * width + x];
				SKColor color = pixel >> 24 == 255 ? (SKColor)pixel : SKPMColor.UnPreMultiply(pixel);
				total += (0.0722 * color.Blue + 0.7152 * color.Green + 0.2126 * color.Red) / 255;
				count++;
			}
		}
		return count == 0 ? backdrop.Luminance : (float)(total / count);
	}

	private void QueuePicture(Picture picture)
	{
		Picture? replaced = Interlocked.Exchange(ref _pendingPicture, picture);
		if (replaced != null)
		{
			Interlocked.CompareExchange(ref _recycleBuffer, replaced.Pixels, null);
		}
		if (Interlocked.Exchange(ref _frameUpdateScheduled, 1) == 0)
		{
			_window.Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(PresentPendingPicture));
		}
	}

	private void PresentPendingPicture()
	{
		// Reopen the slot first so a producer racing the exchange can always schedule another tick.
		Interlocked.Exchange(ref _frameUpdateScheduled, 0);
		Picture? picture = Interlocked.Exchange(ref _pendingPicture, null);
		if (picture == null || _isDisposed || _isPaused || picture.Generation != _generation)
		{
			return;
		}
		ApplyPicture(picture);
		Interlocked.CompareExchange(ref _recycleBuffer, picture.Pixels, null);
	}
}
