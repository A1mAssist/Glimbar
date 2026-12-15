using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using Glimbar.App;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Rendering;

internal sealed partial class BrowserChromeController
{
	private const int DefaultWidth = 440;
	private const int DefaultHeight = 640;
	private const int MinimumWidth = 320;
	private const int MinimumHeight = 200;
	private const int MaxReopenAttempts = 12;
	private const int RetryDelayMs = 500;
	private const uint FenceTimeoutMs = 2000;
	private const uint WmCancelMode = 0x001F;

	private NativeRect _anchor;
	private NativeRect? _savedBounds;
	private bool _userPositioned;
	private bool _inMoveResize;
	private bool _resizePending;
	private bool _stopAfterMoveResize;
	private bool _recoverAfterMoveResize;
	private Timer? _reopenTimer;
	private double DpiScale => (_window?.Dpi ?? 96) / 96.0;
	private float ScaledCornerRadius => (float)(_cornerRadius * DpiScale);

	[MemberNotNull(nameof(_window))]
	private void EnsureDrawerWindow()
	{
		if (_window != null)
		{
			return;
		}
		var window = new GlimbarDrawerWindow();
		try
		{
			window.SetNoActivate(_noActivate);
			window.Create(0, 0, DefaultWidth, DefaultHeight);
			double scale = window.Dpi / 96.0;
			window.MinimumTrackSize = new PixelPoint { X = (int)(MinimumWidth * scale), Y = (int)(MinimumHeight * scale) };
			window.PaintRequested += RenderChromeFrame;
			window.Resized += ResizePlayer;
			window.MouseMoved += HandlePointerMove;
			window.Moved += OnWindowMoved;
			window.LeftButtonChanged += HandlePointerPress;
			window.MouseWheel += HandlePointerWheel;
			window.LeftButtonDoubleClicked += HandleDoubleClick;
			window.MouseLeft += OnPointerLeave;
			window.KeyDown += HandleKeyboardShortcut;
			window.CharacterEntered += HandleCharInput;
			window.CloseRequested += Hide;
			window.ResolveCursor = ResolveCursor;
			window.SetClickThrough(_clickThrough);
			_window = window;
			_renderer = new D3D12CompositionRenderer { FenceTimeoutMs = FenceTimeoutMs };
			_renderer.Initialize(window.Handle, window.Width, window.Height);
		}
		catch
		{
			_renderer?.Dispose();
			_renderer = null;
			_window = null;
			window.Dispose();
			throw;
		}
	}

	private void OnWindowMoved()
	{
		if (_glassEnabled)
		{
			_glassCapture.BoostFrameRate = _inMoveResize;
			UpdateGlassCapture();
			RenderChromeFrame();
		}
	}

	private void ResizePlayer(int width, int height)
	{
		// WM_SIZE has already published the latest client size on the window. Preserve
		// the layout request even when a drag returns to the original buffer size.
		_resizePending = true;
		_userPositioned = true;
		try
		{
			CloseExtensionPopup();
			if (_inMoveResize)
			{
				UpdatePlayerLayout(resizing: true);
				return;
			}
			RenderChromeFrame();
			RememberDrawerBounds();
		}
		catch (Exception ex)
		{
			AppLogger.Log("Web player resize: " + ex.Message);
		}
	}

	private void RunMoveResize(int resizeBorder)
	{
		if (_window is null || (Win32NativeApi.GetAsyncKeyState(1) & 0x8000) == 0)
		{
			return;
		}
		_userPositioned = true;
		_inMoveResize = true;
		_maxDragSize = default;
		try
		{
			if (resizeBorder == 0)
			{
				_window.BeginMove();
			}
			else
			{
				_window.BeginResize(resizeBorder);
			}
		}
		finally
		{
			FinishMoveResize();
		}
	}

	private void FinishMoveResize()
	{
		_inMoveResize = false;
		if (_glassCapture.BoostFrameRate)
		{
			_glassCapture.BoostFrameRate = false;
			UpdateGlassCapture();
		}
		RememberDrawerBounds();
		_window?.SetClickThrough(_clickThrough);
		_window?.SetNoActivate(_noActivate);
		if (_recoverAfterMoveResize)
		{
			_recoverAfterMoveResize = false;
			_stopAfterMoveResize = false;
			RecoverPlayer();
		}
		else if (_stopAfterMoveResize)
		{
			_stopAfterMoveResize = false;
			TearDownPlayer();
			StateChanged?.Invoke();
		}
		else if (_resizePending)
		{
			RenderChromeFrame();
		}
		else
		{
			UpdatePlayerLayout();
		}
	}

	private NativeRect GetDrawerBounds() =>
		_window != null && Win32NativeApi.GetWindowRect(_window.Handle, out NativeRect bounds) ? bounds : default;

	private void ResizeDrawer(int width, int height)
	{
		var bounds = GetDrawerBounds();
		_window?.SetBounds(bounds.Left, bounds.Top, Math.Max(MinimumWidth, width), Math.Max(MinimumHeight, height));
	}

	private void RememberDrawerBounds()
	{
		if (_window == null || !_userPositioned)
		{
			return;
		}
		var bounds = GetDrawerBounds();
		if (bounds.Width <= 0 || bounds.Height <= 0)
		{
			return;
		}
		var workArea = Win32NativeApi.EnumerateMonitors().Select(monitor => monitor.WorkArea)
			.OrderByDescending(area => GetRectOverlapArea(area, bounds)).FirstOrDefault();
		if (workArea.Width > 0)
		{
			int barHeight = (int)Math.Round(ToolbarHeight * DpiScale);
			int left = Math.Clamp(bounds.Left, workArea.Left - bounds.Width / 3, workArea.Right - bounds.Width / 3);
			int top = Math.Clamp(bounds.Top, workArea.Top, workArea.Bottom - barHeight);
			if (left != bounds.Left || top != bounds.Top)
			{
				_window.SetBounds(left, top, bounds.Width, bounds.Height);
				bounds = new NativeRect { Left = left, Top = top, Right = left + bounds.Width, Bottom = top + bounds.Height };
			}
		}
		_savedBounds = bounds;
	}

	private static long GetRectOverlapArea(NativeRect a, NativeRect b)
	{
		int width = Math.Max(0, Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left));
		int height = Math.Max(0, Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top));
		return (long)width * height;
	}

	private void PositionDrawer(NativeRect anchor)
	{
		if (_window is null) return;
		var monitors = Win32NativeApi.EnumerateMonitors();
		if (_userPositioned && _savedBounds is { } saved && monitors.Any(monitor =>
			saved.Left >= monitor.WorkArea.Left - 40 && saved.Left < monitor.WorkArea.Right - 40 &&
			saved.Top >= monitor.WorkArea.Top - 10 && saved.Top < monitor.WorkArea.Bottom - 80))
		{
			_window.SetBounds(saved.Left, saved.Top, saved.Width, saved.Height);
			return;
		}
		var area = monitors.FirstOrDefault(m => m.Bounds.Left <= anchor.Left && anchor.Left < m.Bounds.Right).WorkArea;
		var target = GetAnchoredBounds(anchor, area, DpiScale);
		_window.SetBounds(target.Left, target.Top, target.Width, target.Height);
	}

	internal static NativeRect GetAnchoredBounds(NativeRect anchor, NativeRect workArea, double scale)
	{
		if (workArea.Width <= 0)
		{
			workArea = new NativeRect { Right = anchor.Right + 2000, Bottom = anchor.Bottom + 2000 };
		}
		double width = DefaultWidth * scale;
		double top = anchor.Bottom + 6 * scale;
		double left = Math.Clamp(anchor.Left + (anchor.Width - width) / 2,
			workArea.Left, Math.Max(workArea.Left, workArea.Right - width));
		double height = Math.Clamp(workArea.Bottom - top, MinimumHeight * scale, DefaultHeight * scale);
		int x = (int)Math.Round(left);
		int y = (int)Math.Round(top);
		return new NativeRect { Left = x, Top = y, Right = x + (int)Math.Round(width), Bottom = y + (int)Math.Round(height) };
	}

	private void RecoverPlayer()
	{
		if (_inMoveResize)
		{
			_recoverAfterMoveResize = true;
			if (_window != null)
			{
				Win32NativeApi.PostMessage(_window.Handle, WmCancelMode, 0, 0);
			}
			return;
		}
		var site = _currentSite;
		var anchor = _anchor;
		bool reopen = _isVisible;
		_isVisible = false;
		TearDownPlayer();
		StateChanged?.Invoke();
		if (reopen && site != null)
		{
			AppLogger.Log("Web player: rebuilding the drawer after the device was lost.");
			SchedulePlayerRetry(site, anchor, 1);
		}
	}

	private void CancelReopenRetry()
	{
		_reopenTimer?.Dispose();
		_reopenTimer = null;
	}

	private void SchedulePlayerRetry(WebSite site, NativeRect anchor, int attempt)
	{
		if (attempt > MaxReopenAttempts)
		{
			AppLogger.Log("Web player: no graphics device came back; the drawer stays closed.");
			return;
		}
		CancelReopenRetry();
		Timer? timer = null;
		timer = new Timer(_ => UiDispatcher.Post(Retry));
		_reopenTimer = timer;
		timer.Change(RetryDelayMs, Timeout.Infinite);

		void Retry()
		{
			if (_reopenTimer != timer)
			{
				return;
			}
			ShowDrawer(site, anchor);
			if (!_isVisible && _reopenTimer == null)
			{
				SchedulePlayerRetry(site, anchor, attempt + 1);
			}
		}
	}

	private void TearDownPlayer()
	{
		RememberDrawerBounds();
		_pendingReveal = null;
		_resizePending = false;
		_drawRetryTimer?.Dispose();
		_drawRetryTimer = null;
		CloseWebViews();
		_renderer?.Dispose();
		_renderer = null;
		_window?.Dispose();
		_window = null;
		ResetFontCache();
	}
}
