using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.App;
using Glimbar.Core.Input;
using Glimbar.Core.Security;
using Glimbar.Core.UiSupport;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Rendering;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class AltTabRingController : IDisposable
{
	private const double ShowDelaySeconds = 0.09;
	private const float RotationRate = 13f;
	private const float FadeRate = 16f;
	private const uint SwitchStartEvent = 20u;
	private const uint SwitchEndEvent = 21u;
	private const int ClientObject = -4;
	private const int SelfChild = 0;
	private const uint SystemCommand = 274u;
	private const nint CloseWindowCommand = 61536;

	private readonly D3D12CompositionRenderer _renderer;
	private readonly OverlayWindow _window;
	private readonly AltTabWindowOrderWatcher _windowOrder;
	private IReadOnlyList<RingWindow> _windows;
	private NativeRect _monitorBounds;
	private double _refreshRate;
	private bool _initialized;
	private bool _visible;
	private bool _selecting;
	private double _openedAt;
	private float _targetIndex;
	private float _animatedIndex;
	private float _swipeDirection = 1f;
	private bool _followingSwipe;
	private float _opacity;
	private float _dpiScale;
	private bool _needsRedraw;
	private long _redrawRequestedAt;
	private bool _switchEventActive;

	public event Action<nint>? SelectionCompleted;
	public string SwitcherStyle { get; set; }

	public AltTabRingController()
	{
		_renderer = new D3D12CompositionRenderer { FramePacingEnabled = true, SkipBusyFrames = true };
		_window = new OverlayWindow { QuitOnDestroy = false };
		_pictures = new Dictionary<nint, CachedIconBitmap>();
		_appIcons = new Dictionary<string, SKImage?>(StringComparer.OrdinalIgnoreCase);
		_cacheLock = new Lock();
		_textShaper = new TextShaperCache();
		_titleFont = new SKFont(FontCatalog.GetTypefaceForCurrentLanguage(SKFontStyleWeight.SemiBold) ?? SKTypeface.Default, 22f)
		{
			Subpixel = true
		};
		_cardFont = new SKFont(FontCatalog.GetTypefaceForCurrentLanguage(SKFontStyleWeight.Medium) ?? SKTypeface.Default, 30f)
		{
			Subpixel = true
		};
		_windows = Array.Empty<RingWindow>();
		_liveThumbnail = new DwmThumbnailSession();
		_blankThumbnails = new HashSet<nint>();
		_dpiScale = 1f;
		_frameTally = FrameTally.Empty;
		SwitcherStyle = "ring";
		_windowOrder = new AltTabWindowOrderWatcher();
		_retiredPictures = new List<CachedIconBitmap>();
		_pictureOrder = new List<nint>();
	}

	public string DescribeFrameTimings() => _renderer.DescribeFrameTimings();

	public bool IsSelecting() => _selecting;

	public bool NeedsRedraw() => _needsRedraw;

	private void SetNeedsRedraw(bool needsRedraw)
	{
		if (needsRedraw && !_needsRedraw)
		{
			_redrawRequestedAt = Stopwatch.GetTimestamp();
		}
		_needsRedraw = needsRedraw;
	}

	public bool IsVisible() => _visible;
	internal double RevealAt => _selecting && !_visible ? _openedAt + ShowDelaySeconds : double.PositiveInfinity;

	public bool NeedsAnimationFrame() => _visible && (
		(_followingSwipe ? _needsRedraw && _renderer.LastFrameSkipped : MathF.Abs(_targetIndex - _animatedIndex) > 0.001f)
		|| MathF.Abs((_selecting ? 1f : 0f) - _opacity) > 0.002f || _picturesChanged);

	public void BeginSelection(double nowSeconds, bool backwards)
	{
		_drawnCards = [];
		_windows = EnumerateWindows();
		if (_windows.Count != 0)
		{
			using (_cacheLock.EnterScope())
			{
				_blankThumbnails.Clear();
			}
			_selecting = true;
			_openedAt = nowSeconds;
			_animatedIndex = 0f;
			_swipeDirection = backwards ? -1f : 1f;
			_targetIndex = _windows.Count >= 2 ? _swipeDirection : 0f;
			_opacity = 0f;
			UpdateMonitorForCursor();
			if (!_switchEventActive)
			{
				NotifyWinEvent(SwitchStartEvent, _window.Handle, ClientObject, SelfChild);
			}
			_switchEventActive = true;
			StartPictureRefreshWorker();
			SetNeedsRedraw(true);
		}
	}

	public void MoveSelection(int offset)
	{
		if (_selecting && _windows.Count >= 2)
		{
			_targetIndex += offset;
			SetNeedsRedraw(true);
		}
	}

	internal void FollowSwipe(double distance)
	{
		_followingSwipe = true;
		float edge = Math.Max(0, _windows.Count - 1);
		_animatedIndex = Math.Clamp(SwipeVisualIndex(distance, _swipeDirection), -edge, edge);
		_targetIndex = SwipeTargetIndex(_windows.Count, distance, _swipeDirection);
		SetNeedsRedraw(true);
	}

	internal static float SwipeVisualIndex(double distance, float direction) =>
		direction * (float)(Math.Max(0, distance) / TouchpadGestureRecognizer.FullDistance);

	internal static int SwipeTargetIndex(int count, double distance, float direction)
	{
		if (count < 2) return 0;
		double steps = Math.Max(0, distance) / TouchpadGestureRecognizer.FullDistance;
		int cards = Math.Clamp((int)Math.Round(steps, MidpointRounding.AwayFromZero), 1, count - 1);
		return direction < 0 ? -cards : cards;
	}

	public nint CommitSelection()
	{
		if (!_selecting)
		{
			return 0;
		}
		nint selected = ((_windows.Count == 0) ? 0 : _windows[GetSelectedIndex()].Handle);
		EndSelection();
		return selected;
	}

	public void CancelSelection()
	{
		EndSelection();
	}

	public void CloseSelectedWindow()
	{
		if (_selecting && _windows.Count != 0)
		{
			int selectedIndex = GetSelectedIndex();
			RingWindow selectedWindow = _windows[selectedIndex];
			Win32NativeApi.PostMessage(selectedWindow.Handle, SystemCommand, CloseWindowCommand, 0);
			AppLogger.Log("Alt+Tab ring: Delete closes a window of " + (string.IsNullOrEmpty(selectedWindow.Program) ? "an app" : Path.GetFileName(selectedWindow.Program)));
			_drawnCards = [];
			_windows = _windows.Where((RingWindow window, int index) => index != selectedIndex).ToArray();
			int nextIndex = GameWindowPredicate.ClampIndex(selectedIndex, _windows.Count);
			if (nextIndex < 0)
			{
				EndSelection();
				return;
			}
			_targetIndex = (_animatedIndex = nextIndex);
			StartPictureRefreshWorker();
			SetNeedsRedraw(true);
		}
	}

	[DllImport("user32.dll", EntryPoint = "NotifyWinEvent")]
	private static extern void NotifyWinEvent(uint eventId, nint window, int objectId, int childId);

	private int GetSelectedIndex()
	{
		if (_windows.Count != 0)
		{
			return (int)((MathF.Round(_targetIndex) % (float)_windows.Count + (float)_windows.Count) % (float)_windows.Count);
		}
		return 0;
	}

	private void EndSelection()
	{
		if (_switchEventActive)
		{
			NotifyWinEvent(SwitchEndEvent, _window.Handle, ClientObject, SelfChild);
		}
		_switchEventActive = false;
		_followingSwipe = false;
		_selecting = false;
		_refreshCancellation?.Cancel();
		if (_visible)
		{
			_window.SetClickThrough(true);
		}
		SetNeedsRedraw(true);
	}

	public void AdvanceFrame(float deltaSeconds, double nowSeconds, nint foregroundWindow)
	{
		_windowOrder.PollForegroundWindow(foregroundWindow);
		DisposeRetiredPictures();
		if (_selecting && !_visible && (_followingSwipe || nowSeconds >= RevealAt))
		{
			_window.SetClickThrough(false);
			_window.SetVisible(true);
			_window.BringToTop();
			_visible = true;
		}
		if (!_visible)
		{
			return;
		}
		float previousIndex = _animatedIndex;
		float previousOpacity = _opacity;
		if (!_followingSwipe)
			_animatedIndex += (_targetIndex - _animatedIndex) * (1f - MathF.Exp((0f - deltaSeconds) * RotationRate));
		if (MathF.Abs(_targetIndex - _animatedIndex) < 0.001f)
		{
			_animatedIndex = _targetIndex;
		}
		float targetOpacity = (_selecting ? 1f : 0f);
		_opacity += (targetOpacity - _opacity) * (1f - MathF.Exp((0f - deltaSeconds) * FadeRate));
		if (MathF.Abs(targetOpacity - _opacity) < 0.002f)
		{
			_opacity = targetOpacity;
		}
		if (!_selecting && _opacity <= 0f)
		{
			_liveThumbnail.ReleaseThumbnail();
			_liveThumbnailActive = false;
			_window.SetVisible(false);
			_visible = false;
			LogFrameStatistics();
		}
		else if (previousIndex != _animatedIndex || previousOpacity != _opacity || _picturesChanged)
		{
			SetNeedsRedraw(true);
		}
	}

	public void Dispose()
	{
		_refreshCancellation?.Cancel();
		_windowOrder.Dispose();
		_liveThumbnail.Dispose();
		_renderer.Dispose();
		_shadowShader?.Dispose();
		_shadowPaint.Dispose();
		_darkenPaint.Dispose();
		_outlinePaint.Dispose();
		_picturePaint.Dispose();
		_placeholderBackgroundPaint.Dispose();
		_placeholderForegroundPaint.Dispose();
		_selectedTitlePaint.Dispose();
		_cardPath.Dispose();
		_pictureClip.Dispose();
		_window.Dispose();
	}
}
