using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Glimbar.Core.Integrations;
using Glimbar.Core.Agents;
using Glimbar.Core.Widgets;
using Glimbar.Core.Protocol;
using Glimbar.Core.Rules;
using Glimbar.Scene;
using Glimbar.Platform.Windows;
using SkiaSharp;
using SkiaSharp.HarfBuzz;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Graphics;
using Glimbar.Services.Integrations;
using Glimbar.Core.UiSupport;
using Glimbar.Rendering.Painters;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer : IDisposable, IIslandPaintContext
{
	private readonly IslandPainters _painters;

	private static readonly SKColor _successGreen = new SKColor(52, 199, 89);

	private static readonly SKColor _dangerRed = new SKColor(byte.MaxValue, 69, 58);

	private static readonly SKColor _warningOrange = new SKColor(byte.MaxValue, 159, 10);

	public bool ShareSheetAvailable { get; set; }

	private static readonly SKColor _waitingAmber = IslandPaintColors.WaitingAmber;

	public int AgentCount => _painters.Agents.AgentCount;

	public int VisibleAgentRows => _painters.Agents.VisibleAgentRows;

	public bool PetHitAvailable => _hitRegions.Exists(entry => entry.Hit.Kind == IslandHit.Pet);

	public int GetPetPointerDirection(float x, float y) =>
		PetHitAvailable ? _painters.Idle.GetPetPointerDirection(ToPanelPoint(x, y)) : 0;

	private static readonly SKColor _workingCyan = IslandPaintColors.WorkingCyan;

	internal static string GetAgentKindName(AgentKind kind) => AgentsPainter.GetAgentKindName(kind);

	internal static string GetAgentDisplayName(AgentSession session) => AgentsPainter.GetAgentDisplayName(session);

	private readonly Dictionary<(string Text, SKFont Font, float Width, int MaxLines), string[]> _wrappedTextCache = new();

	public float MaxCaptureScroll => _painters.Captures.MaxCaptureScroll;

	public float CaptureRowStride => _painters.Captures.CaptureRowStride;

	private readonly OrbitParticles _orbitParticles = new OrbitParticles();

	public int ClipboardScrollUnitCount => _painters.Clipboard.ClipboardScrollUnitCount;

	public bool ClipboardList
	{
		get => _painters.Clipboard.ClipboardList;
		set => _painters.Clipboard.ClipboardList = value;
	}

	private static readonly SKColor _connectivityBlue = new SKColor(10, 132, byte.MaxValue);

	private static readonly HashSet<IslandHit> VerticalSliders = new HashSet<IslandHit>
	{
		IslandHit.BrightnessSlider,
		IslandHit.VolumeSlider
	};

	public static readonly SKColor LightInk = new SKColor(239, 237, 232);

	public static readonly SKColor DarkInk = new SKColor(12, 12, 14);

	private static readonly SKColor _fallbackBackground = new SKColor(28, 28, 30);

	[ThreadStatic]
	private static bool _lightSurface;

	public bool ReduceMotion { get; set; }

	public bool UseCpuChroma { get; set; }

	public bool UseVisualizerBars
	{
		get => _painters.Media.UseVisualizerBars;
		set => _painters.Media.UseVisualizerBars = value;
	}

	public bool UseThemeVisualizerColor
	{
		get => _painters.Media.UseThemeVisualizerColor;
		set => _painters.Media.UseThemeVisualizerColor = value;
	}

	public bool NetworkInBits { get; set; }

	public bool StatsFahrenheit { get; set; }

	public bool OverlayBars { get; set; }

	private static readonly SKColor _darkBackdrop = new SKColor(11, 11, 12);

	private static readonly SKSamplingOptions _mipmapSampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);

	private readonly IslandMetrics _metrics;

	private readonly SKPaint _fillPaint = new SKPaint
	{
		IsAntialias = true
	};

	private readonly SKPaint _edgePaint;

	private readonly SKPaint _textPaint = new SKPaint
	{
		IsAntialias = true
	};

	private readonly SKPaint _hairlineStrokePaint = new SKPaint
	{
		IsAntialias = true,
		Style = SKPaintStyle.Stroke,
		StrokeCap = SKStrokeCap.Round,
		StrokeJoin = SKStrokeJoin.Round
	};

	private readonly SKPaint _solidPaint = new SKPaint();

	private readonly SKPaint _presenceLayerPaint = new SKPaint();

	private readonly SKPaint _glowPaint = new SKPaint
	{
		IsAntialias = true
	};

	private readonly Dictionary<int, SKMaskFilter> _glowMaskFilterCache = new Dictionary<int, SKMaskFilter>();

	private readonly List<(Hit Hit, SKRect Rect)> _hitRegions = new List<(Hit, SKRect)>();

	private double _animationClock;

	public ThemePalette Theme { get; set; } = ThemePalette.Resolve("black", "white");

	public bool IsLyricsDrawerOpen
	{
		get => _painters.Media.IsLyricsDrawerOpen;
		set => _painters.Media.IsLyricsDrawerOpen = value;
	}

	public bool HasLyrics
	{
		get => _painters.Media.HasLyrics;
		set => _painters.Media.HasLyrics = value;
	}

	private float _zoomScale = 1f;

	private SKPoint _zoomOrigin;

	public IslandSide Side { get; set; }

	public bool UseSlimSurface { get; set; }

	private bool _clearSurface;

	private float _cornerRoundness = 1f;

	private readonly HashSet<(string Part, Type Error)> _reportedRenderErrors = new HashSet<(string, Type)>();

	private SKPath? _islandPath;

	private SKPath? _innerEdgePath;

	private (SKRect Rect, float Radius, float Flare, IslandSide Side) _islandPathKey;

	private SKRect _hitIslandBounds;

	private float _hitIslandRadius;

	private bool _hitIslandUsesPath;

	private (SKRect Rect, float Radius, float Flare, IslandSide Side) _innerEdgePathKey;

	private readonly SKPaint _glassHighlightPaint = new SKPaint
	{
		IsAntialias = true
	};

	private SKShader? _glassHighlightShader;

	private (SKRect Rect, IslandSide Side) _glassHighlightKey;

	private readonly CardPanel[] _visibleTabs = new CardPanel[CardPanelController.TabOrder.Length];

	private float _tabStripLeft;

	private static readonly SKPath HeartPath = GetHeartPath();

	private double _sparkleStartedAt = double.NegativeInfinity;

	private bool _wasSparkling;

	public Hit PressedHit { get; set; } = Hit.None;

	public bool NeedsAnimationFrame { get; private set; }

	private readonly Dictionary<(IslandHit Kind, int Index), float> _hoverAmounts = new Dictionary<(IslandHit, int), float>();

	private readonly Dictionary<(IslandHit Kind, int Index), float> _pressAmounts = new Dictionary<(IslandHit, int), float>();

	private double _lastFrameTime = double.NaN;

	private float _frameDeltaSeconds;

	private CardPanel _animatedPanel;

	public SKPointI WindowOrigin { get; set; }

	private static readonly SKColor _notificationBlue = new SKColor(10, 132, byte.MaxValue);

	private static readonly SKColor _liveGreen = new SKColor(48, 209, 88);

	private static readonly SKColor _pinOrange = new SKColor(byte.MaxValue, 159, 10);

	private static readonly SKColor _removeRed = new SKColor(byte.MaxValue, 69, 58);

	private static readonly Lazy<SKImage?> WelcomeLogo = new(LoadWelcomeLogo);

	private NotificationItem? _previousNotification;

	private int _previousNotificationIndex;

	private float _notificationSlide;

	private readonly ConditionalWeakTable<SKImage, StrongBox<SKColor>> _imageTintCache = new ConditionalWeakTable<SKImage, StrongBox<SKColor>>();

	private bool _renderingWidget;

	private DesktopView? _desktopView;

	private readonly Dictionary<(int Width, int Height, SKPixelGeometry Stripes), SKSurface> _stripedSurfaceCache = new Dictionary<(int, int, SKPixelGeometry), SKSurface>();

	public SKPointI WidgetOrigin { get; set; }

	private readonly Dictionary<(string Finish, float Left, float Top, float Right, float Bottom, float Radius, float Scale), SKImage> _chromaImageCache = new Dictionary<(string, float, float, float, float, float, float), SKImage>();

	public bool UseAlbumBackground
	{
		get => _painters.Media.UseAlbumBackground;
		set => _painters.Media.UseAlbumBackground = value;
	}

	public string ProgressBarStyle
	{
		get => _painters.Media.ProgressBarStyle;
		set => _painters.Media.ProgressBarStyle = value;
	}

	public MusicVolume MusicVolume
	{
		get => _painters.Media.MusicVolume;
		set => _painters.Media.MusicVolume = value;
	}

	// Whether the media source exposes a real audio meter. When false, the
	// compact visualizer falls back to its gentle scripted motion.
	public bool MediaMeterAvailable
	{
		get => _painters.Media.MediaMeterAvailable;
		set => _painters.Media.MediaMeterAvailable = value;
	}

	// Session-level peak of the media source, 0..1. The compact visualizer
	// turns this into bar heights; previews keep their scripted levels.
	public float MediaLevel
	{
		get => _painters.Media.MediaLevel;
		set => _painters.Media.MediaLevel = value;
	}

	private readonly Dictionary<IslandHit, double> _hitAnimationTimes = new Dictionary<IslandHit, double>();

	private readonly List<EmberParticle> _embers = new List<EmberParticle>();

	private float _emberSpawnProgress;

	private string _progressShapeTitle = "";

	private float[] _lyricWeights = Array.Empty<float>();

	private string _measuredTrackTitle
	{
		get => _painters.Media.MeasuredTrackTitle;
		set => _painters.Media.MeasuredTrackTitle = value;
	}

	private float _measuredTrackWidth
	{
		get => _painters.Media.MeasuredTrackWidth;
		set => _painters.Media.MeasuredTrackWidth = value;
	}

	private SKFont? _mediaTitleFont
	{
		get => _painters.Media.MediaTitleFont;
		set => _painters.Media.MediaTitleFont = value;
	}

	private SKFont? _mediaCaptionFont
	{
		get => _painters.Media.MediaCaptionFont;
		set => _painters.Media.MediaCaptionFont = value;
	}

	private float _playingAmount => _painters.Media.PlayingAmount;
	private float _albumBackgroundAmount => _painters.Media.AlbumBackgroundAmount;
	private SKImage? _ownedArtwork => _painters.Media.OwnedArtwork;
	private SKImage? _outgoingFlipArtwork => _painters.Media.OutgoingFlipArtwork;
	private double _trackTransitionStart => _painters.Media.TrackTransitionStart;
	private int _trackTransitionDirection => _painters.Media.TrackTransitionDirection;
	private MusicCardArtwork? _musicCardArtwork => _painters.Media.MusicCardArtwork;
	private bool _backdropPaletteInitialized => _painters.Media.BackdropPaletteInitialized;
	private float _backdropReveal => _painters.Media.BackdropReveal;
	private int _backdropPaletteVersion => _painters.Media.BackdropPaletteVersion;
	private SKBitmap? _chromaTintSnapshot => _painters.Media.ChromaTintSnapshot;
	private SKRectI _chromaTintSnapshotBounds => _painters.Media.ChromaTintSnapshotBounds;
	private (SKRect Bounds, int PaletteVersion, float Tint, SKMatrix Matrix)? _chromaTintSnapshotKey => _painters.Media.ChromaTintSnapshotKey;
	private float[]? _chromaTintBgra
	{
		get => _painters.Media.ChromaTintBgra;
		set => _painters.Media.ChromaTintBgra = value;
	}
	private (SKRect Bounds, int PaletteVersion, float Tint, SKMatrix Matrix)? _chromaTintBgraKey
	{
		get => _painters.Media.ChromaTintBgraKey;
		set => _painters.Media.ChromaTintBgraKey = value;
	}

	private readonly HashSet<NoticeEntry> _collapsedNoticeStacks = new HashSet<NoticeEntry>(ReferenceEqualityComparer.Instance);

	private readonly Dictionary<string, (NoticeEntry Shown, int Position, double Since, int Direction)> _noticeStackTransitions = new Dictionary<string, (NoticeEntry, int, double, int)>(StringComparer.Ordinal);

	public bool NoticeClockTime { get; set; }

	private double _lastNoticeFrameTime = double.NegativeInfinity;

	private DateTimeOffset _lastNoticeViewTime = DateTimeOffset.MinValue;

	private DateTimeOffset _noticesSeenThrough = DateTimeOffset.MinValue;

	private float _animatedNoticeScroll = float.NaN;

	private readonly Dictionary<NoticeEntry, float> _noticeHeights = new Dictionary<NoticeEntry, float>(ReferenceEqualityComparer.Instance);

	private readonly HashSet<NoticeEntry> _truncatedNotices = new HashSet<NoticeEntry>(ReferenceEqualityComparer.Instance);

	private float _noticeViewportWidth;

	private SKRect _noticeScrollTrack;

	private static readonly SKColor[] NoticeIconPalette = new SKColor[8]
	{
		new SKColor(10, 132, byte.MaxValue),
		new SKColor(48, 209, 88),
		new SKColor(byte.MaxValue, 159, 10),
		new SKColor(191, 90, 242),
		new SKColor(byte.MaxValue, 55, 95),
		new SKColor(100, 210, byte.MaxValue),
		new SKColor(byte.MaxValue, 214, 10),
		new SKColor(94, 92, 230)
	};

	private static SKColor SubtleWhite => IslandPaintColors.SubtleWhite;

	private static SKColor TranslucentWhite => IslandPaintColors.TranslucentWhite;

	public static readonly IReadOnlyList<int> QuickReminderMinutes = RemindersPainter.QuickReminderMinutes;

	public string ReminderSubtitle
	{
		get => _painters.Reminders.Subtitle;
		set => _painters.Reminders.Subtitle = value;
	}

	private readonly Dictionary<(string Text, float Width, int Lines, SKFont Font), string[]> _previewTextCache = new();

	private readonly List<(SKRect Rect, int Index)> _shelfHitRegions = new List<(SKRect, int)>();

	private float _shelfScrollOffset = float.NaN;

	public int VisibleClipboardUnits => _painters.Clipboard.VisibleClipboardUnits;

	public int VisibleShelfSlots { get; private set; } = 4;

	private SKFont _titleFont;

	private SKFont _bodyFont;

	private SKFont _captionFont;

	private SKFont _largeTitleFont;

	private SKShaper? _titleShaper;

	private bool _requiresShaping;

	private readonly Dictionary<(int Codepoint, string Family, int Weight), SKTypeface?> _typefaceCache = new();

	private readonly Dictionary<(string Family, int Weight, float Size), SKFont> _fontCache = new Dictionary<(string, int, float), SKFont>();

	private readonly Dictionary<SKTypeface, SKShaper> _shaperCache = new Dictionary<SKTypeface, SKShaper>();

	private readonly Dictionary<(string Text, SKTypeface Face), bool> _textGlyphFitCache = new Dictionary<(string, SKTypeface), bool>();

	private SKFont _monoCaptionFont;

	private SKFont _monoTitleFont;

	private SKFont _monoBodyFont;

	private readonly Dictionary<(string Text, SKFont Font), TextShape> _textShapeCache = new Dictionary<(string, SKFont), TextShape>();

	private readonly Dictionary<(string Text, SKFont Font, float Width), string> _ellipsizedTextCache = new();

	private static readonly SKColor _tilePositiveGreen = new SKColor(52, 199, 89);

	private static readonly SKColor _tileNegativeRed = new SKColor(byte.MaxValue, 69, 58);

	private static readonly SKColor _youtubeRed = new SKColor(byte.MaxValue, 0, 51);

	private static readonly SKColor _spotifyGreen = new SKColor(30, 215, 96);

	private static readonly Lazy<SKPath> SpotifyLogo = new(() => ParseIconPath(IconPaths.Spotify));

	private static readonly Lazy<SKPath> YouTubeLogo = new(() => ParseIconPath(IconPaths.YouTube));

	private static readonly Lazy<SKPath> YouTubeMusicLogo = new Lazy<SKPath>(() => ParseIconPath("M12 0C5.376 0 0 5.376 0 12s5.376 12 12 12 12-5.376 12-12S18.624 0 12 0zm0 19.104c-3.924 0-7.104-3.18-7.104-7.104S8.076 4.896 12 4.896s7.104 3.18 7.104 7.104-3.18 7.104-7.104 7.104zm0-13.332c-3.432 0-6.228 2.796-6.228 6.228S8.568 18.228 12 18.228s6.228-2.796 6.228-6.228S15.432 5.772 12 5.772zM9.684 15.54V8.46L15.816 12l-6.132 3.54z"));

	private static SKPath ParseIconPath(string svgPath)
	{
		SKPath path = SKPath.ParseSvgPathData(svgPath) ?? new SKPath();
		path.FillType = SKPathFillType.EvenOdd;
		return path;
	}

	private static readonly SKColor _seriesBlue = new SKColor(10, 132, byte.MaxValue);

	private static readonly SKColor _seriesPurple = new SKColor(191, 90, 242);

	private double _widgetPanelOpenedAt = double.NegativeInfinity;

	private double _lastWidgetFrameAt = double.NegativeInfinity;

	public (float Content, float Viewport) ControlListScrollMetrics => _painters.Controls.ControlListScrollMetrics;

	internal static SKColor GetBatteryColor(int percent, bool charging) => ControlsPainter.GetBatteryColor(percent, charging);
	public GlassBackdrop? IslandBackdrop { get; set; }
	public GlassBackdrop? WidgetBackdrop { get; set; }
	public SKImage? MediaSourceIcon
	{
		get => _painters.Media.MediaSourceIcon;
		set => _painters.Media.MediaSourceIcon = value;
	}
	public StripPlan OverlayStripPlan => _painters.Overlay.OverlayStripPlan;

	public void SetMediaSpectrum(ReadOnlySpan<float> bands) => _painters.Media.SetMediaSpectrum(bands);
	public void ClearMediaSpectrum() => _painters.Media.ClearMediaSpectrum();
	public void BeginTrackTransition(int direction) => _painters.Media.BeginTrackTransition(direction);
	public void SetMediaSnapshot(MediaSnapshot media, SKImage? artwork) => _painters.Media.SetMediaSnapshot(media, artwork);

	private MediaPaintState CreateMediaPaintState(CardPanelController controller)
	{
		var artworkAnchor = controller.ArtworkAnchor;
		return new MediaPaintState(controller.Mode, controller.CurrentPanel, controller.CompactOpacity,
			controller.ExpandedOpacity, controller.TitleInPill, controller.CompactArtworkInset,
			new SKPoint(artworkAnchor.X, artworkAnchor.Y), controller.ArtworkSize, controller.ArtworkRadius,
			GetNotchFlare(controller), _cornerRoundness, _lightSurface);
	}

	private void DrawCompactMedia(SKCanvas canvas, SKRect bounds, CardPanelController controller,
		MediaSnapshot media, PanelContent content, double nowSeconds) =>
		_painters.Media.DrawCompactMedia(canvas, bounds, CreateMediaPaintState(controller), media, content, nowSeconds);

	private void ApplyTrackFlipTransform(SKCanvas canvas, SKRect bounds, float angle) =>
		_painters.Media.ApplyTrackFlipTransform(canvas, bounds, angle);

	private float GetTrackFlipAngle() => _painters.Media.GetTrackFlipAngle();

	private void DrawCoverWidget(SKCanvas canvas, SKRect bounds, float opacity) =>
		_painters.Media.DrawCoverWidget(canvas, bounds, opacity);

	private void DrawRecordWidget(SKCanvas canvas, SKRect bounds, float opacity) =>
		_painters.Media.DrawRecordWidget(canvas, bounds, opacity);

	private static SKSize? GetMusicWidgetSize(WidgetTiles tile) => MediaPainter.GetMusicWidgetSize(tile);

	private void DrawBluetoothIcon(SKCanvas canvas, float x, float y, float scale, SKColor color) =>
		_painters.Media.DrawBluetoothIcon(canvas, x, y, scale, color);

	private void EnsureAlbumFieldShaders(SKRect bounds, CardPanelController controller) =>
		_painters.Media.EnsureAlbumFieldShaders(bounds, CreateMediaPaintState(controller));

	private void EnsureChromaTintShader(SKRect bounds, float tint) =>
		_painters.Media.EnsureChromaTintShader(bounds, tint);

	internal void DrawRoundedBar(SKCanvas canvas, float x, float y, float width, float height, SKColor color) =>
		_painters.Media.DrawRoundedBar(canvas, x, y, width, height, color);

	private SKColor GetProgressTrackColor(byte alpha, float opacity) =>
		_painters.Media.GetProgressTrackColor(alpha, opacity);

	public float OverlayWidth => _painters.Overlay.OverlayWidth;
	public bool HighContrast { get; set; }
	public SKPoint? Pointer { get; set; }
	public float OpenScale { get; set; } = 1f;
	public float SideCenterY { get; set; }
	public float StageHeight { get; set; }
	public StripBackground OverlayBackground { get; set; }
	public bool NeedsRedraw { get; private set; }
	public string AnimationRequester { get; private set; } = "";
	public (float Content, float Viewport) NoticeScrollMetrics { get; private set; }
	public int ProxyVisibleRows => _painters.Proxy.VisibleRows;
	public int ProxyNodeCount => _painters.Proxy.NodeCount;
	internal bool ProxyModeAnimating => _painters.Proxy.ModeAnimating;
	internal static int ProxyWidgetNodeRows => ProxyPainter.WidgetNodeRows;

	public int ProxyScrollOffset(float pointerY, int currentOffset) =>
		_painters.Proxy.ScrollOffset(ToPanelPoint(0f, pointerY).Y, currentOffset);

	ThemePalette IIslandPaintContext.Theme => Theme;
	SKFont IIslandPaintContext.MonoTitleFont => _monoTitleFont;
	SKFont IIslandPaintContext.MonoBodyFont => _monoBodyFont;
	SKFont IIslandPaintContext.LargeTitleFont => _largeTitleFont;
	SKFont IIslandPaintContext.TitleFont => _titleFont;
	SKColor IIslandPaintContext.RemoveRed => _removeRed;
	SKColor IIslandPaintContext.LiveGreen => _liveGreen;
	SKColor IIslandPaintContext.PinOrange => _pinOrange;
	SKColor IIslandPaintContext.SeriesBlue => _seriesBlue;
	SKColor IIslandPaintContext.SeriesPurple => _seriesPurple;
	SKColor IIslandPaintContext.InvertedForegroundColor => GetInvertedForegroundColor();
	bool IIslandPaintContext.StatsFahrenheit => StatsFahrenheit;
	IslandSide IIslandPaintContext.Side => Side;
	bool IIslandPaintContext.OverlayBars => OverlayBars;
	bool IIslandPaintContext.ClearSurface => _clearSurface;
	IslandMetrics IIslandPaintContext.Metrics => _metrics;
	float IIslandPaintContext.FrameDeltaSeconds => _frameDeltaSeconds;
	SKPoint? IIslandPaintContext.PanelPointer => GetPanelPointer();
	SKColor IIslandPaintContext.SubtleWhite => SubtleWhite;
	SKColor IIslandPaintContext.TranslucentWhite => TranslucentWhite;
	SKColor IIslandPaintContext.TilePositiveGreen => _tilePositiveGreen;
	SKColor IIslandPaintContext.TileNegativeRed => _tileNegativeRed;
	string[] IIslandPaintContext.WrapPreviewText(string text, SKFont font, float width, int maxLines) =>
		WrapPreviewText(text, font, width, maxLines);
	float IIslandPaintContext.MeasureSpacedText(SKFont font, string text, float spacing) => MeasureSpacedText(font, text, spacing);
	void IIslandPaintContext.DrawCenteredSpacedText(SKCanvas canvas, string text, float x, float y, SKFont font, float spacing) =>
		DrawCenteredSpacedText(canvas, text, x, y, font, spacing);
	void IIslandPaintContext.DrawLeftAlignedSpacedText(SKCanvas canvas, string text, float x, float y, SKFont font, float spacing) =>
		DrawLeftAlignedSpacedText(canvas, text, x, y, font, spacing);
	int IIslandPaintContext.HitRegionCount => _hitRegions.Count;
	void IIslandPaintContext.ClipHitRegions(int first, SKRect clip) => ClipHitRegions(first, clip);
	IReadOnlyList<string> IIslandPaintContext.WrapTextLines(string text, SKFont font, float maxWidth, int maxLines) =>
		WrapTextLines(text, font, maxWidth, maxLines);
	IslandRenderer.TextShape IIslandPaintContext.GetOrCreateTextShape(string text, SKFont font) =>
		GetOrCreateTextShape(text, font);
	float IIslandPaintContext.GetAlignedTextLeft(float x, float width, SKTextAlign alignment) =>
		GetAlignedTextLeft(x, width, alignment);
	float IIslandPaintContext.EaseValueTowardsTarget(float current, float target, float rate, float deltaSeconds) =>
		EaseValueTowardsTarget(current, target, rate, deltaSeconds);
	bool IIslandPaintContext.IsAnimationPending(float current, float target) => IsAnimationPending(current, target);
	Hit IIslandPaintContext.PressedHit => PressedHit;
	void IIslandPaintContext.RequestAnimationFrameIfMotionEnabled(string asker) =>
		RequestAnimationFrameIfMotionEnabled(asker);
	void IIslandPaintContext.ClipRoundRect(SKCanvas canvas, SKRect rect, float radius) => ClipRoundRect(canvas, rect, radius);
	SKPaint IIslandPaintContext.GetSolidPaintForColor(SKColor color) => GetSolidPaintForColor(color);
	SKRect IIslandPaintContext.GetAspectFillRect(SKImage image, SKRect bounds) => GetAspectFillRect(image, bounds);
	SKColor IIslandPaintContext.GetIconTint(SKImage? image, SKColor color) => GetIconTint(image, color);
	SKPaint IIslandPaintContext.GetGlowPaintForColor(float blurRadius, SKColor color) => GetGlowPaintForColor(blurRadius, color);
	bool IIslandPaintContext.CanRenderWithTypeface(string text, SKFont font) => CanRenderWithTypeface(text, font);
	TilePicture? IIslandPaintContext.RenderTileToReusableSurface(ref SKSurface? surface, float width, float height,
		float scale, Action<SKCanvas> draw) => RenderTileToReusableSurface(ref surface, width, height, scale, draw);
	void IIslandPaintContext.DrawProgressStyle(BarFrame frame, string style, string title, bool playing)
	{
		switch (style)
		{
			case "pixels": DrawPixelProgress(frame); break;
			case "comet": DrawCometProgress(frame, playing); break;
			case "shape": DrawShapeProgress(frame, title); break;
			case "simple": DrawSimpleProgress(frame); break;
			case "hearts": DrawHeartProgress(frame); break;
			default: DrawWaveProgress(frame); break;
		}
	}
	bool IIslandPaintContext.IsHitAnimationIdle(IslandHit kind)
	{
		if (_hoverAmounts.TryGetValue((kind, 0), out float hover) && hover > 0.001f)
			return false;
		if (_pressAmounts.TryGetValue((kind, 0), out float press) && press > 0.001f)
			return false;
		if (!ReduceMotion && _hitAnimationTimes.TryGetValue(kind, out double startedAt))
		{
			float elapsed = (float)(_animationClock - startedAt);
			if (elapsed is >= 0f and <= 0.45f)
				return false;
		}
		return true;
	}
	float IIslandPaintContext.GetPressBounce(IslandHit kind) => GetPressBounce(kind);
	void IIslandPaintContext.RequestAnimationFrame(string asker) => RequestAnimationFrame(asker);
	SKPaint IProxyPaintContext.FillPaint => _fillPaint;
	SKPaint IProxyPaintContext.TextPaint => _textPaint;
	SKPaint IProxyPaintContext.HairlineStrokePaint => _hairlineStrokePaint;
	SKFont IProxyPaintContext.CaptionFont => _captionFont;
	SKFont IProxyPaintContext.BodyFont => _bodyFont;
	SKFont IProxyPaintContext.MonoCaptionFont => _monoCaptionFont;
	SKColor IProxyPaintContext.SuccessGreen => _successGreen;
	SKColor IProxyPaintContext.WarningOrange => _warningOrange;
	SKColor IProxyPaintContext.DangerRed => _dangerRed;
	SKColor IProxyPaintContext.ConnectivityBlue => _connectivityBlue;
	SKColor IProxyPaintContext.ForegroundColor => GetForegroundColor();
	SKColor IProxyPaintContext.ContrastColor => GetContrastColor();
	SKColor IProxyPaintContext.AccentColor => GetAccentColor();
	bool IProxyPaintContext.RenderingWidget => _renderingWidget;
	bool IProxyPaintContext.ReduceMotion => ReduceMotion;
	bool IProxyPaintContext.NetworkInBits => NetworkInBits;
	double IProxyPaintContext.AnimationClock => _animationClock;

	SKColor IProxyPaintContext.MutedTextColor(int alpha, float opacity) => GetMutedTextColor(alpha, opacity);
	float IProxyPaintContext.ScaleByPanelFactor(float radius) => ScaleByPanelFactor(radius);
	float IProxyPaintContext.MeasureTextWidth(SKFont font, string text) => MeasureTextWidth(font, text);
	string IProxyPaintContext.EllipsizeText(string text, SKFont font, float maxWidth) => EllipsizeText(text, font, maxWidth);
	void IProxyPaintContext.DrawText(SKCanvas canvas, string text, float x, float y, SKTextAlign alignment, SKFont font, SKPaint paint) =>
		DrawText(canvas, text, x, y, alignment, font, paint);
	void IProxyPaintContext.DrawRoundRect(SKCanvas canvas, SKRect rect, float radius, SKPaint paint) =>
		DrawRoundRect(canvas, rect, radius, paint);
	bool IProxyPaintContext.IsPointInRect(SKPoint? pointer, SKRect bounds) => IsPointInRect(pointer, bounds);
	float IProxyPaintContext.GetHitAlpha(IslandHit kind, bool hovered, int index) => GetHitAlpha(kind, hovered, index);
	float IProxyPaintContext.GetHitScale(IslandHit kind, bool pressed, int index) => GetHitScale(kind, pressed, index);
	bool IProxyPaintContext.IsPressedHit(IslandHit kind, SKPoint? pointer, SKRect bounds, int index) =>
		IsPressedHit(kind, pointer, bounds, index);
	void IProxyPaintContext.RegisterHit(IslandHit kind, SKRect bounds, int index) => RegisterHit(kind, bounds, index);
	void IProxyPaintContext.RequestRedraw() => NeedsRedraw = true;

	public IslandRenderer(IslandMetrics metrics)
	{
		_metrics = metrics;
		_painters = new IslandPainters(this);
		ReloadFonts();
		_edgePaint = new SKPaint
		{
			IsAntialias = true,
			Style = SKPaintStyle.Stroke,
			StrokeWidth = 1f,
			Color = new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, 20)
		};
	}
}
