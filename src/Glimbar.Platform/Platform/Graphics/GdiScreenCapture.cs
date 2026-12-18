using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Platform.Graphics;

internal sealed class GdiScreenCapture : IDisposable
{
	private const uint SourceCopy = 0x00CC0020;
	private GdiCaptureBuffer? _buffer;
	private ulong _lastFingerprint;

	public double LastCaptureSeconds { get; private set; }

	public GlassBackdrop? CaptureGlassBackdrop((int X, int Y, int W, int H) region, float blurSigma, float scale)
	{
		long start = ScreenCaptureService.GetTimestamp();
		try
		{
			return CaptureRegion(region, blurSigma, scale);
		}
		finally
		{
			LastCaptureSeconds = (double)(ScreenCaptureService.GetTimestamp() - start) / Stopwatch.Frequency;
		}
	}

	private GlassBackdrop? CaptureRegion((int X, int Y, int W, int H) region, float blurSigma, float scale)
	{
		if (region.W < 2 || region.H < 2)
		{
			return null;
		}
		nint screenDc = GetDC(0);
		if (screenDc == 0)
		{
			return null;
		}
		try
		{
			if (_buffer == null || _buffer.Frame.Width != region.W || _buffer.Frame.Height != region.H)
			{
				DisposeNativeResources();
				_buffer = GdiCaptureBuffer.Create(region.W, region.H, screenDc);
				InvalidateFrameFingerprint();
			}
			if (_buffer == null || !_buffer.TryDraw(dc => BitBlt(dc, 0, 0, region.W, region.H, screenDc, region.X, region.Y, SourceCopy)))
			{
				return null;
			}
		}
		finally
		{
			ReleaseDC(0, screenDc);
		}
		BgraFrame frame = _buffer.Frame;
		ulong fingerprint = frame.ComputeSampledFrameFingerprint() ^ (uint)region.X ^ ((ulong)(uint)region.Y << 32);
		if (fingerprint == _lastFingerprint)
		{
			return null;
		}
		_lastFingerprint = fingerprint;
		using var image = frame.WrapOpaquePixels();
		return BackdropBlur.Create(image, new SKPointI(region.X, region.Y), frame.MeasureAverageLuminance(),
			blurSigma, scale, frame.MeasureBlackPixelRatio());
	}

	public void InvalidateFrameFingerprint() => _lastFingerprint = 0;

	public void DisposeNativeResources()
	{
		_buffer?.Dispose();
		_buffer = null;
	}

	public void Dispose() => DisposeNativeResources();

	[DllImport("user32.dll", EntryPoint = "GetDC")]
	private static extern nint GetDC(nint hwnd);

	[DllImport("user32.dll", EntryPoint = "ReleaseDC")]
	private static extern int ReleaseDC(nint hwnd, nint hdc);

	[DllImport("gdi32.dll", EntryPoint = "BitBlt")]
	private static extern bool BitBlt(nint destDc, int x, int y, int width, int height, nint sourceDc, int sourceX, int sourceY, uint rop);
}
