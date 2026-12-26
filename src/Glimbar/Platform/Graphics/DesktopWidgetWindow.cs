using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Glimbar.Windowing;
using Glimbar.Rendering;
using Glimbar.Scene;
using SkiaSharp;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;

namespace Glimbar.Platform.Windows;

internal abstract class DesktopWidgetWindow : IDisposable
{
	private readonly LiquidMorphService _liquidMorph;

	private const uint FenceTimeoutMs = 2000u;

	private const int MaxRebuildAttempts = 12;

	private const int RetryDelayMs = 500;

	private D3D12CompositionRenderer? _renderer;

	private readonly WindowCaptureRegion _backdrop = new WindowCaptureRegion();

	private GlassBackdropUnderlay? _glassUnderlay;

	private ThemePalette? _glassTheme;

	private NativeGlassSurfaceCache? _nativeGlass;
	private IslandGlassSurfaceCache? _capturedGlass;
	private bool _glassBoundsDirty;

	private bool _glassEnabled;

	private double _captureFps = 24.0;

	private NativeRect? _savedBounds;

	private NativeRect _anchor;

	private volatile bool _isOpen;

	private Action? _pendingReveal;

	private volatile bool _suspended;

	private bool _movingOrResizing;

	private bool _rebuildAfterMove;

	private bool _applyingBounds;

	private int _renderQueued;

	private int _drawFailures;

	private bool _drawing;

	private Timer? _renderRetry;

	private Timer? _rebuildRetry;

	protected GlimbarDrawerWindow? DrawerWindow { get; private set; }

	protected LiquidMorphService LiquidMorph => _liquidMorph;

	protected DesktopWidgetWindow(LiquidMorphService liquidMorph)
	{
		_liquidMorph = liquidMorph;
	}

	protected bool IsPointerOver { get; private set; }

	public event Action? Closed;

	public event Action<NativeRect>? BoundsChanged;

	protected abstract string WidgetName { get; }

	protected abstract int Width { get; }

	protected abstract int Height { get; }

	protected abstract int MinWidth { get; }

	protected abstract int MinHeight { get; }

	protected abstract float HeaderHeight { get; }

	protected abstract void Draw(SKCanvas canvas);

	protected abstract NativeRect Arrange(NativeRect anchor, double scale, NativeRect workArea);

	protected virtual float CornerRadius => 22f;

	private NativeRect GetWindowBounds()
	{
		if (DrawerWindow == null || !Win32NativeApi.GetWindowRect(DrawerWindow.Handle, out NativeRect result))
		{
			return default;
		}
		return result;
	}

	protected virtual bool OnPointerDown(PixelPoint? point)
	{
		return false;
	}

	protected virtual bool HandleClick(PixelPoint point)
	{
		return false;
	}

	protected virtual nint GetCursor(PixelPoint point)
	{
		return 0;
	}

	protected virtual void OnMouseWheel(PixelPoint point, int delta)
	{
	}

	protected virtual void OnOpened()
	{
	}

	protected virtual void OnClosed()
	{
	}

	protected virtual void OnFrameRendered()
	{
	}

	public void SetGlassEffect(bool enabled, double captureFps)
	{
		UiDispatcher.Post(() =>
		{
			_glassEnabled = enabled;
			_captureFps = captureFps;
			UpdateBackdrop();
			if (_isOpen)
			{
				RenderNow();
			}
		});
	}

	protected void SetGlassTheme(ThemePalette theme)
	{
		_glassTheme = theme;
		if (theme.Acrylic || !theme.Glass) _nativeGlass?.Reset();
	}

	private void UpdateBackdrop()
	{
		bool nativeRequested = _glassTheme is { Glass: true } && GlassBackdropUnderlay.IsSupported;
		bool capture = _glassEnabled && !nativeRequested && _isOpen && DrawerWindow != null;
		if (!capture) _capturedGlass?.ResetShader();
		_backdrop.UpdateCapture(DrawerWindow?.Handle ?? 0, capture, _captureFps, RequestRender);
	}

	protected void DrawWidgetBackground(SKCanvas canvas, SKRect bounds, float cornerRadius, SKColor backgroundColor, SKPaint paint)
	{
		if (_glassTheme is { Glass: true } theme && _glassUnderlay is { IsHealthy: true })
		{
			// The drawer paints in device pixels, including its rounded corners.
			if (!theme.Acrylic && (_nativeGlass ??= new()).TryDraw(canvas, null, bounds, cornerRadius,
				bounds, cornerRadius, (float)GetDpiScale(), theme.Pill, 0f, 0f, IslandSide.Top, 1f))
				return;
			backgroundColor = theme.Pill;
		}
		else if (_glassEnabled)
		{
			using CapturedFrame frame = _backdrop.AcquireFrame();
			if (frame.Backdrop is { } backdrop)
			{
				var cache = _capturedGlass ??= new();
				var shader = cache.GetOrCreateShader(backdrop, bounds, cornerRadius, (float)GetDpiScale(),
					backgroundColor, _backdrop.GetWindowScreenOrigin(), 0f, 0f, IslandSide.Top, 1f);
				if (shader != null)
				{
					if (cache.TryDrawSnapshot(canvas, null, bounds, cornerRadius)) return;
					cache.Paint.Shader = shader;
					try { canvas.DrawRoundRect(bounds, cornerRadius, cornerRadius, cache.Paint); }
					finally { cache.Paint.Shader = null; }
					return;
				}
			}
		}
		paint.Color = backgroundColor;
		canvas.DrawRoundRect(bounds, cornerRadius, cornerRadius, paint);
	}

	private void UpdateNativeGlassBackdrop()
	{
		if (_glassTheme is not { Glass: true } || !GlassBackdropUnderlay.IsSupported || DrawerWindow is not { } window)
		{
			ReleaseNativeGlassBackdrop();
			return;
		}
		if (!_isOpen || !window.IsVisible)
		{
			_glassUnderlay?.Hide();
			return;
		}
		if (_glassUnderlay == null)
		{
			_glassUnderlay = GlassBackdropUnderlay.TryCreate(window.Handle);
			if (_glassUnderlay == null)
				return;
			window.SetUnderlayWindow(_glassUnderlay.Handle);
			_glassUnderlay.SyncCaptureExclusion(window.Handle);
			_glassBoundsDirty = true;
		}
		if (_glassBoundsDirty)
		{
			if (!Win32NativeApi.GetWindowRect(window.Handle, out NativeRect bounds) || bounds.Width <= 0 || bounds.Height <= 0)
				return;
			_glassUnderlay.SetBounds(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
			_glassBoundsDirty = false;
		}
		float radius = (float)(CornerRadius * GetDpiScale());
		Span<GlassBackdropShape> shapes = [GlassBackdropShape.RoundedRect(SKRect.Create(window.Width, window.Height), radius)];
		_glassUnderlay.UpdateShapes(shapes);
	}

	private void ReleaseNativeGlassBackdrop()
	{
		if (_glassUnderlay == null)
			return;
		DrawerWindow?.SetUnderlayWindow(0);
		_glassUnderlay.Dispose();
		_glassUnderlay = null;
	}

	protected double GetDpiScale()
	{
		return (double)(DrawerWindow?.Dpi ?? 96) / 96.0;
	}

	public bool IsOpen()
	{
		return _isOpen;
	}

	public void SetInitialBounds(NativeRect? bounds)
	{
		UiDispatcher.Post(() =>
		{
			if (!_savedBounds.HasValue)
			{
				_savedBounds = bounds;
			}
		});
	}

	public void Toggle(NativeRect anchor)
	{
		if (_isOpen)
		{
			Close();
		}
		else
		{
			Open(anchor);
		}
	}

	public void Open(NativeRect anchor)
	{
		UiDispatcher.Post(() => OpenWidget(anchor));
	}

	private void OpenWidget(NativeRect anchor)
	{
		if (_movingOrResizing)
			return;

		if (_isOpen && DrawerWindow is { } current)
		{
			if (!current.IsVisible)
				current.SetVisible(true, false);
			RenderNow();
			return;
		}

		try
		{
			var window = EnsureWindow();
			_anchor = anchor;
			ArrangeWindow(anchor);
			if (window.IsVisible || _suspended)
				window.SetVisible(true, false);
			else
				BeginReveal();
			_isOpen = true;
			OnOpened();
			RenderNow();
		}
		catch (Exception exception)
		{
			PlatformLog.Log(WidgetName + " could not open: " + exception.Message);
			ReleaseWindow();
			_isOpen = false;
		}
		Closed?.Invoke();
	}

	private void BeginReveal()
	{
		Action? reveal = null;
		reveal = () =>
		{
			if (ReferenceEquals(_pendingReveal, reveal))
				_pendingReveal = null;
			if (_isOpen && DrawerWindow is { } window)
			{
				window.SetVisible(true, false);
				RenderNow();
			}
		};
		_pendingReveal = reveal;
		LiquidMorph.AnimateExpansion(GetWindowBounds(), CornerRadius * (float)GetDpiScale(), reveal);
	}

	public void Close()
	{
		UiDispatcher.Post(() =>
		{
			if (_isOpen)
			{
				_isOpen = false;
				UpdateNativeGlassBackdrop();
				if (_movingOrResizing)
				{
					DrawerWindow?.SetVisible(false);
				}
				else
				{
					GlimbarDrawerWindow? window = DrawerWindow;
					if (window != null && window.IsVisible && !_suspended)
					{
						LiquidMorph.AnimateCollapse(GetWindowBounds(), CornerRadius * (float)GetDpiScale());
					}
					else
					{
						Action? reveal = _pendingReveal;
						if (reveal != null)
						{
							LiquidMorph.CancelExpansion(reveal);
						}
					}
					_pendingReveal = null;
					ReleaseWindow();
					Closed?.Invoke();
				}
			}
		});
	}

	public void RequestRender()
	{
		if (!_isOpen || Interlocked.Exchange(ref _renderQueued, 1) == 1)
		{
			return;
		}
		UiDispatcher.Post(() =>
		{
			Volatile.Write(ref _renderQueued, 0);
			if (_isOpen)
			{
				RenderNow();
			}
		});
	}

	public void SetSuspended(bool suspended)
	{
		if (_suspended == suspended)
		{
			return;
		}
		_suspended = suspended;
		UiDispatcher.Post(() =>
		{
			if (!_movingOrResizing)
			{
				DrawerWindow?.SetClickThrough(_suspended);
			}
		});
	}

	private GlimbarDrawerWindow EnsureWindow()
	{
		if (DrawerWindow is { } existing)
			return existing;
		GlimbarDrawerWindow window = new GlimbarDrawerWindow();
		window.SetNoActivate(true);
		window.Create(0, 0, Width, Height);
		double scale = window.Dpi / 96.0;
		window.MinimumTrackSize = new PixelPoint
		{
			X = (int)((double)MinWidth * scale),
			Y = (int)((double)MinHeight * scale)
		};
		window.PaintRequested += RenderNow;
		window.Resized += OnWindowResized;
		window.MouseMoved += OnMouseMoved;
		window.Moved += () =>
		{
			_glassBoundsDirty = true;
			UpdateNativeGlassBackdrop();
			if (_glassEnabled)
			{
				_backdrop.BoostFrameRate = _movingOrResizing;
				RenderNow();
			}
		};
		window.LeftButtonChanged += OnLeftButtonChanged;
		window.MouseWheel += OnMouseWheel;
		window.LeftButtonDoubleClicked += OnHeaderDoubleClick;
		window.MouseLeft += OnMouseLeft;
		window.CloseRequested += Close;
		window.ResolveCursor = ResolveCursor;
		window.SetClickThrough(_suspended);
		DrawerWindow = window;
		try
		{
			_renderer = new D3D12CompositionRenderer { FenceTimeoutMs = DesktopWidgetWindow.FenceTimeoutMs };
			_renderer.Initialize(window.Handle, window.Width, window.Height);
			return window;
		}
		catch (Exception)
		{
			_renderer?.Dispose();
			_renderer = null;
			DrawerWindow = null;
			window.Dispose();
			throw;
		}
	}

	private void ReleaseWindow()
	{
		_renderRetry?.Dispose();
		_renderRetry = null;
		ReleaseNativeGlassBackdrop();
		_nativeGlass?.Dispose();
		_nativeGlass = null;
		_capturedGlass?.Dispose();
		_capturedGlass = null;
		_backdrop.UpdateCapture(0, false, 0.0, () =>
		{
		});
		_renderer?.Dispose();
		_renderer = null;
		DrawerWindow?.Dispose();
		DrawerWindow = null;
		IsPointerOver = false;
		OnClosed();
	}

	private void OnWindowResized(int width, int height)
	{
		_glassBoundsDirty = true;
		try
		{
			_renderer?.Resize(width, height);
			OnFrameRendered();
			RenderNow();
			if (!_applyingBounds && !_movingOrResizing)
			{
				SaveWindowBounds();
			}
		}
		catch (Exception exception)
		{
			PlatformLog.Log(WidgetName + " resize: " + exception.Message);
		}
	}

	protected void RenderNow()
	{
		if (_renderer == null || DrawerWindow == null || DrawerWindow.Width <= 0 || DrawerWindow.Height <= 0 || _drawing)
		{
			return;
		}
		_drawing = true;
		try
		{
			if (_glassEnabled)
			{
				UpdateBackdrop();
			}
			try
			{
				UpdateNativeGlassBackdrop();
			}
			catch (Exception backdropError)
			{
				PlatformLog.Log(WidgetName + " native glass: " + backdropError.Message);
				ReleaseNativeGlassBackdrop();
			}
			_renderer.RenderFrame(Draw, null);
			_drawFailures = 0;
		}
		catch (TimeoutException) when (!_renderer.IsDeviceLost())
		{
			_renderRetry?.Dispose();
			_renderRetry = new Timer(delegate
			{
				UiDispatcher.Post(() =>
				{
					if (_isOpen)
					{
						RenderNow();
					}
				});
			}, null, RetryDelayMs, Timeout.Infinite);
		}
		catch (Exception drawError)
		{
			if (_drawFailures++ == 0)
			{
				PlatformLog.Log(WidgetName + " draw: " + drawError.Message);
			}
			if (_renderer.IsDeviceLost() || _drawFailures >= 4)
			{
				RebuildRenderer();
			}
		}
		finally
		{
			_drawing = false;
		}
	}

	private void RebuildRenderer()
	{
		if (_movingOrResizing)
		{
			_rebuildAfterMove = true;
			if (DrawerWindow != null)
			{
				Win32NativeApi.PostMessage(DrawerWindow.Handle, 31u, 0, 0);
			}
			return;
		}
		if (DrawerWindow != null && Win32NativeApi.GetWindowRect(DrawerWindow.Handle, out NativeRect value) && value.Width > 0)
		{
			_savedBounds = value;
		}
		ReleaseWindow();
		_drawFailures = 0;
		ScheduleRebuild(1);
	}

	private void ScheduleRebuild(int attempt)
	{
		_rebuildRetry?.Dispose();
		if (attempt > MaxRebuildAttempts)
		{
			PlatformLog.Log(WidgetName + ": no graphics device came back; it stays closed.");
			_isOpen = false;
			Closed?.Invoke();
			return;
		}
		_rebuildRetry = new Timer(delegate
		{
			UiDispatcher.Post(() =>
			{
				if (!_isOpen || DrawerWindow != null)
				{
					return;
				}
				try
				{
					var window = EnsureWindow();
					ArrangeWindow(_anchor);
					window.SetVisible(true, false);
					RenderNow();
				}
				catch (Exception exception)
				{
					if (attempt == 1)
					{
						PlatformLog.Log(WidgetName + " rebuild: " + exception.Message);
					}
					ReleaseWindow();
					ScheduleRebuild(attempt + 1);
				}
			});
		}, null, RetryDelayMs, Timeout.Infinite);
	}

	private void ApplyBounds(int x, int y, int width, int height)
	{
		if (DrawerWindow is not { } window)
			return;

		_applyingBounds = true;
		try
		{
			uint previousDpi = window.Dpi;
			window.SetBounds(x, y, width, height);
			if (window.Dpi != previousDpi)
			{
				window.SetBounds(x, y, width, height);
			}
			double scale = GetDpiScale();
			window.MinimumTrackSize = new PixelPoint
			{
				X = (int)((double)MinWidth * scale),
				Y = (int)((double)MinHeight * scale)
			};
		}
		finally
		{
			_applyingBounds = false;
		}
	}

	private void SaveWindowBounds()
	{
		if (DrawerWindow == null)
		{
			return;
		}
		Win32NativeApi.GetWindowRect(DrawerWindow.Handle, out NativeRect boundsOnScreen);
		if (boundsOnScreen.Width <= 0 || boundsOnScreen.Height <= 0)
		{
			return;
		}
		NativeRect bounds = (from monitor in Win32NativeApi.EnumerateMonitors()
							 orderby OverlapArea(monitor.WorkArea, boundsOnScreen) descending
							 select monitor.WorkArea).FirstOrDefault();
		if (bounds.Right > bounds.Left)
		{
			int headerPixels = (int)Math.Round((double)HeaderHeight * GetDpiScale());
			int clampedLeft = Math.Clamp(boundsOnScreen.Left, bounds.Left - boundsOnScreen.Width / 2, bounds.Right - boundsOnScreen.Width / 2);
			int clampedTop = Math.Clamp(boundsOnScreen.Top, bounds.Top, bounds.Bottom - headerPixels);
			if (clampedLeft != boundsOnScreen.Left || clampedTop != boundsOnScreen.Top)
			{
				ApplyBounds(clampedLeft, clampedTop, boundsOnScreen.Width, boundsOnScreen.Height);
				boundsOnScreen = new NativeRect
				{
					Left = clampedLeft,
					Top = clampedTop,
					Right = clampedLeft + boundsOnScreen.Width,
					Bottom = clampedTop + boundsOnScreen.Height
				};
			}
		}
		_savedBounds = boundsOnScreen;
		BoundsChanged?.Invoke(boundsOnScreen);
	}

	private static long OverlapArea(NativeRect workArea, NativeRect windowBounds)
	{
		int overlapWidth = Math.Max(0, Math.Min(workArea.Right, windowBounds.Right) - Math.Max(workArea.Left, windowBounds.Left));
		int overlapHeight = Math.Max(0, Math.Min(workArea.Bottom, windowBounds.Bottom) - Math.Max(workArea.Top, windowBounds.Top));
		return (long)overlapWidth * (long)overlapHeight;
	}

	private static bool IsReachableOnScreen(NativeRect bounds)
	{
		return Win32NativeApi.EnumerateMonitors().Any((MonitorInfo monitor) => bounds.Left >= monitor.WorkArea.Left - bounds.Width / 2 && bounds.Left < monitor.WorkArea.Right - 40 && bounds.Top >= monitor.WorkArea.Top - 10 && bounds.Top < monitor.WorkArea.Bottom - 60);
	}

	internal static MonitorInfo GetAnchorMonitor(NativeRect anchor, List<MonitorInfo> monitors)
	{
		MonitorInfo selected = default;
		long largest = 0;
		foreach (var monitor in monitors)
		{
			long area = OverlapArea(monitor.Bounds, anchor);
			if (area <= largest) continue;
			selected = monitor;
			largest = area;
		}
		return selected;
	}

	private void ArrangeWindow(NativeRect anchor)
	{
		if (DrawerWindow == null)
		{
			return;
		}
		if (_savedBounds is { } restoredBounds && IsReachableOnScreen(restoredBounds))
		{
			ApplyBounds(restoredBounds.Left, restoredBounds.Top, restoredBounds.Width, restoredBounds.Height);
			return;
		}
		var monitor = GetAnchorMonitor(anchor, Win32NativeApi.EnumerateMonitors());
		NativeRect bounds = monitor.WorkArea;
		double scale = GetDpiScale();
		if (bounds.Right <= bounds.Left)
		{
			bounds = new NativeRect
			{
				Left = 0,
				Top = 0,
				Right = anchor.Right + 2000,
				Bottom = anchor.Bottom + 2000
			};
		}
		else
		{
			// The newly created window may still have the DPI of the primary display.
			scale = Win32NativeApi.GetMonitorDpi(monitor, DrawerWindow.Dpi) / 96.0;
		}
		NativeRect arrangedBounds = Arrange(anchor, scale, bounds);
		ApplyBounds(arrangedBounds.Left, arrangedBounds.Top, arrangedBounds.Width, arrangedBounds.Height);
	}

	private void OnMouseMoved(PixelPoint point, uint keyState)
	{
		bool pointerEntered = !IsPointerOver;
		IsPointerOver = true;
		if (pointerEntered | OnPointerDown(HitTestResize(point) == 0 ? point : null))
		{
			RenderNow();
		}
	}

	private void OnMouseLeft()
	{
		IsPointerOver = false;
		OnPointerDown((PixelPoint?)null);
		RenderNow();
	}

	private void OnLeftButtonChanged(PixelPoint point, bool pressed)
	{
		if (DrawerWindow is not { } window || !pressed)
		{
			return;
		}
		int resizeEdge = HitTestResize(point);
		if (resizeEdge != 0)
		{
			if (IsLeftButtonPressed())
			{
				RunMoveOrResize(() =>
				{
					window.BeginResize(resizeEdge);
				});
			}
		}
		else if (!HandleClick(point) && IsLeftButtonPressed())
		{
			RunMoveOrResize(window.BeginMove);
		}
	}

	private void RunMoveOrResize(Action beginMoveOrResize)
	{
		_movingOrResizing = true;
		try
		{
			beginMoveOrResize();
		}
		finally
		{
			_movingOrResizing = false;
			if (_backdrop.BoostFrameRate)
			{
				_backdrop.BoostFrameRate = false;
				UpdateBackdrop();
			}
		}
		if (_rebuildAfterMove)
		{
			_rebuildAfterMove = false;
			RebuildRenderer();
			return;
		}
		SaveWindowBounds();
		if (!_isOpen)
		{
			ReleaseWindow();
			Closed?.Invoke();
		}
		else
		{
			DrawerWindow?.SetClickThrough(_suspended);
			RenderNow();
		}
	}

	private static bool IsLeftButtonPressed()
	{
		return (Win32NativeApi.GetAsyncKeyState(1) & 0x8000) != 0;
	}

	private bool IsHeader(PixelPoint point)
	{
		return (double)point.Y < (double)HeaderHeight * GetDpiScale();
	}

	private void OnHeaderDoubleClick(PixelPoint point)
	{
		if (HitTestResize(point) == 0 && IsHeader(point) && GetCursor(point) == 0)
		{
			_savedBounds = null;
			ArrangeWindow(_anchor);
			SaveWindowBounds();
		}
	}

	private int HitTestResize(PixelPoint point)
	{
		if (DrawerWindow is not { } window)
			return 0;
		double edge = 8 * GetDpiScale();
		bool left = point.X < edge;
		bool right = point.X >= window.Width - edge;
		if (point.Y < edge)
			return left ? 13 : right ? 14 : 12;
		if (point.Y >= window.Height - edge)
			return left ? 16 : right ? 17 : 15;
		return left ? 10 : right ? 11 : 0;
	}

	internal static int ResizeCursorId(int hitTest) => hitTest switch
	{
		10 or 11 => 32644, // left / right
		12 or 15 => 32645, // top / bottom
		13 or 17 => 32642, // top left / bottom right
		14 or 16 => 32643, // top right / bottom left
		_ => 0
	};

	private nint ResolveCursor(PixelPoint point)
	{
		int resizeCursor = ResizeCursorId(HitTestResize(point));
		if (resizeCursor != 0)
			return Win32NativeApi.LoadCursor(0, resizeCursor);
		nint cursor = GetCursor(point);
		return cursor != 0 || !IsHeader(point) ? cursor : Win32NativeApi.LoadCursor(0, 32646);
	}

	public void Dispose()
	{
		UiDispatcher.Post(() =>
		{
			_isOpen = false;
			UpdateNativeGlassBackdrop();
			_rebuildRetry?.Dispose();
			_rebuildRetry = null;
			if (_movingOrResizing)
			{
				DrawerWindow?.SetVisible(false);
			}
			else
			{
				ReleaseWindow();
			}
		});
	}
}
