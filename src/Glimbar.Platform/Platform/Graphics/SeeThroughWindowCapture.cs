using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;
using SkiaSharp;
using Vortice.DXGI;
using Vortice.Direct3D11;
using Vortice.Mathematics;

namespace Glimbar.Platform.Graphics;

internal sealed class SeeThroughWindowCapture : IDisposable
{
	private const uint ExtendedFrameBoundsAttribute = 9u;

	private const int MaxWindowsPerCapture = 12;

	private const int StagingStripHeight = 64;

	private const int MaxSampleStep = 4;

	private nint _compositePixels;

	private (int W, int H) _compositeSize;

	private int _sampleStep = 1;

	private readonly StagingStrip<ID3D11Texture2D> _staging = new(static (width, height) =>
		WindowCaptureService.CaptureDevice.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm,
			(uint)width, (uint)height, 1u, 1u, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read)));

	internal sealed class StagingStrip<T>(Func<int, int, T> allocate) : IDisposable where T : class, IDisposable
	{
		private T? _texture;
		private (int Width, int Height, int Generation) _size;

		internal T Get(int width, int height, int generation)
		{
			if (_texture != null && _size.Generation == generation && _size.Width >= width && _size.Height >= height)
				return _texture;

			width = Math.Max(width, _size.Width);
			var next = allocate(width, height);
			var previous = _texture;
			_texture = next;
			_size = (width, height, generation);
			previous?.Dispose();
			return next;
		}

		public void Dispose()
		{
			_texture?.Dispose();
			_texture = null;
			_size = default;
		}
	}

	private ulong _lastFingerprint;
	private readonly Layer[] _lastLayers = new Layer[MaxWindowsPerCapture];
	private int _lastLayerCount;
	private (int X, int Y, int W, int H) _lastRegion;
	internal readonly record struct Layer(long Frame, int Left, int Top, int Right, int Bottom, bool Layered);

	internal bool CanReuseReadback((int, int, int, int) region, ReadOnlySpan<Layer> layers) =>
		_lastLayerCount > 0 && _lastRegion == region && layers.SequenceEqual(_lastLayers.AsSpan(0, _lastLayerCount));

	internal void RememberReadback((int, int, int, int) region, ReadOnlySpan<Layer> layers)
	{
		layers.CopyTo(_lastLayers);
		_lastLayerCount = layers.Length;
		_lastRegion = region;
	}

	private readonly WindowCaptureService.WindowCaptureSession?[] _sessions = new WindowCaptureService.WindowCaptureSession?[MaxWindowsPerCapture];
	private FirstFrame _firstFrame;
	public bool WaitingForFirstFrame { get; private set; }

	internal struct FirstFrame
	{
		private const int MaxRetries = 4;
		private int _attempts;
		public bool Retry { get; private set; }

		internal bool CanComposite(int active, int ready)
		{
			Retry = ready < active && _attempts < MaxRetries;
			if (Retry) _attempts++;
			// An empty buffer is not a black desktop. Never publish it, even after the retry budget.
			if (Retry || ready == 0) return false;
			_attempts = MaxRetries;
			return true;
		}
	}

	private readonly uint _currentProcessId = (uint)Environment.ProcessId;

	private readonly List<(nint Window, NativeRect Bounds, bool Layered)> _intersectingWindows = new List<(nint, NativeRect, bool)>();

	private readonly HashSet<nint> _opaqueLayeredWindows = new HashSet<nint>();

	public double CaptureDurationSeconds { get; private set; }

	private static readonly HashSet<nint> _loggedTransparentOverlays = new HashSet<nint>();

	public GlassBackdrop? CaptureGlassBackdrop((int X, int Y, int W, int H) region, float blurSigma, float scale)
	{
		long timestamp = Stopwatch.GetTimestamp();
		WaitingForFirstFrame = false;
		try
		{
			return CaptureRegion(region, blurSigma, scale);
		}
		finally
		{
			CaptureDurationSeconds = (double)(Stopwatch.GetTimestamp() - timestamp) / (double)Stopwatch.Frequency;
		}
	}

	private unsafe GlassBackdrop? CaptureRegion((int X, int Y, int W, int H) region, float blurSigma, float scale)
	{
		if (region.W < 2 || region.H < 2)
		{
			return null;
		}
		int sampleStep = Math.Clamp((int)MathF.Floor(1f / Math.Max(scale, 0.01f)), 1, MaxSampleStep);
		int width = (region.W + sampleStep - 1) / sampleStep;
		int height = (region.H + sampleStep - 1) / sampleStep;
		if (_compositeSize != (width, height) || _sampleStep != sampleStep)
		{
			AllocateCompositeBuffer(width, height, sampleStep);
		}
		CollectIntersectingWindows(region);
		if (_intersectingWindows.Count == 0) return null;
		Span<Layer> layers = stackalloc Layer[_intersectingWindows.Count];
		uint* compositePixels = (uint*)_compositePixels;
		lock (WindowCaptureService.CaptureLock)
		{
			try
			{
				// Start all the producers before polling: the first window can render while the others open.
				long now = WindowCaptureService.BeginWindowRead();
				int count = _intersectingWindows.Count;
				int active = 0, ready = 0;
				for (int i = count - 1; i >= 0; i--)
				{
					_sessions[i] = WindowCaptureService.GetSession(_intersectingWindows[i].Window, now);
					if (_sessions[i] != null) active++;
				}
				for (int i = 0; i < count; i++)
				{
					var session = _sessions[i];
					session?.Poll();
					if (session?.CurrentFrame == null) continue;
					var (_, b, layered) = _intersectingWindows[i];
					layers[ready++] = new Layer(session.FrameNumber, b.Left, b.Top, b.Right, b.Bottom, layered);
				}
				if (!_firstFrame.CanComposite(active, ready))
				{
					WaitingForFirstFrame = _firstFrame.Retry;
					return null;
				}
				// A shared WGC session may have been polled by another window. Compare the actual
				// frame numbers and stacking order before issuing any synchronous GPU readbacks.
				layers = layers[..ready];
				if (CanReuseReadback(region, layers)) return null;

				new Span<uint>(compositePixels, width * height).Fill(0xFF000000u);
				for (int index = count - 1; index >= 0; index--)
				{
					if (_sessions[index]?.CurrentFrame is not { } windowFrame) continue;
					var (hwnd, bounds, layered) = _intersectingWindows[index];
					bool coversRegion = CompositeWindowAndCheckFullCoverage(windowFrame.Texture, windowFrame.Width,
						windowFrame.Height, bounds, layered, region, compositePixels);
					if (layered && coversRegion) _opaqueLayeredWindows.Add(hwnd);
					else _opaqueLayeredWindows.Remove(hwnd);
				}
			}
			finally
			{
				Array.Clear(_sessions);
			}
		}
		var frame = new BgraFrame(_compositePixels, width * 4, width, height);
		ulong fingerprint = frame.ComputeSampledFrameFingerprint() ^ (uint)region.X ^ ((ulong)(uint)region.Y << 32);
		RememberReadback(region, layers);
		if (fingerprint == _lastFingerprint)
		{
			return null;
		}
		_lastFingerprint = fingerprint;
		using var image = frame.WrapOpaquePixels();
		float remainingScale = Math.Min(1f, scale * sampleStep);
		return BackdropBlur.Create(image, new SKPointI(region.X, region.Y), frame.MeasureAverageLuminance(),
			blurSigma / sampleStep, remainingScale, sampleStep: sampleStep);
	}

	private unsafe bool CompositeWindowAndCheckFullCoverage(ID3D11Texture2D texture, int textureWidth, int textureHeight,
		NativeRect windowBounds, bool layered, (int X, int Y, int W, int H) region, uint* compositePixels)
	{
		int left = Math.Max(region.X, windowBounds.Left);
		int top = Math.Max(region.Y, windowBounds.Top);
		int right = Math.Min(Math.Min(region.X + region.W, windowBounds.Right), windowBounds.Left + textureWidth);
		int bottom = Math.Min(Math.Min(region.Y + region.H, windowBounds.Bottom), windowBounds.Top + textureHeight);
		if (right <= left || bottom <= top)
		{
			return false;
		}
		bool fullyOpaque = left == region.X && top == region.Y && right == region.X + region.W && bottom == region.Y + region.H;
		int sampleStep = _sampleStep;
		int firstX = left + PositiveModulo(region.X - left, sampleStep);
		int firstY = top + PositiveModulo(region.Y - top, sampleStep);
		if (firstX >= right || firstY >= bottom)
		{
			return fullyOpaque;
		}
		int stripWidth = right - firstX;
		ID3D11DeviceContext context = WindowCaptureService.ImmediateContext;
		int stripHeight = StagingStripHeight - StagingStripHeight % sampleStep;
		var stagingTexture = _staging.Get(stripWidth, stripHeight, WindowCaptureService.DeviceGeneration);
		int sampleCount = (stripWidth + sampleStep - 1) / sampleStep;
		for (int stripTop = firstY; stripTop < bottom; stripTop += stripHeight)
		{
			int rows = Math.Min(stripHeight, bottom - stripTop);
			context.CopySubresourceRegion(stagingTexture, 0u, 0u, 0u, 0u, texture, 0u,
				new Box(firstX - windowBounds.Left, stripTop - windowBounds.Top, 0, right - windowBounds.Left, stripTop + rows - windowBounds.Top, 1));
			MappedSubresource mapped = context.Map(stagingTexture, 0u);
			try
			{
				for (int row = 0; row < rows; row += sampleStep)
				{
					uint* sourceRow = (uint*)(mapped.DataPointer + (nint)(row * mapped.RowPitch));
					uint* destinationRow = compositePixels + (long)((stripTop + row - region.Y) / sampleStep) * (long)_compositeSize.W + (firstX - region.X) / sampleStep;
					if (!layered)
					{
						for (int column = 0; column < sampleCount; column++)
						{
							destinationRow[column] = sourceRow[column * sampleStep] | 0xFF000000u;
						}
						continue;
					}
					for (int column = 0; column < sampleCount; column++)
					{
						uint pixel = sourceRow[column * sampleStep];
						uint alpha = pixel >> 24;
						if (alpha == 255)
						{
							destinationRow[column] = pixel;
							continue;
						}
						fullyOpaque = false;
						if (alpha != 0)
						{
							uint background = destinationRow[column];
							uint inverseAlpha = 255 - alpha;
							uint blue = (pixel & 0xFF) + ((background & 0xFF) * inverseAlpha + 127) / 255;
							uint green = ((pixel >> 8) & 0xFF) + (((background >> 8) & 0xFF) * inverseAlpha + 127) / 255;
							uint red = ((pixel >> 16) & 0xFF) + (((background >> 16) & 0xFF) * inverseAlpha + 127) / 255;
							destinationRow[column] = 0xFF000000u | (Math.Min(red, 255u) << 16) | (Math.Min(green, 255u) << 8) | Math.Min(blue, 255u);
						}
					}
				}
			}
			finally
			{
				context.Unmap(stagingTexture, 0u);
			}
		}
		return fullyOpaque;
	}

	private static int PositiveModulo(int value, int modulus)
	{
		return (value % modulus + modulus) % modulus;
	}

	private void CollectIntersectingWindows((int X, int Y, int W, int H) region)
	{
		_intersectingWindows.Clear();
		int left = region.X;
		int top = region.Y;
		int right = region.X + region.W;
		int bottom = region.Y + region.H;
		nint hwnd = Win32NativeApi.FindWindowEx(0, 0, null, null);
		while (hwnd != 0 && _intersectingWindows.Count < MaxWindowsPerCapture)
		{
			if (Win32NativeApi.IsWindowVisible(hwnd) && !Win32NativeApi.IsIconic(hwnd)
				&& GetWindowThreadProcessId(hwnd, out var processId) != 0 && processId != _currentProcessId
				&& (Win32NativeApi.DwmGetWindowAttribute(hwnd, 14u, out var cloaked, 4) != 0 || cloaked == 0)
				&& (DwmGetWindowAttribute(hwnd, ExtendedFrameBoundsAttribute, out var bounds, Marshal.SizeOf<NativeRect>()) == 0
					|| Win32NativeApi.GetWindowRect(hwnd, out bounds))
				&& bounds.Right > left && bounds.Left < right && bounds.Bottom > top && bounds.Top < bottom)
			{
				long extendedStyle = Win32NativeApi.GetWindowLongPtr(hwnd, -20);
				bool layered = (extendedStyle & 0x80000) != 0;
				if (!layered || !IsTransparentFullscreenOverlay(hwnd, extendedStyle, bounds))
				{
					_intersectingWindows.Add((hwnd, bounds, layered));
					if (bounds.Left <= left && bounds.Top <= top && bounds.Right >= right && bounds.Bottom >= bottom && (!layered || _opaqueLayeredWindows.Contains(hwnd)))
					{
						break;
					}
				}
			}
			hwnd = Win32NativeApi.FindWindowEx(0, hwnd, null, null);
		}
	}

	private static bool IsTransparentFullscreenOverlay(nint hwnd, long extendedStyle, NativeRect bounds)
	{
		if (!DwmWindowBounds.IsMonitorCoveringOverlay(hwnd, extendedStyle, bounds))
		{
			return false;
		}
		bool firstDetection;
		lock (_loggedTransparentOverlays)
		{
			firstDetection = _loggedTransparentOverlays.Add(hwnd);
		}
		if (firstDetection)
		{
			PlatformLog.Log($"Glass: looks through window 0x{hwnd:X}, a see-through overlay over the whole screen");
		}
		return true;
	}

	private unsafe void AllocateCompositeBuffer(int width, int height, int sampleStep)
	{
		FreeCompositeBuffer();
		_compositePixels = (nint)NativeMemory.Alloc((nuint)(width * height * 4));
		_compositeSize = (W: width, H: height);
		_sampleStep = sampleStep;
		ResetFrameFingerprint();
	}

	private unsafe void FreeCompositeBuffer()
	{
		if (_compositePixels != 0)
		{
			NativeMemory.Free((void*)_compositePixels);
		}
		_compositePixels = 0;
		_compositeSize = default;
	}

	public void ResetFrameFingerprint()
	{
		_lastFingerprint = 0uL;
		_lastLayerCount = 0;
	}

	public void ReleaseBuffers()
	{
		_firstFrame = default;
		FreeCompositeBuffer();
		lock (WindowCaptureService.CaptureLock)
		{
			_staging.Dispose();
		}
	}

	public void Dispose()
	{
		ReleaseBuffers();
	}

	[DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")]
	private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

	[DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
	private static extern int DwmGetWindowAttribute(nint hwnd, uint attribute, out NativeRect value, int valueSize);
}
