using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Glimbar.Windowing;
using Glimbar.Rendering;
using Glimbar.Platform.Windows;
using Glimbar.Platform.Graphics;
using Glimbar.Core.Media.Lyrics;
using SkiaSharp;
using Glimbar.Services.Integrations;
using Glimbar.Platform.Interop;

namespace Glimbar.Widgets;

internal sealed partial class LyricsDrawerWidget : DesktopWidgetWindow
{
	protected override string WidgetName => GetType().Name;

	public sealed record LyricsLinePlacement
	{
		public int Index { get; set; }

		public string[] Rows { get; set; }

		public float Top { get; set; }

		public float Height { get; set; }

		public SKTypeface Face { get; set; }

		public LyricsLinePlacement(int index, string[] rows, float top, float height, SKTypeface face)
		{
			this.Index = index;
			this.Rows = rows;
			this.Top = top;
			this.Height = height;
			this.Face = face;
		}

		public void Deconstruct(out int index, out string[] rows, out float top, out float height, out SKTypeface face)
		{
			index = Index;
			rows = Rows;
			top = Top;
			height = Height;
			face = Face;
		}
	}

	public record struct LyricsDrawerFrame(SKRect Card, SKRect Header, SKRect Art, SKRect Close, SKRect Body, SKRect Bar, SKRect TurnOn, float Scale);

	public enum LyricsDrawerPart
	{
		None,
		Header,
		Close,
		TurnOn,
		Line
	}

	private const int _idleTimerMs = 33;

	private const double _cornerRadius = 4.0;

	private const double PlayingRefreshIntervalSeconds = 0.25;

	private const double PausedRefreshIntervalSeconds = 1.0;

	private static SKTypeface BoldTypeface => FontCatalog.GetSelectedTypeface(SKFontStyleWeight.Bold) ?? SKTypeface.Default;

	private static SKTypeface RegularTypeface => FontCatalog.GetSelectedTypeface(SKFontStyleWeight.Normal) ?? SKTypeface.Default;

	private readonly Func<LyricsView> _getLyricsView;

	private readonly Action _enableLyrics;

	private readonly Action<double> _seekAction;

	private readonly SKPaint _surfacePaint = new SKPaint
	{
		IsAntialias = true
	};

	private readonly SKPaint _textPaint = new SKPaint
	{
		IsAntialias = true
	};

	private readonly SKPaint _strokePaint = new SKPaint
	{
		IsAntialias = true,
		Style = SKPaintStyle.Stroke,
		StrokeCap = SKStrokeCap.Round
	};

	private readonly SKPaint _imagePaint = new SKPaint
	{
		IsAntialias = true
	};

	private SKImage? _artwork;

	private SKImage? _backdrop;

	private ArtPalette _palette = ArtPalette.Default;

	private SKColor _topColor = ToSKColor(ArtPalette.Default.Background);

	private SKColor _accentColor = ToSKColor(ArtPalette.Default.Accent);

	private Timer? _refreshTimer;

	private int _timerRunning;

	private double _nextAdvanceAtSeconds;

	private bool _isTimed;

	private LyricsView? _lastView;

	private readonly Dictionary<(SKTypeface Face, float Size), SKFont> _fontCache = new Dictionary<(SKTypeface, float), SKFont>();

	private TextShaperCache _textShaper = new TextShaperCache();

	private LyricSheet? _lastSheet;

	private float _layoutWidth;
	private float _layoutScale;
	private string? _layoutFont;

	private List<LyricsLinePlacement> _linePlacements = new List<LyricsLinePlacement>();

	private float _scrollOffset;

	private float _frozenScrollOffset;

	private double _scrollFreezeUntilSeconds;

	private float _lastScrollOffset;

	private float _scrollTarget;

	private int _hoveredLineIndex = -1;

	private LyricsDrawerPart _hoveredPart;

	private readonly Stopwatch _clock = Stopwatch.StartNew();

	private const float _headerHeight = 76f;

	private const float _horizontalPadding = 22f;

	private const float _lineHeight = 31f;

	private const float _closeMargin = 14f;

	private const float _lyricFontSize = 23f;

	private const float _lineSpacing = 16f;

	private const int _activeTimerMs = 200;

	private int _timerIntervalMs = _idleTimerMs;

	private SKRect _turnOnButtonBounds;

	private float _listTop;

	public LyricsDrawerWidget(Func<LyricsView> getLyricsView, Action enableLyrics, Action<double> seekToFraction, LiquidMorphService liquidMorph)
		: base(liquidMorph)
	{
		_getLyricsView = getLyricsView;
		_enableLyrics = enableLyrics;
		_seekAction = seekToFraction;
	}

	private string GetDrawerDisplayName()
	{
		return "Lyrics drawer";
	}

	protected override int Width => 380;

	protected override int Height => 540;

	protected override int MinWidth => 260;

	protected override int MinHeight => 280;

	protected override float HeaderHeight => _headerHeight;

	protected override NativeRect Arrange(NativeRect anchor, double scale, NativeRect workArea)
	{
		double width = (double)Width * scale;
		double height = (double)Height * scale;
		double left = Math.Clamp((double)(anchor.Left + anchor.Right) / 2.0 - width / 2.0, (double)workArea.Left + 8.0 * scale, (double)workArea.Right - width - 8.0 * scale);
		double top = Math.Max((double)workArea.Top + 8.0 * scale, (double)anchor.Bottom + 10.0 * scale);
		height = Math.Min(height, Math.Max((double)MinHeight * scale, (double)workArea.Bottom - top - 16.0 * scale));
		return DrawerGeometry.CreateRect(left, top, width, height);
	}

	public void SetArtwork(SKImage? image)
	{
		UiDispatcher.Post(() =>
		{
			_artwork?.Dispose();
			_artwork = image;
			_palette = ((image == null) ? ArtPalette.Default : BuildPalette(image));
			ClearBackdrop();
			if (IsOpen())
			{
				RenderNow();
			}
		});
	}

	protected override void OnOpened()
	{
		_scrollOffset = float.NaN;
		_scrollFreezeUntilSeconds = 0.0;
		_scrollTarget = 0f;
		_nextAdvanceAtSeconds = 0.0;
		_timerIntervalMs = _idleTimerMs;
		_refreshTimer?.Change(_idleTimerMs, _idleTimerMs);
		if (_refreshTimer != null)
		{
			return;
		}
		_refreshTimer = new Timer(delegate
		{
			if (Interlocked.Exchange(ref _timerRunning, 1) == 0)
			{
				UiDispatcher.Post(OnRefreshTimer);
			}
		}, null, _idleTimerMs, _idleTimerMs);
	}

	private void SetActiveRefresh(bool active)
	{
		int interval = active ? _activeTimerMs : _idleTimerMs;
		if (_refreshTimer is not { } timer || interval == _timerIntervalMs)
		{
			return;
		}
		try
		{
			if (timer.Change(interval, interval)) _timerIntervalMs = interval;
		}
		catch (ObjectDisposedException)
		{
			Interlocked.CompareExchange(ref _refreshTimer, null, timer);
		}
	}

	private void OnRefreshTimer()
	{
		Volatile.Write(ref _timerRunning, 0);
		if (!IsOpen())
		{
			_refreshTimer?.Dispose();
			_refreshTimer = null;
		}
		else if (!(_clock.Elapsed.TotalSeconds < _nextAdvanceAtSeconds) || !(_lastView == _getLyricsView()))
		{
			RenderNow();
		}
	}

	protected override void OnClosed()
	{
		ClearBackdrop();
		ClearFontCache();
		_textShaper.Dispose();
		_textShaper = new TextShaperCache();
		_lastSheet = null;
	}

	protected override void OnFrameRendered()
	{
		ClearBackdrop();
		ClearFontCache();
		_lastSheet = null;
		_nextAdvanceAtSeconds = 0.0;
	}

	private LyricsDrawerPart HitTest(PixelPoint point, out int lineIndex)
	{
		lineIndex = -1;
		LyricsDrawerFrame frame = ComputeFrame();
		SKPoint position = new SKPoint(point.X, point.Y);
		if (frame.Close.Contains(position))
		{
			return LyricsDrawerPart.Close;
		}
		LyricsView view = _getLyricsView();
		if (!view.Enabled && _turnOnButtonBounds.Contains(position))
		{
			return LyricsDrawerPart.TurnOn;
		}
		if (frame.Header.Contains(position))
		{
			return LyricsDrawerPart.Header;
		}
		if (view.Enabled)
		{
			LyricSheet? lyricSheet = view.Lyrics.Sheet;
			if (lyricSheet is { Synced: true } && frame.Body.Contains(position))
			{
				foreach (LyricsLinePlacement placement in _linePlacements)
				{
					float lineTop = _listTop + placement.Top - _scrollOffset;
					if (position.Y >= lineTop && position.Y <= lineTop + placement.Height)
					{
						lineIndex = placement.Index;
						return LyricsDrawerPart.Line;
					}
				}
			}
		}
		return LyricsDrawerPart.None;
	}

	protected override bool OnPointerDown(PixelPoint? point)
	{
		int lineIndex = -1;
		LyricsDrawerPart part = point is { } position ? HitTest(position, out lineIndex) : LyricsDrawerPart.None;
		if (part == _hoveredPart && lineIndex == _hoveredLineIndex)
		{
			return false;
		}
		_hoveredPart = part;
		_hoveredLineIndex = lineIndex;
		return true;
	}

	protected override bool HandleClick(PixelPoint point)
	{
		switch (HitTest(point, out int lineIndex))
		{
			case LyricsDrawerPart.Close:
				Close();
				return true;
			case LyricsDrawerPart.TurnOn:
				_enableLyrics();
				return true;
			case LyricsDrawerPart.Line:
				{
					LyricsView view = _getLyricsView();
					LyricSheet? lyricSheet = view.Lyrics.Sheet;
					if (lyricSheet is not null && view.Media.CanSeek && view.Media.Timeline.HasDuration && lineIndex < lyricSheet.Lines.Count)
					{
						_seekAction(lyricSheet.Lines[lineIndex].At.TotalSeconds / view.Media.Timeline.Duration.TotalSeconds);
						_scrollFreezeUntilSeconds = 0.0;
					}
					return true;
				}
			default:
				return false;
		}
	}

	protected override nint GetCursor(PixelPoint point)
	{
		LyricsDrawerPart part = HitTest(point, out _);
		bool isButton = part is LyricsDrawerPart.Close or LyricsDrawerPart.TurnOn;
		if (!isButton && (HitTest(point, out _) != LyricsDrawerPart.Line || !_getLyricsView().Media.CanSeek))
		{
			return 0;
		}
		return Win32NativeApi.LoadCursor((nint)0, (nint)32649);
	}

	protected override void OnMouseWheel(PixelPoint point, int delta)
	{
		if (_linePlacements.Count != 0)
		{
			float scale = (float)base.GetDpiScale();
			LyricsLinePlacement lastLine = _linePlacements[^1];
			if (_lastSheet is { Synced: false })
			{
				_scrollTarget = ClampedDelta.ComputeDelta(_lastScrollOffset, _scrollTarget, (float)(-Math.Sign(delta)) * _lineHeight * scale * 3f, lastLine.Top + lastLine.Height);
				RenderNow();
				return;
			}
			float offset = ((_clock.Elapsed.TotalSeconds < _scrollFreezeUntilSeconds) ? _frozenScrollOffset : _scrollOffset);
			_frozenScrollOffset = Math.Clamp(offset - (float)Math.Sign(delta) * _lineHeight * scale * 3f, 0f, lastLine.Top + lastLine.Height);
			_scrollFreezeUntilSeconds = _clock.Elapsed.TotalSeconds + 4.0;
			RenderNow();
		}
	}
}
