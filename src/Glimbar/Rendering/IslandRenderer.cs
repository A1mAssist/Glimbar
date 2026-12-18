using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Glimbar.Core.Integrations;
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

	private SKImage? _cameraFrameImage;

	private long _cameraFrameId = -1L;

	public bool ShareSheetAvailable { get; set; }

	private float _downloadProgress;

	private static readonly SKColor _waitingAmber = new SKColor(byte.MaxValue, 179, 64);

	public int AgentCount { get; private set; }

	public int VisibleAgentRows { get; private set; } = 3;

	private static readonly SKColor _workingCyan = new SKColor(100, 210, byte.MaxValue);

	private static readonly SKColor _claudeOrange = new SKColor(217, 119, 87);

	private static readonly SKColor _codexGreen = new SKColor(16, 163, 127);

	private static readonly SKColor _customAgentPurple = new SKColor(191, 90, 242);

	private static readonly SKColor _antigravityBlue = new SKColor(66, 133, 244);

	private static readonly SKColor _ohMyPiRose = new SKColor(244, 114, 182);

	private static readonly SKColor _piTeal = new SKColor(45, 212, 191);

	private static readonly SKColor _kikiCoral = new SKColor(248, 113, 113);

	private static readonly SKColor _deepSeekIndigo = new SKColor(77, 107, 254);

	private static readonly SKColor _openCodeGold = new SKColor(230, 180, 80);

	private static readonly SKColor _zCodeLavender = new SKColor(167, 139, 250);

	private static readonly SKColor _geminiBlue = new SKColor(129, 140, 248);

	private static readonly SKColor _copilotSlate = new SKColor(148, 163, 184);

	private static readonly SKColor _qwenViolet = new SKColor(192, 132, 252);

	private static readonly SKColor _kimiCodeSky = new SKColor(56, 189, 248);

	private static readonly SKColor[] _customAgentPalette = new SKColor[6]
	{
		new SKColor(90, 200, 250),
		new SKColor(byte.MaxValue, 159, 10),
		new SKColor(48, 209, 88),
		new SKColor(byte.MaxValue, 55, 95),
		new SKColor(byte.MaxValue, 214, 10),
		new SKColor(100, 210, byte.MaxValue)
	};

	private readonly Dictionary<(string Text, SKFont Font, float Width, int MaxLines), string[]> _wrappedTextCache = new();

	private float _micLevel;

	private float _outputLevel;

	public float MaxCaptureScroll { get; private set; }

	public float CaptureRowStride { get; private set; } = 60f;

	private static readonly (GlimbarIcon Icon, string Label, IslandHit Hit)[] CaptureActions = new (GlimbarIcon, string, IslandHit)[3]
	{
		(GlimbarIcon.Copy, "Copy", IslandHit.CaptureCopy),
		(GlimbarIcon.Folder, "Folder", IslandHit.CaptureFolder),
		(GlimbarIcon.ExternalLink, "Open", IslandHit.CaptureOpen)
	};

	private readonly OrbitParticles _orbitParticles = new OrbitParticles();

	private static readonly SKColor _clipboardWarningOrange = new SKColor(byte.MaxValue, 159, 10);

	private static readonly SKColor _clipboardImageGreen = new SKColor(48, 209, 88);

	private static readonly SKColor _pinnedMint = new SKColor(99, 230, 190);

	private readonly List<int> _visibleClipboardIndices = new List<int>();

	private readonly int[] _clipboardFilterCounts = new int[ClipboardCaptureFilter.All.Count];

	private readonly Dictionary<string, ShelfItem> _shelfItemCache = new Dictionary<string, ShelfItem>();

	private ClipFilter _lastClipboardFilter;

	public int ClipboardScrollUnitCount { get; private set; }

	private readonly ConditionalWeakTable<ClipboardEntry, ClipboardTextCache> _clipboardTextCaches = new ConditionalWeakTable<ClipboardEntry, ClipboardTextCache>();

	private readonly ConditionalWeakTable<Snippet, string> _snippetTextCaches = new ConditionalWeakTable<Snippet, string>();

	private ClipboardEntry[] _previousClipboardEntries = Array.Empty<ClipboardEntry>();

	public bool ClipboardList { get; set; }

	private float _controlListExpansion;

	private float _controlListOffset = float.NaN;

	private ControlListKind _lastControlListKind;

	private static readonly SKColor _nightLightOrange = IslandPaintColors.NightLightOrange;

	private static readonly SKColor _focusPurple = new SKColor(191, 90, 242);

	private static readonly SKColor _connectivityBlue = new SKColor(10, 132, byte.MaxValue);

	private static readonly HashSet<IslandHit> VerticalSliders = new HashSet<IslandHit>
	{
		IslandHit.BrightnessSlider,
		IslandHit.VolumeSlider
	};

	private float _selectedPowerPlanPosition = -1f;

	public static readonly SKColor LightInk = new SKColor(239, 237, 232);

	public static readonly SKColor DarkInk = new SKColor(12, 12, 14);

	private static readonly SKColor _fallbackBackground = new SKColor(28, 28, 30);

	[ThreadStatic]
	private static bool _lightSurface;

	public bool ReduceMotion { get; set; }

	public bool UseCpuChroma { get; set; }

	public bool UseVisualizerBars { get; set; }

	public bool UseThemeVisualizerColor { get; set; }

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

	public bool IsLyricsDrawerOpen { get; set; }

	public bool HasLyrics { get; set; }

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

	private readonly SKPaint _frameGraphStrokePaint = new SKPaint
	{
		IsAntialias = true,
		Style = SKPaintStyle.Stroke,
		StrokeJoin = SKStrokeJoin.Round,
		StrokeCap = SKStrokeCap.Round
	};

	private readonly SKPathBuilder _frameGraphPath = new();

	public SKPointI WindowOrigin { get; set; }

	private static readonly SKColor _notificationBlue = new SKColor(10, 132, byte.MaxValue);

	private static readonly SKColor _liveGreen = new SKColor(48, 209, 88);

	private static readonly SKColor _pinOrange = new SKColor(byte.MaxValue, 159, 10);

	private static readonly SKColor _removeRed = new SKColor(byte.MaxValue, 69, 58);

	private static readonly SKColor _batteryMediumYellow = new SKColor(byte.MaxValue, 214, 10);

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

	public bool UseAlbumBackground { get; set; } = true;

	public string ProgressBarStyle { get; set; } = "simple";

	public MusicVolume MusicVolume { get; set; }

	// Whether the media source exposes a real audio meter. When false, the
	// compact visualizer falls back to its gentle scripted motion.
	public bool MediaMeterAvailable { get; set; }

	// Session-level peak of the media source, 0..1. The compact visualizer
	// turns this into bar heights; previews keep their scripted levels.
	public float MediaLevel { get; set; }

	private int _requestedTrackDirection = 1;

	private double _trackChangeRequestedAt = double.NegativeInfinity;

	private readonly Dictionary<IslandHit, double> _hitAnimationTimes = new Dictionary<IslandHit, double>();

	private float _pausedAmount;

	private float _playingAmount = 1f;

	private float _albumBackgroundAmount = 1f;

	private double _trackPlaybackSeconds;

	private string _lastMediaAppId = "";

	private string _lastTrackTitle = "";

	private string _lastTrackArtist = "";

	private bool _hasLastTrack;

	private SKImage? _fallbackArtwork;

	private string _displayedTrackTitle = "";

	private string _displayedTrackArtist = "";

	private double _trackTransitionStart = double.NegativeInfinity;

	private int _trackTransitionDirection = 1;

	private SKImage? _ownedArtwork;

	private SKImage? _outgoingFlipArtwork;

	private SKImage? _lastArtwork;

	private MusicCardArtwork? _musicCardArtwork;

	private Task<MusicCardArtwork>? _artworkTask;

	private SKColor _albumTextColor = GetForegroundColor().WithAlpha(153);

	private SKColor _albumAccentColor = SKColors.White;

	private bool _albumColorsInitialized;

	private string _measuredTrackTitle = "";

	private float _measuredTrackWidth;

	private readonly SKPaint _whiteOverlayPaint = new SKPaint();

	private SKShader? _albumHorizontalGradient;

	private SKShader? _albumBottomGradient;

	private SKRect _albumGradientBounds;

	private readonly Lazy<SKPath> _previousTrackPath = new Lazy<SKPath>(() => SKPath.ParseSvgPathData("M11 12 20 5.5v13zM2.5 12 11 5.5v13z"));

	private readonly Lazy<SKPath> _nextTrackPath = new Lazy<SKPath>(() => SKPath.ParseSvgPathData("M13 12 4 5.5v13zM21.5 12 13 5.5v13z"));

	private static readonly SKPoint[][] PauseIconPoints = new SKPoint[2][]
	{
		new SKPoint[4]
		{
			new SKPoint(6f, 4.5f),
			new SKPoint(10.5f, 4.5f),
			new SKPoint(10.5f, 19.5f),
			new SKPoint(6f, 19.5f)
		},
		new SKPoint[4]
		{
			new SKPoint(13.5f, 4.5f),
			new SKPoint(18f, 4.5f),
			new SKPoint(18f, 19.5f),
			new SKPoint(13.5f, 19.5f)
		}
	};

	private static readonly SKPoint[][] PlayIconPoints = new SKPoint[2][]
	{
		new SKPoint[4]
		{
			new SKPoint(6.5f, 3.8f),
			new SKPoint(13f, 7.9f),
			new SKPoint(13f, 16.1f),
			new SKPoint(6.5f, 20.2f)
		},
		new SKPoint[4]
		{
			new SKPoint(13f, 7.9f),
			new SKPoint(20f, 12f),
			new SKPoint(20f, 12f),
			new SKPoint(13f, 16.1f)
		}
	};

	private readonly List<EmberParticle> _embers = new List<EmberParticle>();

	private float _emberSpawnProgress;

	private string _progressShapeTitle = "";

	private float[] _lyricWeights = Array.Empty<float>();

	private MediaSnapshot _mediaSnapshot = MediaSnapshot.Empty;

	private SKImage? _widgetArtwork;

	private float _recordAngle;

	private SKFont? _mediaTitleFont;

	private SKFont? _mediaCaptionFont;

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

	public StripPlan OverlayStripPlan { get; private set; }

	private static readonly WpfStallDetector TemperatureAvailability = new WpfStallDetector();

	private static StatsSnapshot _lastOverlayStats = StatsSnapshot.Empty;

	private static readonly DateTimeOffset MorningClockSample = new DateTimeOffset(2000, 1, 1, 11, 58, 0, TimeSpan.Zero);

	private static readonly DateTimeOffset EveningClockSample = new DateTimeOffset(2000, 1, 1, 23, 58, 0, TimeSpan.Zero);

	private static readonly SKImageFilter OverlayTextShadow = SKImageFilter.CreateDropShadow(0f, 0f, 3f, 3f, SKColors.Black.WithAlpha(176), SKImageFilter.CreateDropShadow(0f, 0.5f, 0.9f, 0.9f, SKColors.Black.WithAlpha(byte.MaxValue)));

	public static readonly IReadOnlyList<int> QuickReminderMinutes = RemindersPainter.QuickReminderMinutes;

	public string ReminderSubtitle
	{
		get => _painters.Reminders.Subtitle;
		set => _painters.Reminders.Subtitle = value;
	}

	private readonly Dictionary<(long Ticks, int Length), ClipboardContentMatch> _clipboardMatchCache = new Dictionary<(long, int), ClipboardContentMatch>();

	private readonly Dictionary<(string Text, float Width, int Lines, SKFont Font), string[]> _previewTextCache = new();

	private readonly List<(SKRect Rect, int Index)> _shelfHitRegions = new List<(SKRect, int)>();

	private float _shelfScrollOffset = float.NaN;

	private float _clipboardScrollOffset = float.NaN;

	public int VisibleClipboardUnits { get; private set; } = 3;

	public int VisibleShelfSlots { get; private set; } = 4;

	private readonly Dictionary<StripWordKey, GlyphAtlasEntry> _glyphAtlasCache = new Dictionary<StripWordKey, GlyphAtlasEntry>();

	private nint _glyphContextHandle;

	private long _glyphFrameNumber;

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

	private static readonly SKColor _tileGoodGreen = new SKColor(76, 217, 100);

	private static readonly SKColor _tileWarnAmber = new SKColor(byte.MaxValue, 184, 46);

	private static readonly SKColor _tileBadRed = new SKColor(byte.MaxValue, 90, 90);

	private readonly Dictionary<string, (string Before, string Now, double At)> _tileTextTransitions = new Dictionary<string, (string, string, double)>();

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

	public (float Content, float Viewport) ControlListScrollMetrics { get; private set; }
	public GlassBackdrop? IslandBackdrop { get; set; }
	public GlassBackdrop? WidgetBackdrop { get; set; }
	public SKImage? MediaSourceIcon { get; set; }
	public float OverlayWidth { get; private set; }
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
	void IIslandPaintContext.RequestAnimationFrameIfMotionEnabled(string asker) =>
		RequestAnimationFrameIfMotionEnabled(asker);
	void IIslandPaintContext.ClipRoundRect(SKCanvas canvas, SKRect rect, float radius) => ClipRoundRect(canvas, rect, radius);
	SKPaint IIslandPaintContext.GetSolidPaintForColor(SKColor color) => GetSolidPaintForColor(color);
	SKRect IIslandPaintContext.GetAspectFillRect(SKImage image, SKRect bounds) => GetAspectFillRect(image, bounds);
	SKPaint IIslandPaintContext.GetGlowPaintForColor(float blurRadius, SKColor color) => GetGlowPaintForColor(blurRadius, color);
	bool IIslandPaintContext.CanRenderWithTypeface(string text, SKFont font) => CanRenderWithTypeface(text, font);
	TilePicture? IIslandPaintContext.RenderTileToReusableSurface(ref SKSurface? surface, float width, float height,
		float scale, Action<SKCanvas> draw) => RenderTileToReusableSurface(ref surface, width, height, scale, draw);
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
