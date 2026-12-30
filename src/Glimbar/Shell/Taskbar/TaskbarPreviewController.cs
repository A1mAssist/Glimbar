using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.App;
using Glimbar.Core.Security;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Rendering;
using Glimbar.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal sealed class TaskbarPreviewController : IDisposable
{
	private const float FadeRate = 18f;
	private const float FadeSnapThreshold = 0.004f;
	private const double IdleDisposeDelaySeconds = 20.0;
	private const float AnchorHitMargin = 48f;
	private const float HitTestPadding = 4f;
	private const double ThumbnailRefreshIntervalSeconds = 0.5;

	private readonly Dictionary<nint, DwmThumbnailSession> _thumbnailSessions = new();
	private readonly HashSet<nint> _closingPreviewWindows = new();
	private (IReadOnlyList<PreviewWindow> All, IReadOnlyList<PreviewWindow> Visible)? _filteredWindows;
	private OverlayWindow? _overlayWindow;
	private D3D12CompositionRenderer? _renderer;
	private ScreenCaptureService? _screenCapture;
	private GlassBackdropUnderlay? _glassUnderlay;

	private PreviewRequest? _request;
	private PreviewPanel _panelLayout = PreviewPanel.Empty;
	private PreviewContent[] _contents = [];
	private bool[] _liveThumbnailEnabled = Array.Empty<bool>();
	private SKRectI _panelBounds;
	private float _scale = 1f;

	private bool _isOpen;
	private bool _isOnScreen;
	private bool _picturesDirty;
	private float _fadeProgress;
	private PreviewHit? _hoveredHit;
	private PreviewHit? _pressedHit;
	private double _nowSeconds;
	private double _lastHiddenAtSeconds = double.MaxValue;
	private double _lastThumbnailUpdateSeconds;
	private float _lastThumbnailFade;
	private bool _captureEnabled;
	private double _captureIntervalSeconds = 30.0;
	private PreviewPointer _previewPointer;
	private bool _previewRightToLeft;
	private Action<SKCanvas>? _drawPreviewAction;
	private readonly TaskbarWindowPeek _peek = new();

	public event Action<nint>? ActivationRequested;

	public event Action<nint>? CloseRequested;

	public event Action<PreviewAction>? MediaControlRequested;

	internal OverlayWindow? TaskbarWindow { get; set; }

	public Action? OnCloseRequested { get; set; }

	public bool NeedsRedraw { get; private set; }

	public TaskbarThumbnailCache? ThumbnailCache { get; set; }

	public bool ReduceMotion { get; set; }

	public TaskbarPreviewCardRenderer CardRenderer { get; } = new();

	public void RequestRedraw()
	{
		NeedsRedraw = true;
	}

	internal void InvalidatePictures()
	{
		_picturesDirty = true;
		NeedsRedraw = true;
	}

	internal void CancelPeek() => _peek.Hide();

	public bool IsFading() => IsOpenOrOnScreen() && _fadeProgress != (_isOpen ? 1f : 0f);

	public bool IsOpenOrOnScreen() => _isOpen || _isOnScreen;

	public void ShowPreview(PreviewRequest request) => ShowPreview(request, -1);

	private void ShowPreview(PreviewRequest request, int closingIndex)
	{
		if (_closingPreviewWindows.Count != 0)
		{
			if (_filteredWindows is { } cached && ReferenceEquals(cached.All, request.Windows))
				request.Windows = cached.Visible;
			else
			{
				var all = request.Windows;
				request = FilterClosingWindows(request, _closingPreviewWindows);
				_filteredWindows = (all, request.Windows);
			}
		}
		if (request.Windows.Count == 0)
		{
			HidePreview();
			return;
		}

		PreviewRequest? previous = _request;
		bool reuseLayout = CanReuseLayout(_isOpen, previous, request);
		bool refreshCards = reuseLayout && previous is { } before && !HasSameCardDetails(before, request);
		_request = request;
		if (!reuseLayout)
		{
			ApplyLayout(request, closingIndex, previous);
			NeedsRedraw = true;
		}
		else if (refreshCards)
		{
			BuildContents(request);
			NeedsRedraw = true;
		}
		if (!_isOpen)
		{
			_isOpen = true;
			_lastHiddenAtSeconds = double.MaxValue;
			_overlayWindow?.SetClickThrough(false);
			_screenCapture?.SetPaused(false);
			NeedsRedraw = true;
			UpdateHoverFromCursor();
		}
	}

	public void HidePreview(bool immediate = false)
	{
		if (_isOpen)
		{
			_isOpen = false;
			_hoveredHit = _pressedHit = null;
			_peek.Hide();
			_overlayWindow?.SetActivationEnabled(false);
			_overlayWindow?.SetClickThrough(true);
			NeedsRedraw = true;
			if (!_isOnScreen)
			{
				ReleasePreviewContent(_nowSeconds);
			}
		}
		if (immediate && _isOnScreen)
		{
			_fadeProgress = 0f;
			HideOverlay(_nowSeconds);
		}
	}

	internal void ClosePreviewWindow(nint windowHandle)
	{
		if (_request is not { } request)
			return;

		int closingIndex = 0;
		while (closingIndex < request.Windows.Count && request.Windows[closingIndex].Handle != windowHandle)
			closingIndex++;
		if (closingIndex == request.Windows.Count)
			return;

		_closingPreviewWindows.Add(windowHandle);
		_filteredWindows = null;
		ShowPreview(request, closingIndex);
	}

	// The next shell snapshot restores a cancelled close. Never reopen a dismissed panel.
	internal void ResolvePreviewWindowClose(nint windowHandle)
	{
		if (_closingPreviewWindows.Remove(windowHandle))
			_filteredWindows = null;
	}

	internal static PreviewRequest FilterClosingWindows(PreviewRequest request, IReadOnlySet<nint> closingWindows) =>
		closingWindows.Count == 0 || !request.Windows.Any(window => closingWindows.Contains(window.Handle)) ? request : request with
		{
			Windows = request.Windows.Where(window => !closingWindows.Contains(window.Handle)).ToArray()
		};

	public bool IsPointerOverPreview()
	{
		if (!_isOpen || !_isOnScreen || _request is not { } request)
			return false;
		return (_pressedHit.HasValue && IsPrimaryButtonDown()) || (Win32NativeApi.GetCursorPos(out PixelPoint point)
			&& IsOverPanelOrAnchor(request, _panelBounds, _scale, point.X, point.Y));
	}

	internal static bool IsOverPanelOrAnchor(PreviewRequest request, SKRectI panel, float scale, int x, int y)
	{
		int padding = (int)MathF.Ceiling(HitTestPadding * scale);
		if (x >= panel.Left - padding && x < panel.Right + padding && y >= panel.Top - padding && y < panel.Bottom + padding)
			return true;

		int margin = (int)MathF.Ceiling(AnchorHitMargin * scale);
		bool NearCentre(int coordinate) => coordinate >= request.Centre - margin && coordinate < request.Centre + margin;
		return request.Side switch
		{
			PreviewSide.RightOf => NearCentre(y) && x >= request.BarEdge && x < request.Near,
			PreviewSide.LeftOf => NearCentre(y) && x >= request.Near && x < request.BarEdge,
			_ => NearCentre(x) && y >= request.Near && y < request.BarEdge,
		};
	}

	public void ConfigureCapture(bool enabled, double intervalSeconds)
	{
		if (_captureEnabled != enabled)
			NeedsRedraw = true;
		_captureEnabled = enabled;
		_captureIntervalSeconds = intervalSeconds;
		UpdateCaptureService();
	}

	public void ReapplyCaptureExclusion()
	{
		_peek.ReapplyCaptureExclusion();
		if (_overlayWindow != null)
		{
			CaptureExclusionState.ApplyWindowDisplayAffinity(_overlayWindow.Handle);
			_glassUnderlay?.SyncCaptureExclusion(_overlayWindow.Handle);
		}
	}

	public void AdvanceFade(float deltaSeconds, double nowSeconds)
	{
		_nowSeconds = nowSeconds;
		if (_overlayWindow == null)
		{
			return;
		}
		float target = _isOpen ? 1f : 0f;
		if (_fadeProgress != target)
		{
			_fadeProgress = ReduceMotion
				? target
				: _fadeProgress + (target - _fadeProgress) * (1f - MathF.Exp(-deltaSeconds * FadeRate));
			if (MathF.Abs(target - _fadeProgress) < FadeSnapThreshold)
			{
				_fadeProgress = target;
			}
			NeedsRedraw = true;
		}
		if (!_isOpen && _isOnScreen && _fadeProgress <= 0f)
		{
			HideOverlay(nowSeconds);
		}
		if (_pressedHit.HasValue && !IsPrimaryButtonDown())
		{
			HandlePointerButton(pressed: false);
		}
		// Hit test again as the picture slides, even with a stationary pointer.
		UpdateHoverFromCursor();
		if (_isOpen && _isOnScreen && !NeedsRedraw && nowSeconds - _lastThumbnailUpdateSeconds >= ThumbnailRefreshIntervalSeconds)
		{
			UpdateThumbnails(nowSeconds);
		}
	}

	public bool Render(double nowSeconds)
	{
		if (_overlayWindow is not { } window || _renderer is not { } renderer || !NeedsRedraw || (!_isOpen && !_isOnScreen))
			return false;

		NeedsRedraw = false;
		EnsureNativeBackdrop(window);
		using CapturedFrame frame = _screenCapture?.AcquireFrame() ?? default;
		CardRenderer.Backdrop = frame.Backdrop;
		try
		{
			// The thumbnail cache can publish a new fallback without a shell change.
			if (_picturesDirty && _request is { } request)
				RefreshPictures(request);
			_picturesDirty = false;
			CardRenderer.ScreenOrigin = new SKPointI(_panelBounds.Left, _panelBounds.Top);
			renderer.UseDisplayPixelGeometry = CardRenderer.CanUseDisplayPixelGeometry() && _fadeProgress >= 1f;
			// DWM streams live content. Pointer and backdrop repaints don't move thumbnail rectangles.
			if (NeedsThumbnailUpdate(_lastThumbnailUpdateSeconds, nowSeconds, _lastThumbnailFade, _fadeProgress))
				UpdateThumbnails(nowSeconds);
			_previewPointer = new PreviewPointer(_hoveredHit, _pressedHit.HasValue);
			_previewRightToLeft = _request?.RightToLeft ?? false;
			renderer.RenderFrame(_drawPreviewAction ??= DrawPreviewFrame, null);
			if (renderer.LastFrameSkipped)
			{
				NeedsRedraw = true;
				return false;
			}
			if (_isOpen && !_isOnScreen)
				ShowOverlay(window);
			UpdateNativeBackdrop();
			return true;
		}
		catch
		{
			NeedsRedraw = true;
			throw;
		}
		finally
		{
			CardRenderer.Backdrop = null;
		}
	}

	private void DrawPreviewFrame(SKCanvas canvas)
	{
		CardRenderer.DrawPreviewPanel(canvas, _scale, _panelLayout, _contents, _previewPointer,
			_fadeProgress, _previewRightToLeft);
	}

	public bool ResetIfRendererLost()
	{
		if (_renderer is null || !_renderer.IsDeviceLost())
		{
			return false;
		}
		DisposeResources();
		return true;
	}

	public void DisposeIfIdle(double nowSeconds)
	{
		if (_overlayWindow is not null && !IsOpenOrOnScreen() && !(nowSeconds - _lastHiddenAtSeconds < IdleDisposeDelaySeconds))
		{
			DisposeResources();
			if (TaskbarActivator.LoopDebugEnabled)
			{
				AppLogger.Log("Taskbar previews: unused, let go");
			}
		}
	}

	public void Dispose()
	{
		DisposeResources();
		CardRenderer.Dispose();
	}

	internal static bool CanReuseLayout(bool isOpen, PreviewRequest? prior, PreviewRequest request)
	{
		return isOpen && prior is { } previous
			&& previous.Key == request.Key && previous.Scale == request.Scale
			&& previous.Side == request.Side && previous.Centre == request.Centre
			&& previous.Near == request.Near && previous.RightToLeft == request.RightToLeft
			&& previous.HasMediaToolbar == request.HasMediaToolbar
			&& previous.Screen.Left == request.Screen.Left && previous.Screen.Top == request.Screen.Top
			&& previous.Screen.Right == request.Screen.Right
			&& (request.Side == PreviewSide.Above || previous.Screen.Bottom == request.Screen.Bottom)
			&& HaveSameWindows(previous.Windows, request.Windows);
	}

	private static bool HaveSameWindows(IReadOnlyList<PreviewWindow> before, IReadOnlyList<PreviewWindow> after)
	{
		if (ReferenceEquals(before, after)) return true;
		if (before.Count != after.Count) return false;
		for (int i = 0; i < before.Count; i++)
			if (before[i].Handle != after[i].Handle || before[i].Minimized != after[i].Minimized
				|| before[i].WorkAreaWidth != after[i].WorkAreaWidth || before[i].WorkAreaHeight != after[i].WorkAreaHeight)
				return false;
		return true;
	}

	internal static bool HasSameCardDetails(PreviewRequest previous, PreviewRequest request)
	{
		if (previous.Icon != request.Icon || previous.LargeIcon != request.LargeIcon) return false;
		if (previous.MediaControls != request.MediaControls) return false;
		if (ReferenceEquals(previous.Windows, request.Windows)) return true;
		for (int i = 0; i < request.Windows.Count; i++)
			if (previous.Windows[i].Title != request.Windows[i].Title || previous.Windows[i].Active != request.Windows[i].Active)
				return false;
		return true;
	}

	private void RefreshPictures(PreviewRequest request)
	{
		for (int index = 0; index < _contents.Length; index++)
		{
			var window = request.Windows[index];
			var picture = ThumbnailCache?.GetImage(window.Handle);
			if (_contents[index].Picture == picture) continue;
			_contents[index].Picture = picture;
			if (window.Minimized)
			{
				_liveThumbnailEnabled[index] = ShouldUseLiveThumbnail(MonitorWorkAreaQuery.IsMinimizedOffscreen(window.Handle), picture != null);
				_lastThumbnailUpdateSeconds = double.MinValue;
			}
		}
		ThumbnailCache?.DisposeRetiredImages();
	}

	private void BuildContents(PreviewRequest request, bool requestPictures = false)
	{
		if (_contents.Length != _panelLayout.Cards.Count)
		{
			_contents = new PreviewContent[_panelLayout.Cards.Count];
			_liveThumbnailEnabled = new bool[_contents.Length];
		}
		for (int index = 0; index < _contents.Length; index++)
		{
			var window = request.Windows[index];
			var picture = ThumbnailCache?.GetImage(window.Handle);
			bool offscreen = window.Minimized && MonitorWorkAreaQuery.IsMinimizedOffscreen(window.Handle);
			bool live = ShouldUseLiveThumbnail(offscreen, picture != null);
			if (_liveThumbnailEnabled[index] != live) _lastThumbnailUpdateSeconds = double.MinValue;
			_liveThumbnailEnabled[index] = live;
			// The cached image stays under DWM during registration, retries and minimization.
			if (requestPictures && !window.Minimized && picture == null)
				ThumbnailCache?.RequestCapture(window.Handle);
			var card = _contents[index] ??= new PreviewContent(window.Title, request.Icon, request.LargeIcon, window.Active);
			card.Title = window.Title;
			card.Icon = request.Icon;
			card.LargeIcon = request.LargeIcon;
			card.Active = window.Active;
			card.Picture = picture;
			card.MediaControls = request.MediaControls;
		}
		ThumbnailCache?.DisposeRetiredImages();
		_picturesDirty = false;
	}

	internal static bool ShouldUseLiveThumbnail(bool minimizedOffscreen, bool hasCachedPicture) =>
		!minimizedOffscreen || !hasCachedPicture;

	internal static bool NeedsRendererResize(int allocatedWidth, int allocatedHeight, int requestedWidth, int requestedHeight) =>
		requestedWidth > allocatedWidth || requestedHeight > allocatedHeight;

	private void ApplyLayout(PreviewRequest request, int closingIndex, PreviewRequest? previous)
	{
		SKRectI? oldClose = closingIndex >= 0 && closingIndex < _panelLayout.Cards.Count
			? ToPanelRect(_panelLayout.Cards[closingIndex].Close) : null;
		_scale = request.Scale;
		var sizes = request.Windows
			.Select(window => ScaleFromPixels((window.WorkAreaWidth, window.WorkAreaHeight)))
			.ToList();
		_panelLayout = LayoutCards(request, sizes);
		// Moving the anchor alone must not requeue a capture for each frame of the dock animation.
		if (!_isOpen || previous is not { } prior || prior.Key != request.Key
			|| !ReferenceEquals(prior.Windows, request.Windows) || _contents.Length != _panelLayout.Cards.Count)
		{
			BuildContents(request, requestPictures: true);
			ReconcileThumbnailSessions(_thumbnailSessions, request.Windows, _panelLayout.Cards.Count);
		}
		else if (!HasSameCardDetails(prior, request))
		{
			BuildContents(request);
		}
		_panelBounds = GetPanelBounds(request, _panelLayout);
		if (oldClose is { } anchor && _panelLayout.Cards.Count > 0)
		{
			// Keep the next close button under the pointer along the taskbar edge.
			int index = Math.Min(closingIndex, _panelLayout.Cards.Count - 1);
			var next = ToPanelRect(_panelLayout.Cards[index].Close);
			_panelBounds = AlignAfterClose(request, _panelBounds, anchor, next);
		}

		var (window, renderer) = EnsureOverlayWindow();
		if (NeedsRendererResize(renderer.Width, renderer.Height, _panelBounds.Width, _panelBounds.Height))
		{
			// Keep the swap chain at its high-water size while previews are open. Shrinking
			// it on every close forces a GPU fence wait and can flash the whole card group.
			renderer.Resize(Math.Max(renderer.Width, _panelBounds.Width), Math.Max(renderer.Height, _panelBounds.Height));
		}
		window.SetBounds(_panelBounds.Left, _panelBounds.Top, _panelBounds.Width, _panelBounds.Height);
		_screenCapture?.SetBounds(_panelBounds.Left, _panelBounds.Top, _panelBounds.Width, _panelBounds.Height);
		_glassUnderlay?.SetBounds(_panelBounds.Left, _panelBounds.Top, _panelBounds.Width, _panelBounds.Height);
		_pressedHit = null;
		// Update hover once against the new geometry; never bounce the active peek through zero.
		UpdateHoverFromCursor();
		_lastThumbnailUpdateSeconds = double.MinValue;
		if (TaskbarActivator.LoopDebugEnabled)
		{
			LogPreviewState(request);
		}
	}

	internal static SKRectI AlignAfterClose(PreviewRequest request, SKRectI bounds, SKRectI oldClose, SKRectI newClose)
	{
		int margin = (int)MathF.Ceiling(8 * request.Scale);
		var screen = request.Screen;
		if (request.Side == PreviewSide.Above && screen.Width >= bounds.Width + 2 * margin)
		{
			int left = Math.Clamp(bounds.Left + oldClose.Left - newClose.Left, screen.Left + margin,
				screen.Right - margin - bounds.Width);
			return SKRectI.Create(left, bounds.Top, bounds.Width, bounds.Height);
		}
		if (request.Side != PreviewSide.Above && screen.Height >= bounds.Height + 2 * margin)
		{
			int top = Math.Clamp(bounds.Top + oldClose.Top - newClose.Top, screen.Top + margin,
				screen.Bottom - margin - bounds.Height);
			return SKRectI.Create(bounds.Left, top, bounds.Width, bounds.Height);
		}
		return bounds;
	}

	private (float Width, float Height) ScaleFromPixels((float Width, float Height) pixels) =>
		(pixels.Width / _scale, pixels.Height / _scale);

	private static PreviewPanel LayoutCards(PreviewRequest request, IReadOnlyList<(float Width, float Height)> sizes)
	{
		const float screenMargin = 8f;
		var screen = request.Screen;
		float scale = request.Scale;
		if (request.Side == PreviewSide.Above)
		{
			float centerX = (request.Centre - screen.Left) / scale;
			float maxHeight = (request.Near - screen.Top) / scale - screenMargin;
			return GridLayout.LayoutWindowGrid(sizes, centerX, screen.Width / scale, request.RightToLeft, maxHeight, request.HasMediaToolbar);
		}

		float centerY = (request.Centre - screen.Top) / scale;
		int availableWidth = request.Side == PreviewSide.RightOf ? screen.Right - request.Near : request.Near - screen.Left;
		return GridLayout.LayoutFitGrid(sizes, centerY, screen.Height / scale, availableWidth / scale - screenMargin, request.RightToLeft, request.HasMediaToolbar);
	}

	private static SKRectI GetPanelBounds(PreviewRequest request, PreviewPanel panel)
	{
		float scale = request.Scale;
		int width = (int)MathF.Ceiling(panel.Width * scale);
		int height = (int)MathF.Ceiling((panel.Height + TaskbarPreviewCardRenderer.SlideDistance) * scale);
		int left = request.Side switch
		{
			PreviewSide.RightOf => request.Near,
			PreviewSide.LeftOf => request.Near - width,
			_ => request.Screen.Left + (int)MathF.Round(panel.Left * scale),
		};
		int top = request.Side == PreviewSide.Above
			? request.Near - (int)MathF.Round(panel.Height * scale)
			: request.Screen.Top + (int)MathF.Round(panel.Top * scale);
		return SKRectI.Create(left, top, width, height);
	}

	private void LogPreviewState(PreviewRequest request)
	{
		var cards = string.Join(", ", _panelLayout.Cards.Select((card, index) =>
		{
			var window = request.Windows[index];
			string source = _liveThumbnailEnabled[index] ? "live"
				: _contents[index].Picture is not null ? "kept picture" : "plain";
			string state = window.Minimized ? " minimized" : "";
			return $"{index}={ToPanelRect(card.Card)} close={ToPanelRect(card.Close)} {source}{state} 0x{window.Handle:X}";
		}));
		string process = TaskbarActivator.GetProcessName(request.Windows[0].Handle);
		AppLogger.Log($"Taskbar previews: {_panelLayout.Cards.Count} of {request.Windows.Count} window(s) of {process}, panel {_panelBounds}, cards on screen: {cards}");
	}

	private SKRectI ToPanelRect(PreviewRect rect) => new(
		_panelBounds.Left + (int)MathF.Round(rect.Left * _scale),
		_panelBounds.Top + (int)MathF.Round(rect.Top * _scale),
		_panelBounds.Left + (int)MathF.Round(rect.Right * _scale),
		_panelBounds.Top + (int)MathF.Round(rect.Bottom * _scale));

	internal static bool NeedsThumbnailUpdate(double lastSeconds, double nowSeconds, float lastFade, float fade) =>
		lastFade != fade || nowSeconds - lastSeconds >= ThumbnailRefreshIntervalSeconds;

	private void UpdateThumbnails(double nowSeconds)
	{
		if (_overlayWindow is not { } window || _request is not { } request)
		{
			return;
		}
		byte opacity = (byte)MathF.Round(255f * Math.Clamp(_fadeProgress, 0f, 1f));
		float slide = TaskbarPreviewCardRenderer.GetPanelPixelBounds(_panelLayout, _scale, _fadeProgress).Top;
		var cards = _panelLayout.Cards;
		for (int index = 0; index < cards.Count; index++)
		{
			var source = request.Windows[index];
			if (!_liveThumbnailEnabled[index] || opacity == 0)
			{
				if (_thumbnailSessions.TryGetValue(source.Handle, out var inactiveSession))
					inactiveSession.ReleaseThumbnail();
				continue;
			}

			var session = GetOrCreateThumbnailSession(_thumbnailSessions, source.Handle);
			var picture = cards[index].Picture;
			var bounds = new NativeRect
			{
				Left = (int)MathF.Round(picture.Left * _scale),
				Top = (int)MathF.Round(picture.Top * _scale + slide),
				Right = (int)MathF.Round(picture.Right * _scale),
				Bottom = (int)MathF.Round(picture.Bottom * _scale + slide)
			};
			if (!session.TryUpdateThumbnail(window.Handle, source.Handle, bounds, opacity, source.Minimized, nowSeconds))
			{
				if (session.LastAttemptFailed && TaskbarActivator.LoopDebugEnabled)
				{
					AppLogger.Log($"Taskbar previews: live picture for 0x{source.Handle:X} will be retried");
				}
			}
		}
		_lastThumbnailUpdateSeconds = nowSeconds;
		_lastThumbnailFade = _fadeProgress;
	}

	internal static DwmThumbnailSession GetOrCreateThumbnailSession(
		Dictionary<nint, DwmThumbnailSession> sessions, nint windowHandle)
	{
		if (!sessions.TryGetValue(windowHandle, out var session))
		{
			session = new DwmThumbnailSession();
			sessions.Add(windowHandle, session);
		}
		return session;
	}

	internal static void ReconcileThumbnailSessions(Dictionary<nint, DwmThumbnailSession> sessions,
		IReadOnlyList<PreviewWindow> windows, int visibleCardCount)
	{
		var visibleHandles = windows.Take(visibleCardCount).Select(window => window.Handle).ToHashSet();
		foreach (nint handle in sessions.Keys.Where(handle => !visibleHandles.Contains(handle)).ToArray())
		{
			sessions[handle].Dispose();
			sessions.Remove(handle);
		}
	}

	private (OverlayWindow Window, D3D12CompositionRenderer Renderer) EnsureOverlayWindow()
	{
		if (_overlayWindow is not null && _renderer is not null)
		{
			return (_overlayWindow, _renderer);
		}
		long startedAt = Environment.TickCount64;
		var window = new OverlayWindow { QuitOnDestroy = false };
		var renderer = new D3D12CompositionRenderer { FramePacingEnabled = true, SkipBusyFrames = true };
		try
		{
			window.Create(_panelBounds.Left, _panelBounds.Top, _panelBounds.Width, _panelBounds.Height);
			window.SetVisible(false);
			window.HitTest = (x, y) => _isOpen && IsInsidePanel(x, y);
			window.MouseMoved += UpdateHoverFromCursor;
			window.MouseLeft += ClearHoverWhenNotPressed;
			window.MouseCaptureLost += CancelPointerPress;
			window.LeftButtonChanged += HandlePointerButton;
			window.CloseRequested = () => OnCloseRequested?.Invoke();
			renderer.Initialize(window.Handle, _panelBounds.Width, _panelBounds.Height);
		}
		catch
		{
			renderer.Dispose();
			window.Dispose();
			throw;
		}
		_overlayWindow = window;
		_renderer = renderer;
		CaptureExclusionState.ApplyWindowDisplayAffinity(window.Handle);
		UpdateCaptureService();
		if (TaskbarActivator.LoopDebugEnabled)
		{
			AppLogger.Log($"Taskbar previews: window made in {Environment.TickCount64 - startedAt} ms");
		}
		return (window, renderer);
	}

	private void UpdateCaptureService()
	{
		if (_overlayWindow is not { } window)
		{
			return;
		}
		if (_captureEnabled && _screenCapture == null)
		{
			var capture = new ScreenCaptureService(_panelBounds.Left, _panelBounds.Top, _panelBounds.Width, _panelBounds.Height)
			{
				BlurSigma = LiquidGlassShader.AcrylicBlurSigma,
				BlurScale = LiquidGlassShader.AcrylicBlurScale
			};
			capture.SetPaused(!_isOpen);
			capture.BackdropChanged += () =>
			{
				NeedsRedraw = true;
				window.PostWakeMessage();
			};
			_screenCapture = capture;
			CaptureExclusionState.SetWindowExclusion(window.Handle, true);
		}
		else if (!_captureEnabled && _screenCapture != null)
		{
			_screenCapture.Dispose();
			_screenCapture = null;
			CardRenderer.ResetBackdrop();
			CaptureExclusionState.SetWindowExclusion(window.Handle, false);
			NeedsRedraw = true;
		}
		if (_screenCapture != null)
		{
			_screenCapture.UseVolumeBasedBlur = !CardRenderer.Theme.Acrylic;
			_screenCapture.TargetFps = _captureIntervalSeconds;
			_screenCapture.EnsureStarted();
		}
	}

	private void ShowOverlay(OverlayWindow window)
	{
		window.SetVisible(true);
		window.BringToTop();
		_isOnScreen = true;
		UpdateHoverFromCursor();
		if (TaskbarActivator.LoopDebugEnabled)
		{
			AppLogger.Log("Taskbar previews: on screen");
		}
	}

	private void HideOverlay(double nowSeconds)
	{
		ReleasePreviewContent(nowSeconds);
		try
		{
			_renderer?.RenderFrame(static canvas => canvas.Clear(SKColors.Transparent));
		}
		catch (Exception exception)
		{
			AppLogger.Log($"Taskbar previews: clearing the last frame: {exception.Message}");
		}
		_overlayWindow?.SetVisible(false);
		_glassUnderlay?.Hide();
		if (_isOnScreen && TaskbarActivator.LoopDebugEnabled)
		{
			AppLogger.Log("Taskbar previews: off screen");
		}
		_isOnScreen = false;
	}

	private void ReleasePreviewContent(double nowSeconds)
	{
		_peek.Hide(releaseWindow: true);
		foreach (var session in _thumbnailSessions.Values) session.ReleaseThumbnail();
		CardRenderer.ResetBackdrop();
		_contents = [];
		_liveThumbnailEnabled = [];
		_panelLayout = PreviewPanel.Empty;
		_filteredWindows = null;
		ThumbnailCache?.DisposeRetiredImages();
		_lastHiddenAtSeconds = nowSeconds;
		_request = null;
		_screenCapture?.SetPaused(true);
	}

	private void EnsureNativeBackdrop(OverlayWindow window)
	{
		bool wants = !_captureEnabled && CardRenderer.Theme.Glass && GlassBackdropUnderlay.IsSupported;
		if (!wants)
		{
			if (_glassUnderlay != null)
			{
				window.SetUnderlayWindow(0);
				_glassUnderlay.Dispose();
				_glassUnderlay = null;
				CardRenderer.ResetBackdrop();
			}
			CardRenderer.NativeBackdrop = false;
			return;
		}
		if (_glassUnderlay == null)
		{
			_glassUnderlay = GlassBackdropUnderlay.TryCreate(window.Handle);
			if (_glassUnderlay != null)
			{
				_glassUnderlay.SetBounds(_panelBounds.Left, _panelBounds.Top, _panelBounds.Width, _panelBounds.Height);
				_glassUnderlay.SyncCaptureExclusion(window.Handle);
				window.SetUnderlayWindow(_glassUnderlay.Handle);
			}
		}
		CardRenderer.NativeBackdrop = _glassUnderlay != null;
	}

	private void UpdateNativeBackdrop()
	{
		if (_glassUnderlay is not { } underlay || _request is null)
			return;
		if (!_isOpen && !_isOnScreen)
		{
			underlay.Hide();
			return;
		}
		var shape = GlassBackdropShape.RoundedRect(
			TaskbarPreviewCardRenderer.GetPanelPixelBounds(_panelLayout, _scale, _fadeProgress),
			TaskbarPreviewCardRenderer.PanelCornerRadius * _scale, Math.Clamp(_fadeProgress, 0f, 1f));
		Span<GlassBackdropShape> shapes = [shape];
		underlay.UpdateShapes(shapes);
	}

	private void DisposeResources()
	{
		_peek.Dispose();
		TaskbarWindow = null;
		foreach (var session in _thumbnailSessions.Values)
		{
			session.Dispose();
		}
		_thumbnailSessions.Clear();
		_screenCapture?.Dispose();
		_screenCapture = null;
		_glassUnderlay?.Dispose();
		_glassUnderlay = null;
		CardRenderer.NativeBackdrop = false;
		CardRenderer.ResetBackdrop();
		if (_overlayWindow is { } window)
		{
			window.SetUnderlayWindow(0);
			CaptureExclusionState.UnregisterWindow(window.Handle);
		}
		_renderer?.Dispose();
		_renderer = null;
		_overlayWindow?.Dispose();
		_overlayWindow = null;
		_request = null;
		_contents = Array.Empty<PreviewContent>();
		_liveThumbnailEnabled = [];
		_panelLayout = PreviewPanel.Empty;
		CardRenderer.SharedIconSizes = null;
		_closingPreviewWindows.Clear();
		_filteredWindows = null;
		_isOpen = _isOnScreen = false;
		_fadeProgress = 0f;
		_hoveredHit = _pressedHit = null;
		_lastHiddenAtSeconds = double.MaxValue;
	}

	private bool IsInsidePanel(int x, int y) => IsInsidePanel(_panelLayout, _scale, _fadeProgress, x, y);

	internal static bool IsInsidePanel(PreviewPanel panel, float scale, float fadeProgress, int x, int y) =>
		TaskbarPreviewCardRenderer.GetPanelPixelBounds(panel, scale, fadeProgress).Contains(x, y);

	internal static (PreviewHit? Hit, nint Peek) HitTestPointer(PreviewPanel panel, IReadOnlyList<PreviewWindow> windows,
		float scale, float fadeProgress, int clientX, int clientY)
	{
		if (scale <= 0f)
			return default;
		float x = clientX / scale;
		float y = (clientY - TaskbarPreviewCardRenderer.GetPanelPixelBounds(panel, scale, fadeProgress).Top) / scale;
		var hit = GridLayout.HitTest(panel, x, y);
		if (hit is not { } card || (uint)card.Index >= (uint)windows.Count)
			return default;
		return (hit, GridLayout.IsOverPicture(panel, hit, x, y) ? windows[card.Index].Handle : 0);
	}

	private void UpdateHoverFromCursor()
	{
		if (!_isOpen || !_isOnScreen || !Win32NativeApi.GetCursorPos(out var cursor))
		{
			SetHoveredHit(null, 0);
			return;
		}
		UpdateHover(cursor);
	}

	private void UpdateHover(PixelPoint cursor)
	{
		var point = cursor;
		if (_request is not { } request || _overlayWindow is not { } panel
			|| !_panelBounds.Contains(cursor.X, cursor.Y) || !Win32NativeApi.ScreenToClient(panel.Handle, ref point)
			|| Win32NativeApi.WindowFromPoint(cursor) != panel.Handle)
		{
			SetHoveredHit(null, 0);
			return;
		}
		var (hit, target) = HitTestPointer(_panelLayout, request.Windows, _scale, _fadeProgress, point.X, point.Y);
		SetHoveredHit(hit, target);
	}

	private void SetHoveredHit(PreviewHit? hit, nint target)
	{
		if (hit != _hoveredHit)
		{
			_hoveredHit = hit;
			NeedsRedraw = true;
		}
		if (target == 0 || TaskbarWindow is not { } bar || _overlayWindow is not { } panel)
		{
			_peek.Hide();
			return;
		}
		if (target != _peek.Target && Win32NativeApi.GetWindow(panel.Handle, 2u) != bar.Handle)
		{
			// Even a fullscreen source must stay below the bar and the interactive card.
			bar.BringToTop();
			panel.BringToTop();
		}
		_peek.Update(target, bar.Handle, ThumbnailCache);
	}

	private void ClearHoverWhenNotPressed()
	{
		if (_pressedHit is null) SetHoveredHit(null, 0);
		else _peek.Hide();
	}

	private void CancelPointerPress()
	{
		if (_pressedHit is null)
			return;
		_pressedHit = null;
		UpdateHoverFromCursor();
		NeedsRedraw = true;
	}

	internal static bool IsPrimaryButtonDown() => (Win32NativeApi.GetAsyncKeyState(1) & 0x8000) != 0;

	private void HandlePointerButton(bool pressed)
	{
		if (!_isOpen || _overlayWindow is not { } window || _request is not { } request)
		{
			return;
		}
		if (pressed)
		{
			UpdateHoverFromCursor();
			_pressedHit = _hoveredHit;
			if (TaskbarActivator.LoopDebugEnabled)
			{
				string target = _pressedHit is { } hit
					? $"card {hit.Index} {hit.Action}"
					: "no card";
				AppLogger.Log($"Taskbar previews: button down on {target}, front now={TaskbarActivator.GetProcessName(Win32NativeApi.GetForegroundWindow())} 0x{Win32NativeApi.GetForegroundWindow():X}");
			}
		}
		else
		{
			var pressedHit = _pressedHit;
			_pressedHit = null;
			UpdateHoverFromCursor();
			var releasedHit = _hoveredHit;
			if (pressedHit is { } hit && releasedHit == hit && hit.Index < request.Windows.Count)
			{
				nint handle = request.Windows[hit.Index].Handle;
				switch (hit.Action)
				{
					case PreviewAction.Close:
						CloseRequested?.Invoke(handle);
						break;
					case PreviewAction.Previous when request.MediaControls?.CanSkipPrevious == true:
						MediaControlRequested?.Invoke(PreviewAction.Previous);
						break;
					case PreviewAction.PlayPause when request.MediaControls.HasValue:
						MediaControlRequested?.Invoke(PreviewAction.PlayPause);
						break;
					case PreviewAction.Next when request.MediaControls?.CanSkipNext == true:
						MediaControlRequested?.Invoke(PreviewAction.Next);
						break;
					case PreviewAction.Card:
						ActivationRequested?.Invoke(handle);
						break;
				}
			}
		}
		NeedsRedraw = true;
	}
}
