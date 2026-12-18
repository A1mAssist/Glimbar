using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Windowing;

internal sealed class ChromaWindowSurface
{
	private const int MaxSoftwarePixels = 700_000;
	private const int OffscreenLeft = -8000;
	private const double MinSoftwareFrameSeconds = 1.0 / 15;
	private const int AnimationCheckIntervalMs = 1000;

	private readonly Border _hostBorder;
	private readonly ChromaFinish _finish;
	private readonly Window _window;
	private readonly DispatcherTimer _renderTimer;
	private readonly Rectangle _overlayRectangle;
	private readonly Func<nint, bool> _isWindowHitTestable;
	private readonly ChromaShaderService _shaders;
	private ChromaShaderEffect? _shaderEffect;
	private ChromaSurfaceFrame? _surfaceFrame;
	private (int Width, int Height, double Radius, double Scale) _surfaceSize;
	private long _lastAnimationCheckMs;
	private bool _isAnimating;
	private bool _disposed;

	public ChromaWindowSurface(Window window, Border hostBorder, Rectangle overlayRectangle, ChromaFinish finish,
		Func<nint, bool> isWindowHitTestable, ChromaShaderService shaders)
	{
		_window = window;
		_hostBorder = hostBorder;
		_overlayRectangle = overlayRectangle;
		_finish = finish;
		_isWindowHitTestable = isWindowHitTestable;
		_shaders = shaders;
		_renderTimer = new DispatcherTimer(DispatcherPriority.Render, hostBorder.Dispatcher);
		_renderTimer.Tick += OnRenderTick;
		window.IsVisibleChanged += OnVisibilityChanged;
		window.StateChanged += OnWindowChanged;
		window.LocationChanged += OnWindowChanged;
		window.Closed += OnClosed;
		_shaders.PixelShaderFailed += OnShaderFailed;
	}

	public void UpdateSurface(ImageBrush imageBrush, int width, int height, double radius, double scale)
	{
		_surfaceSize = (width, height, radius, scale);
		_surfaceFrame?.Dispose();
		_surfaceFrame = null;
		if (CanUsePixelShader())
		{
			_shaderEffect ??= _shaders.Create(_finish);
			if (_shaderEffect != null)
			{
				_shaderEffect.UpdateShaderParameters(width, height, radius, scale);
				_shaderEffect.Time = IslandClock.GetAnimationSeconds();
				double corner = _hostBorder.CornerRadius.TopLeft;
				double innerRadius = corner > 0 ? Math.Max(0, corner - _hostBorder.BorderThickness.Left) : 0;
				_overlayRectangle.Fill = imageBrush;
				_overlayRectangle.RadiusX = innerRadius;
				_overlayRectangle.RadiusY = innerRadius;
				_overlayRectangle.Effect = _shaderEffect;
			}
		}
		else
		{
			ClearShader();
		}
		UpdateAnimationState();
	}

	public static Rectangle CreateOverlayRectangle(Border hostBorder)
	{
		var overlay = new Rectangle { IsHitTestVisible = false, SnapsToDevicePixels = true };
		var layers = new Grid { Children = { overlay } };
		if (hostBorder.Child is UIElement content)
		{
			hostBorder.Child = null;
			layers.Children.Add(content);
		}
		hostBorder.Child = layers;
		return overlay;
	}

	private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args) => UpdateAnimationState();

	private void OnWindowChanged(object? sender, EventArgs args) => UpdateAnimationState();

	private void OnClosed(object? sender, EventArgs args)
	{
		Dispose();
	}

	public void Dispose()
	{
		if (_disposed)
		{
			return;
		}
		_disposed = true;
		_renderTimer.Stop();
		_renderTimer.Tick -= OnRenderTick;
		_surfaceFrame?.Dispose();
		_surfaceFrame = null;
		_shaderEffect = null;
		_overlayRectangle.Effect = null;
		_overlayRectangle.Fill = null;
		_shaders.PixelShaderFailed -= OnShaderFailed;
		_window.IsVisibleChanged -= OnVisibilityChanged;
		_window.StateChanged -= OnWindowChanged;
		_window.LocationChanged -= OnWindowChanged;
		_window.Closed -= OnClosed;
	}

	private bool CanUsePixelShader() =>
		!_window.AllowsTransparency && RenderOptions.ProcessRenderMode != RenderMode.SoftwareOnly &&
		(RenderCapability.Tier >> 16) != 0 &&
		(PresentationSource.FromVisual(_hostBorder) as HwndSource)?.CompositionTarget?.RenderMode == RenderMode.Default;

	private void OnShaderFailed()
	{
		if (_disposed)
		{
			return;
		}
		if (!_hostBorder.Dispatcher.CheckAccess())
		{
			_hostBorder.Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(OnShaderFailed));
			return;
		}
		ClearShader();
		UpdateAnimationState();
	}

	private void ClearShader()
	{
		_shaderEffect = null;
		_overlayRectangle.Effect = null;
		_overlayRectangle.Fill = null;
	}

	private bool CanAnimate => _shaderEffect != null ||
		(long)_surfaceSize.Width * _surfaceSize.Height is > 0 and <= MaxSoftwarePixels;

	private double FrameIntervalSeconds => _shaderEffect == null
		? Math.Max(MinSoftwareFrameSeconds, IslandClock.FrameIntervalSeconds)
		: IslandClock.FrameIntervalSeconds;

	private void UpdateAnimationState()
	{
		if (_disposed || !_window.IsVisible || _window.WindowState == WindowState.Minimized || !CanAnimate ||
			!Win32NativeApi.GetWindowRect(new WindowInteropHelper(_window).Handle, out NativeRect bounds) || bounds.Left <= OffscreenLeft)
		{
			_renderTimer.Stop();
		}
		else if (!_renderTimer.IsEnabled)
		{
			_lastAnimationCheckMs = 0;
			_renderTimer.Interval = TimeSpan.FromSeconds(FrameIntervalSeconds);
			_renderTimer.Start();
		}
	}

	private void OnRenderTick(object? sender, EventArgs args)
	{
		long now = Environment.TickCount64;
		if (now - _lastAnimationCheckMs >= AnimationCheckIntervalMs)
		{
			_lastAnimationCheckMs = now;
			_isAnimating = !IslandClock.IsPaused() && !SystemActionService.IsSessionLocked() &&
				!_isWindowHitTestable(new WindowInteropHelper(_window).Handle);
			TimeSpan interval = _isAnimating
				? TimeSpan.FromSeconds(FrameIntervalSeconds)
				: TimeSpan.FromMilliseconds(AnimationCheckIntervalMs);
			if (_renderTimer.Interval != interval)
			{
				_renderTimer.Interval = interval;
			}
		}
		if (!_isAnimating)
		{
			return;
		}
		if (_shaderEffect != null)
		{
			_shaderEffect.Time = IslandClock.GetAnimationSeconds();
			return;
		}
		_surfaceFrame ??= ChromaSurfaceFrame.Create(_hostBorder, _finish, _surfaceSize);
		_surfaceFrame?.QueueNextFrame();
	}

	public sealed class ChromaSurfaceFrame : IDisposable
	{
		private readonly ChromaFinish _finish;
		private readonly (int Width, int Height, double Radius, double Scale) _size;
		private readonly Dispatcher _dispatcher;
		private readonly WriteableBitmap _bitmap;
		private readonly byte[] _pixels;
		private readonly ChromaCpuRasterizer _rasterizer = new();
		private readonly Action _presentAction;
		private readonly object _gate = new();
		private readonly int _pixelBlockSize;
		private readonly int _bufferWidth;
		private readonly int _bufferHeight;
		private GCHandle _pinnedPixels;
		private bool _readyForNextFrame;
		private bool _rendering;
		private bool _disposed;
		private bool _resourcesDisposed;

		private ChromaSurfaceFrame(Border hostBorder, ChromaFinish finish,
			(int Width, int Height, double Radius, double Scale) size, byte[] rimPixels)
		{
			_finish = finish;
			_size = size;
			_dispatcher = hostBorder.Dispatcher;
			_pixelBlockSize = Math.Max(2, (int)Math.Round(size.Scale * 2));
			_bufferWidth = (size.Width + _pixelBlockSize - 1) / _pixelBlockSize;
			_bufferHeight = (size.Height + _pixelBlockSize - 1) / _pixelBlockSize;
			_pixels = new byte[_bufferWidth * _bufferHeight * 4];
			_presentAction = PresentFrame;
			_pinnedPixels = GCHandle.Alloc(_pixels, GCHandleType.Pinned);
			_bitmap = new WriteableBitmap(_bufferWidth, _bufferHeight, 96, 96, PixelFormats.Pbgra32, null);
			RenderFrame();
			PresentFrame();

			// Keep the rim at full resolution and crop the rounded-up flow buffer to the same viewbox.
			var rim = BitmapSource.Create(size.Width, size.Height, 96, 96, PixelFormats.Pbgra32, null, rimPixels, size.Width * 4);
			rim.Freeze();
			var bounds = new Rect(0, 0, size.Width, size.Height);
			var flowBounds = new Rect(0, 0, _bufferWidth * _pixelBlockSize, _bufferHeight * _pixelBlockSize);
			var layers = new DrawingGroup();
			layers.Children.Add(new ImageDrawing(_bitmap, flowBounds));
			layers.Children.Add(new ImageDrawing(rim, bounds));
			hostBorder.Background = new DrawingBrush(layers)
			{
				Stretch = Stretch.Fill,
				ViewboxUnits = BrushMappingMode.Absolute,
				Viewbox = bounds
			};
		}

		public static ChromaSurfaceFrame? Create(Border hostBorder, ChromaFinish finish,
			(int Width, int Height, double Radius, double Scale) size)
		{
			byte[]? rim = ChromaShader.RenderRimPixels(finish, SKRect.Create(size.Width, size.Height),
				size.Width, size.Height, (float)size.Radius, (float)size.Scale);
			return rim == null ? null : new ChromaSurfaceFrame(hostBorder, finish, size, rim);
		}

		public void QueueNextFrame()
		{
			lock (_gate)
			{
				if (_disposed || !_readyForNextFrame)
				{
					return;
				}
				_readyForNextFrame = false;
				_rendering = true;
			}
			ThreadPool.UnsafeQueueUserWorkItem(static state => ((ChromaSurfaceFrame)state!).RenderNextFrame(), this, preferLocal: false);
		}

		public void Dispose()
		{
			bool releaseNow;
			lock (_gate)
			{
				if (_disposed)
				{
					return;
				}
				_disposed = true;
				_readyForNextFrame = false;
				releaseNow = !_rendering;
			}
			if (releaseNow)
			{
				DisposeResources();
			}
		}

		private void RenderNextFrame()
		{
			bool rendered;
			bool disposedBeforeRender = false;
			try
			{
				lock (_gate)
				{
					if (_disposed)
					{
						_rendering = false;
						disposedBeforeRender = true;
					}
				}
				if (disposedBeforeRender)
				{
					DisposeResources();
					return;
				}
				// Only presentation releases the shared buffer. A failed render keeps the last frame until resize.
				rendered = RenderFrame();
			}
			catch (Exception exception)
			{
				rendered = false;
				AppLogger.Log($"Chroma window surface: {exception.Message}");
			}
			bool releaseAfterRender;
			lock (_gate)
			{
				_rendering = false;
				releaseAfterRender = _disposed;
			}
			if (releaseAfterRender)
			{
				DisposeResources();
				return;
			}
			if (rendered)
			{
				try
				{
					_dispatcher.BeginInvoke(DispatcherPriority.Render, _presentAction);
				}
				catch (Exception exception)
				{
					AppLogger.Log($"Chroma window surface: {exception.Message}");
				}
			}
		}

		private bool RenderFrame()
		{
			if (!_pinnedPixels.IsAllocated)
			{
				return false;
			}
			SKRect bounds = SKRect.Create(_size.Width, _size.Height);
			float scale = (float)_size.Scale;
			_rasterizer.RenderOpaque(_finish, bounds, (float)_size.Radius, scale,
				ChromaShader.GetRimWidth(bounds, scale), 0f, 0f, IslandSide.Top, ChromaPart.Flow,
				IslandClock.GetAnimationSeconds(), 0f, 0f, _pixelBlockSize, _bufferWidth, _bufferHeight,
				_pinnedPixels.AddrOfPinnedObject(), _bufferWidth * 4);
			return true;
		}

		private void PresentFrame()
		{
			if (_disposed)
			{
				return;
			}
			_bitmap.WritePixels(new Int32Rect(0, 0, _bufferWidth, _bufferHeight), _pixels, _bufferWidth * 4, 0);
			_readyForNextFrame = true;
		}

		private void DisposeResources()
		{
			lock (_gate)
			{
				if (_resourcesDisposed)
				{
					return;
				}
				_resourcesDisposed = true;
			}
			if (_pinnedPixels.IsAllocated)
			{
				_pinnedPixels.Free();
				_pinnedPixels = default;
			}
		}
	}
}
