using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Graphics;

namespace Glimbar.Windowing;

internal sealed partial class WindowBackdrop
{
	public sealed record AimBox
	{
		public PixelRect Rect { get; set; }

		public AimBox(PixelRect rect)
		{
			Rect = rect;
		}

		public void Deconstruct(out PixelRect rect)
		{
			rect = Rect;
		}
	}

	public sealed record Picture
	{
		public byte[] Pixels { get; set; }

		public int Width { get; set; }

		public int Height { get; set; }

		public PixelRect Read { get; set; }

		public float Scale { get; set; }

		public int Generation { get; set; }

		public Picture(byte[] pixels, int width, int height, PixelRect read, float scale, int generation)
		{
			Pixels = pixels;
			Width = width;
			Height = height;
			Read = read;
			Scale = scale;
			Generation = generation;
		}

		public void Deconstruct(
			out byte[] pixels,
			out int width,
			out int height,
			out PixelRect read,
			out float scale,
			out int generation)
		{
			pixels = Pixels;
			width = Width;
			height = Height;
			read = Read;
			scale = Scale;
			generation = Generation;
		}
	}

	private const double CaptureFrameRate = 12;
	private const double IdleFrameRate = 3;
	private static readonly ConditionalWeakTable<Window, WindowBackdrop> Backdrops = new();

	// A swipe may start before the first frame, or outlive a move off the captured region.
	internal struct Interaction
	{
		private bool _active;
		internal bool HasImage { get; private set; }
		internal readonly bool Paused => _active && HasImage;

		internal bool UpdatePause(bool? active = null, bool? hasImage = null)
		{
			bool wasPaused = Paused;
			_active = active ?? _active;
			HasImage = hasImage ?? HasImage;
			return wasPaused != Paused;
		}
	}

	private readonly Window _window;
	private readonly Border _targetBorder;
	private readonly double _inset;
	private readonly Color _tintColor;
	private readonly WindowCaptureRegion _captureRegion;
	private readonly bool _isCompact;
	private readonly bool _useLiquidGlass;
	private readonly double _cornerRadius;
	private readonly Func<bool> _showGarland;

	private WriteableBitmap? _bitmap;
	private ImageBrush? _imageBrush;
	private SolidColorBrush? _fallbackBrush;
	private PixelRect _currentSourceRect;
	private float _sourceScale = 1f;
	private long _visibleSinceMs;
	private long _pinnedSinceMs;
	private Interaction _interaction;
	private volatile bool _isPaused;
	private Action? _onCaptureStopped;

	// The capture thread reads the target as one snapshot and publishes only the newest frame.
	private volatile nint _hwnd;
	private volatile AimBox? _aimBox;
	private volatile int _generation;
	private volatile bool _isDisposed;
	private int _frameUpdateScheduled;
	private Picture? _pendingPicture;
	private byte[]? _recycleBuffer;

	private WindowBackdrop(Window window, Border targetBorder, double inset, Color tintColor,
		bool isCompact, bool useLiquidGlass, double cornerRadius, Func<bool> showGarland)
	{
		_window = window;
		_targetBorder = targetBorder;
		_inset = inset;
		_tintColor = tintColor;
		_isCompact = isCompact;
		_useLiquidGlass = useLiquidGlass;
		_cornerRadius = cornerRadius;
		_showGarland = showGarland;
		_captureRegion = useLiquidGlass
			? new WindowCaptureRegion(64, IdleFrameRate)
			: new WindowCaptureRegion(0, IdleFrameRate, isCompact ? 3.5f : 16f, true, isCompact ? 0.5f : 0.25f);
	}

	// Keep the existing named arguments. The first flag enables capture, the second selects compact blur.
	public static void Attach(Window window, Border targetBorder, double inset, Color tintColor, bool isCompact, bool useLiquidGlass = false, Func<bool>? showGarland = null)
	{
		AttachCore(window, targetBorder, inset, tintColor, enabled: isCompact, compactBlur: useLiquidGlass, liquidRadius: null, showGarland);
	}

	public static void AttachWithCornerRadius(Window window, Border targetBorder, double inset, Color tintColor, bool isCompact, double cornerRadius, Func<bool>? showGarland = null)
	{
		AttachCore(window, targetBorder, inset, tintColor, enabled: isCompact, compactBlur: false, liquidRadius: cornerRadius, showGarland);
	}

	private static void AttachCore(Window window, Border targetBorder, double inset, Color tintColor,
		bool enabled, bool compactBlur, double? liquidRadius, Func<bool>? showGarland)
	{
		if (!enabled)
		{
			return;
		}
		try
		{
			var backdrop = new WindowBackdrop(window, targetBorder, inset, tintColor, compactBlur,
				liquidRadius.HasValue, liquidRadius.GetValueOrDefault(), showGarland ?? (() => false));
			Backdrops.AddOrUpdate(window, backdrop);
			window.SourceInitialized += backdrop.OnSourceInitialized;
			window.IsVisibleChanged += backdrop.OnVisibilityChanged;
			window.StateChanged += backdrop.OnWindowStateChanged;
			window.LocationChanged += backdrop.OnWindowBoundsChanged;
			window.SizeChanged += backdrop.OnWindowBoundsChanged;
			window.Closed += backdrop.OnClosed;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Window glass could not start, the card keeps the plain tint: " + exception.Message);
		}
	}

	private void OnSourceInitialized(object? sender, EventArgs args) => _hwnd = new WindowInteropHelper(_window).Handle;

	public static void SetInteractionPaused(Window window, bool paused)
	{
		if (!Backdrops.TryGetValue(window, out var backdrop) || backdrop._isDisposed || backdrop._isPaused) return;
		if (backdrop._interaction.UpdatePause(active: paused)) backdrop._captureRegion.SetCapturePaused(paused);
	}

	public static void PauseForDismissal(Window window)
	{
		if (!Backdrops.TryGetValue(window, out var backdrop) || backdrop._isDisposed) return;
		// Fade the existing brush without starting another full-screen capture on the way out.
		backdrop._isPaused = true;
		backdrop._captureRegion.SetCapturePaused(true);
	}

	private void OnWindowBoundsChanged(object? sender, EventArgs args) => UpdateBrush();

	private void OnClosed(object? sender, EventArgs args)
	{
		_isDisposed = true;
		_captureRegion.Dispose();
	}

	private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args)
	{
		UpdateCaptureVisibility();
	}

	private void OnWindowStateChanged(object? sender, EventArgs args)
	{
		UpdateCaptureVisibility();
	}

	private void UpdateCaptureVisibility()
	{
		if (_isDisposed)
		{
			return;
		}
		try
		{
			if (_hwnd == 0)
			{
				_hwnd = new WindowInteropHelper(_window).Handle;
			}
			if (_hwnd == 0 || _isPaused)
			{
				return;
			}
			bool capturing = _window.IsVisible && _window.WindowState != WindowState.Minimized;
			if (!capturing)
			{
				_generation++;
				_currentSourceRect = default;
				_visibleSinceMs = 0;
				ShowFallbackTint();
			}
			else if (_visibleSinceMs == 0)
			{
				_visibleSinceMs = Environment.TickCount64;
				_pinnedSinceMs = 0;
			}
			_captureRegion.UpdateCapture(_hwnd, capturing, CaptureFrameRate, CaptureFrame);
			if (_interaction.Paused) _captureRegion.SetCapturePaused(true);
		}
		catch (Exception exception)
		{
			HandleCaptureFailure(exception);
		}
	}

	private void HandleCaptureFailure(Exception error)
	{
		_isDisposed = true;
		AppLogger.Log("Window glass failed, the card keeps the plain tint: " + error.Message);
		InvokeCaptureStopped();
		try
		{
			_captureRegion.Dispose();
			ShowFallbackTint();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Window glass: " + exception.Message);
		}
	}

	private bool TryGetTargetRect(out PixelRect rect)
	{
		if (_aimBox is { } aim)
		{
			rect = aim.Rect;
			return true;
		}
		nint window = _hwnd;
		if (window != 0 && Win32NativeApi.GetWindowRect(window, out var bounds))
		{
			rect = new PixelRect(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
			return true;
		}
		rect = default;
		return false;
	}

	private static PixelRect Inset(PixelRect rect, int pixels) =>
		new(rect.Left + pixels, rect.Top + pixels, rect.Width - 2 * pixels, rect.Height - 2 * pixels);

	private void ApplyPicture(Picture picture)
	{
		if (!_window.IsVisible && _pinnedSinceMs == 0)
		{
			return;
		}
		int width = picture.Width;
		int height = picture.Height;
		if (_bitmap == null || _bitmap.PixelWidth != width || _bitmap.PixelHeight != height)
		{
			_bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Pbgra32, null);
			_imageBrush = new ImageBrush(_bitmap)
			{
				Stretch = Stretch.Fill,
				ViewboxUnits = BrushMappingMode.Absolute
			};
			RenderOptions.SetBitmapScalingMode(_imageBrush, BitmapScalingMode.LowQuality);
		}
		_bitmap.WritePixels(new Int32Rect(0, 0, width, height), picture.Pixels, width * 4, 0);
		_currentSourceRect = picture.Read;
		_sourceScale = picture.Scale;
		if (TaskbarActivator.LoopDebugEnabled && _useLiquidGlass && _hwnd != 0 &&
			Environment.TickCount64 - Math.Max(_pinnedSinceMs, _visibleSinceMs) < 900 &&
			Win32NativeApi.GetWindowRect(_hwnd, out var windowBounds))
		{
			PixelRect source = picture.Read;
			AppLogger.Log($"Window glass: '{_window.Title}' pane for ({source.Left},{source.Top}) {source.Width}x{source.Height}, the window at ({windowBounds.Left},{windowBounds.Top})");
		}
		UpdateBrush();
		if (WindowCaptureRegion.FreezeGlass)
		{
			_captureRegion.UpdateCapture(_hwnd, false, CaptureFrameRate, CaptureFrame);
		}
	}

	private void ShowFallbackTint()
	{
		if (_fallbackBrush == null)
		{
			_fallbackBrush = new SolidColorBrush(_tintColor);
			_fallbackBrush.Freeze();
		}
		if (_targetBorder.Background != _fallbackBrush)
		{
			_targetBorder.Background = _fallbackBrush;
		}
		if (_interaction.UpdatePause(hasImage: false) && _visibleSinceMs != 0 && !_isPaused && !_isDisposed)
			_captureRegion.SetCapturePaused(false);
	}

	private void UpdateBrush()
	{
		if (_isDisposed || _hwnd == 0 || !TryGetTargetRect(out var bounds))
		{
			return;
		}
		int inset = _inset == 0 ? 0 : (int)Math.Round(_inset * Win32NativeApi.GetDpiForWindow(_hwnd) / 96.0);
		PixelRect target = Inset(bounds, inset);
		if (target.Width <= 0 || target.Height <= 0)
		{
			return;
		}
		if (_imageBrush == null || PixelRectMath.GetCoverageRatio(target, _currentSourceRect) < 0.5)
		{
			ShowFallbackTint();
			return;
		}
		if (_useLiquidGlass && _bitmap != null)
		{
			_imageBrush.Viewbox = new Rect(0, 0, _bitmap.PixelWidth, _bitmap.PixelHeight);
		}
		else
		{
			PixelRect crop = PixelRectMath.ToRelativeBounds(target, _currentSourceRect);
			_imageBrush.Viewbox = new Rect(crop.Left * _sourceScale, crop.Top * _sourceScale,
				crop.Width * _sourceScale, crop.Height * _sourceScale);
		}
		if (_targetBorder.Background != _imageBrush)
		{
			_targetBorder.Background = _imageBrush;
		}
		if (_interaction.HasImage || (_visibleSinceMs == 0 && _pinnedSinceMs == 0))
		{
			return;
		}
		if (_interaction.UpdatePause(hasImage: true)) _captureRegion.SetCapturePaused(true);
		if (TaskbarActivator.LoopDebugEnabled)
		{
			AppLogger.Log(_visibleSinceMs != 0
				? $"Window glass: '{_window.Title}' wears its glass {Environment.TickCount64 - _visibleSinceMs} ms after it came up"
				: $"Window glass: '{_window.Title}' wears its glass {Environment.TickCount64 - _pinnedSinceMs} ms after the screen behind began to be read, before it shows");
		}
		InvokeCaptureStopped();
	}

	private void InvokeCaptureStopped()
	{
		Action? callbacks = _onCaptureStopped;
		_onCaptureStopped = null;
		callbacks?.Invoke();
	}

	private void ScheduleCompletion(int intervalMs, Action onDone, bool replace)
	{
		var timer = new DispatcherTimer(DispatcherPriority.Normal, _window.Dispatcher)
		{
			Interval = TimeSpan.FromMilliseconds(intervalMs)
		};
		// Both the first usable frame and the timeout complete on the window dispatcher.
		void Complete()
		{
			if (!timer.IsEnabled)
			{
				return;
			}
			timer.Stop();
			_onCaptureStopped -= Complete;
			onDone();
		}
		if (replace)
		{
			_onCaptureStopped = Complete;
		}
		else
		{
			_onCaptureStopped += Complete;
		}
		timer.Tick += (_, _) => Complete();
		timer.Start();
	}

	public static bool RefreshAfter(Window window, Action beforeRefresh, int intervalMs, Action onDone)
	{
		if (!Backdrops.TryGetValue(window, out var backdrop) || backdrop._isDisposed)
		{
			return false;
		}
		nint handle = new WindowInteropHelper(window).EnsureHandle();
		beforeRefresh();
		backdrop.ScheduleCompletion(intervalMs, onDone, replace: false);
		backdrop.StartCapture(handle, null);
		return true;
	}

	public static bool RefreshRegion(Window window, PixelRect rect, int intervalMs, Action onDone)
	{
		if (!Backdrops.TryGetValue(window, out var backdrop) || backdrop._isDisposed)
		{
			return false;
		}
		nint handle = new WindowInteropHelper(window).EnsureHandle();
		backdrop.ScheduleCompletion(intervalMs, onDone, replace: true);
		backdrop.StartCapture(handle, rect);
		return true;
	}

	private void StartCapture(nint handle, PixelRect? region)
	{
		try
		{
			_hwnd = handle;
			if (region is PixelRect rect)
			{
				_isPaused = false;
				AimAt(rect);
				_visibleSinceMs = 0;
				_interaction = default;
			}
			_pinnedSinceMs = Environment.TickCount64;
			_captureRegion.UpdateCapture(handle, true, CaptureFrameRate, CaptureFrame);
		}
		catch (Exception exception)
		{
			HandleCaptureFailure(exception);
		}
	}

	public static void Detach(Window window)
	{
		if (!Backdrops.TryGetValue(window, out var backdrop) || backdrop._isDisposed)
		{
			return;
		}
		backdrop._isPaused = true;
		backdrop.AimAt(null);
		backdrop._generation++;
		backdrop._currentSourceRect = default;
		backdrop._visibleSinceMs = 0;
		backdrop._pinnedSinceMs = 0;
		backdrop._interaction = default;
		backdrop._onCaptureStopped = null;
		backdrop._captureRegion.StopCapture();
		backdrop.UpdateBrush();
		backdrop._bitmap = null;
		backdrop._imageBrush = null;
		Interlocked.Exchange(ref backdrop._recycleBuffer, null);
		Interlocked.Exchange(ref backdrop._pendingPicture, null);
	}

	public static void Reattach(Window window)
	{
		if (Backdrops.TryGetValue(window, out var backdrop) && !backdrop._isDisposed)
		{
			backdrop._captureRegion.PrepareCaptureTarget(new WindowInteropHelper(window).Handle);
		}
	}

	public static void ClearRegion(Window window)
	{
		if (Backdrops.TryGetValue(window, out var backdrop) && !backdrop._isDisposed)
		{
			backdrop.AimAt(null);
			backdrop._visibleSinceMs = Environment.TickCount64;
			backdrop._pinnedSinceMs = 0;
			backdrop.UpdateBrush();
		}
	}

	public static void SetAimRegion(Window window, PixelRect rect)
	{
		if (Backdrops.TryGetValue(window, out var backdrop) && !backdrop._isDisposed)
		{
			backdrop.AimAt(rect);
		}
	}

	private void AimAt(PixelRect? target)
	{
		_aimBox = target is PixelRect rect ? new AimBox(rect) : null;
		_captureRegion.SetTargetBounds(target is PixelRect bounds ? (bounds.Left, bounds.Top, bounds.Width, bounds.Height) : null);
	}
}
