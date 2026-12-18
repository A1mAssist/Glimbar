using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Glimbar.Core.Activities;
using Glimbar.Core.Integrations;
using Glimbar.Core.Agents;
using Glimbar.Core.Protocol;
using Glimbar.Core.Rules;
using Glimbar.Core.Widgets;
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

	public bool ShareSheetAvailable
	{
		get => _painters.Shelf.ShareSheetAvailable;
		set => _painters.Shelf.ShareSheetAvailable = value;
	}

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

	private readonly ConditionalWeakTable<SKImage, StrongBox<SKColor>> _imageTintCache = new ConditionalWeakTable<SKImage, StrongBox<SKColor>>();

	private bool _renderingWidget;

	public SKPointI WidgetOrigin
	{
		get => _painters.Widget.WidgetOrigin;
		set => _painters.Widget.WidgetOrigin = value;
	}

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

	private MediaSnapshot _mediaSnapshot = MediaSnapshot.Empty;

	private SKImage? _widgetArtwork;

	private float _recordAngle;

	private SKFont? _mediaTitleFont;

	private SKFont? _mediaCaptionFont;

	private static SKColor SubtleWhite => IslandPaintColors.SubtleWhite;

	private static SKColor TranslucentWhite => IslandPaintColors.TranslucentWhite;

	public static readonly IReadOnlyList<int> QuickReminderMinutes = RemindersPainter.QuickReminderMinutes;

	public string ReminderSubtitle
	{
		get => _painters.Reminders.Subtitle;
		set => _painters.Reminders.Subtitle = value;
	}

	private readonly Dictionary<(string Text, float Width, int Lines, SKFont Font), string[]> _previewTextCache = new();

	public int VisibleClipboardUnits => _painters.Clipboard.VisibleClipboardUnits;

	public int VisibleShelfSlots => _painters.Shelf.VisibleShelfSlots;

	public SKSize GetDefaultWidgetSize() => _painters.Widget.GetDefaultWidgetSize();

	public SKSize GetWidgetSize(WidgetTiles tile, int todoCount) => _painters.Widget.GetWidgetSize(tile, todoCount);

	public TilePicture? RenderTextPicture(string text, float pixelScale, int sizePercent) =>
		_painters.Text.RenderPicture(text, pixelScale, sizePercent);

	public TilePicture? RenderAnalogClockPicture(DateTimeOffset now, float deviceScale, int sizePercent, string inkColor) =>
		_painters.Clock.RenderAnalogClockPicture(now, deviceScale, sizePercent, inkColor);

	public TilePicture? RenderDayClockPicture(DateTimeOffset now, float deviceScale, int sizePercent, string inkColor, string style = "classic") =>
		_painters.Calendar.RenderDayClockPicture(now, deviceScale, sizePercent, inkColor, style);

	public static string GetWeatherPictureKey(WeatherSnapshot weather) => WeatherPainter.GetWeatherPictureKey(weather);

	public TilePicture? RenderWeatherPicture(WeatherSnapshot weather, float deviceScale, int sizePercent, string inkColor) =>
		_painters.Weather.RenderWeatherPicture(weather, deviceScale, sizePercent, inkColor);

	public TilePicture? RenderWidgetPicture(WidgetTiles tile, PanelContent content, DateTimeOffset now,
		float pixelScale, float sizeScale = 1f, DesktopView? desktop = null) =>
		_painters.Widget.RenderWidgetPicture(tile, content, now, pixelScale, sizeScale, desktop);

	internal static SKSize? GetMusicWidgetTileSize(WidgetTiles tile) => GetMusicWidgetSize(tile);

	private static TilePicture? RenderTileToReusableSurface(ref SKSurface? surface, float width, float height,
		float scale, Action<SKCanvas> draw) =>
		WidgetPainter.RenderTileSurface(ref surface, width, height, scale, draw);

	private void ResetTileCaches(bool releaseSurfaces) => _painters.Widget.ResetTileCaches(releaseSurfaces);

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

	public (float Content, float Viewport) ControlListScrollMetrics => _painters.Controls.ControlListScrollMetrics;

	internal static SKColor GetBatteryColor(int percent, bool charging) => ControlsPainter.GetBatteryColor(percent, charging);
	public GlassBackdrop? IslandBackdrop { get; set; }
	public GlassBackdrop? WidgetBackdrop
	{
		get => _painters.Widget.WidgetBackdrop;
		set => _painters.Widget.WidgetBackdrop = value;
	}
	public SKImage? MediaSourceIcon { get; set; }
	public StripPlan OverlayStripPlan => _painters.Overlay.OverlayStripPlan;

	public float OverlayWidth => _painters.Overlay.OverlayWidth;
	public bool HighContrast { get; set; }
	public SKPoint? Pointer { get; set; }
	public float OpenScale { get; set; } = 1f;
	public float SideCenterY { get; set; }
	public float StageHeight { get; set; }
	public StripBackground OverlayBackground { get; set; }
	public bool NeedsRedraw { get; private set; }
	public string AnimationRequester { get; private set; } = "";
	public (float Content, float Viewport) NoticeScrollMetrics => _painters.Notification.NoticeScrollMetrics;
	public int ProxyVisibleRows => _painters.Proxy.VisibleRows;
	public int ProxyNodeCount => _painters.Proxy.NodeCount;
	internal bool ProxyModeAnimating => _painters.Proxy.ModeAnimating;
	internal static int ProxyWidgetNodeRows => ProxyPainter.WidgetNodeRows;

	public int ProxyScrollOffset(float pointerY, int currentOffset) =>
		_painters.Proxy.ScrollOffset(ToPanelPoint(0f, pointerY).Y, currentOffset);

	public bool NoticeClockTime
	{
		get => _painters.Notification.NoticeClockTime;
		set => _painters.Notification.NoticeClockTime = value;
	}

	public bool HasTruncatedNoticeText(NoticeEntry entry) => _painters.Notification.HasTruncatedNoticeText(entry);

	public bool IsCollapsedNoticeStack(NoticeEntry entry) => _painters.Notification.IsCollapsedNoticeStack(entry);

	public float? GetExpandedNoticeOffset(NoticeEntry entry, float offset) => _painters.Notification.GetExpandedNoticeOffset(entry, offset);

	public float DragNoticeScroll(float pressY, float pointerY, float initialOffset) =>
		_painters.Notification.DragNoticeScroll(ToPanelDistance(pointerY - pressY), initialOffset);

	public float PageNoticeScroll(float pointerY, float currentOffset) =>
		_painters.Notification.PageNoticeScroll(ToPanelPoint(0f, pointerY).Y, currentOffset);

	internal void DrawNoticePanel(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content) =>
		_painters.Notification.DrawNoticePanel(canvas, bounds, opacity, content);

	private void DrawNotificationHud(SKCanvas canvas, SKRect bounds, float opacity, HudContent hud) =>
		_painters.Notification.DrawNotificationHud(canvas, bounds, opacity, hud);

	private void ClearNoticeIconGradientShaders() => _painters.Notification.ClearNoticeIconGradientShaders();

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
	void IIslandPaintContext.DrawNotificationHudContent(SKCanvas canvas, SKRect bounds, float opacity, HudContent hud) =>
		DrawNotificationHud(canvas, bounds, opacity, hud);
	bool IIslandPaintContext.TryDrawUncachedGlassSurface(SKCanvas canvas, SKPath path, SKRect bounds, float radius)
	{
		GlassBackdrop? backdrop = IslandBackdrop;
		if (backdrop is null)
			return false;
		var (deviceBounds, scale, radiusPixels, flarePixels, edge) = GetSurfaceShaderGeometry(canvas, bounds, radius, 0f);
		float rimStrength = GetGlassEdgeStrength(bounds) * (IsSideDocked() ? 0.5f : 1f);
		using SKShader? shader = LiquidGlassShader.CreateGlassShader(backdrop, deviceBounds, radiusPixels, scale,
			Theme.Pill, WindowOrigin, flarePixels, edge, Side, rimStrength);
		return shader != null && DrawShaderPath(canvas, path, bounds, radius, shader, deviceBounds, flarePixels);
	}
	bool IIslandPaintContext.TryDrawUncachedChromaSurface(SKCanvas canvas, SKPath path, SKRect bounds, float radius, ChromaFinish finish)
	{
		var (deviceBounds, scale, radiusPixels, flarePixels, edge) = GetSurfaceShaderGeometry(canvas, bounds, radius, 0f);
		float rimWidth = ChromaShader.GetRimWidth(canvas.TotalMatrix.MapRect(bounds), scale);
		using SKShader? shader = ChromaShader.CreateShader(finish, deviceBounds, radiusPixels, scale, flarePixels, edge, Side, rimWidth);
		return shader != null && DrawShaderPath(canvas, path, bounds, radius, shader, deviceBounds, flarePixels);
	}
	void IIslandPaintContext.DrawGlassHighlight(SKCanvas canvas, SKPath path, SKRect bounds) =>
		DrawGlassHighlight(canvas, path, bounds);
	float IIslandPaintContext.GetGlassEdgeStrength(SKRect bounds) => GetGlassEdgeStrength(bounds);
	void IIslandPaintContext.UseDarkSurface() => _lightSurface = false;
	float IIslandPaintContext.GetPressBounce(IslandHit kind) => GetPressBounce(kind);
	void IIslandPaintContext.RequestAnimationFrame(string asker) => RequestAnimationFrame(asker);
	IDisposable IIslandPaintContext.BeginWidgetTileRender(double animationClock, List<TileHit> hits, float sizeScale) =>
		BeginWidgetTileRender(animationClock, hits, sizeScale);
	void IIslandPaintContext.DrawMusicWidgetTile(SKCanvas canvas, SKRect bounds, float opacity, WidgetTiles tile) =>
		DrawMusicWidgetTile(canvas, bounds, opacity, tile);
	void IIslandPaintContext.DrawGlassHighlightRect(SKCanvas canvas, SKRect bounds, float radius, bool isWidget) =>
		DrawGlassHighlightRect(canvas, bounds, radius, isWidget);
	float IIslandPaintContext.DrawActionButton(SKCanvas canvas, float left, float centerY, string label, GlimbarIcon? icon, bool primary, IslandHit hit, float opacity, SKPoint? pointer) =>
		DrawActionButton(canvas, left, centerY, label, icon, primary, hit, opacity, pointer);
	float IIslandPaintContext.DrawIconButton(SKCanvas canvas, float left, float centerY, GlimbarIcon icon, IslandHit hit, float opacity, SKPoint? pointer, bool selected) =>
		DrawIconButton(canvas, left, centerY, icon, hit, opacity, pointer, selected);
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

	private SKPaint? _waveStrokePaint
	{
		get => _painters.Progress.WaveStrokePaint;
		set => _painters.Progress.WaveStrokePaint = value;
	}

	private SKRuntimeEffectUniforms? _waveStrokeUniforms
	{
		get => _painters.Progress.WaveStrokeUniforms;
		set => _painters.Progress.WaveStrokeUniforms = value;
	}

	private void DrawThemeAmbience(SKCanvas canvas, SKRect bounds, float expansion, float cornerRadius, bool coveredByOpaqueContent = false) =>
		_painters.Ambience.DrawThemeAmbience(canvas, bounds, expansion, cornerRadius, coveredByOpaqueContent);

	private void DrawGarlandFinish(SKCanvas canvas, SKRect bounds, float cornerRadius, float notchFlare) =>
		_painters.Ambience.DrawGarlandFinish(canvas, bounds, cornerRadius, notchFlare);

	private void DrawSparkle(SKCanvas canvas, float x, float y, float radius, SKColor color) =>
		_painters.Ambience.DrawSparkle(canvas, x, y, radius, color);

	private static float GetParticleRandomFraction(int seed) => AmbiencePainter.GetParticleRandomFraction(seed);

	private void DisposePeachGlowShaders() => _painters.Ambience.DisposePeachGlowShaders();

	private void DrawSimpleProgress(BarFrame frame) => _painters.Progress.DrawSimpleProgress(frame);

	private void DrawWaveProgress(BarFrame frame) => _painters.Progress.DrawWaveProgress(frame, _playingAmount);

	private void DrawPixelProgress(BarFrame frame) => _painters.Progress.DrawPixelProgress(frame, _playingAmount);

	private void DrawCometProgress(BarFrame frame, bool playing) => _painters.Progress.DrawCometProgress(frame, playing, _playingAmount);

	private void DrawShapeProgress(BarFrame frame, string title) => _painters.Progress.DrawShapeProgress(frame, title, _playingAmount);

	private void DrawHeartProgress(BarFrame frame) => _painters.Progress.DrawHeartProgress(frame, _playingAmount);

	private void ClearCometGradientShader() => _painters.Progress.ClearCometGradientShader();

	private const float CompanionGap = 5f;

	public SKPoint? CompanionPointer
	{
		get => _painters.Companion.Pointer;
		set => _painters.Companion.Pointer = value;
	}

	private SKRect _companionVisualBounds => _painters.Companion.VisualBounds;
	private float _companionVisualOpacity => _painters.Companion.VisualOpacity;
	private bool _companionVisualVisible => _painters.Companion.VisualVisible;
	private SKImage? _tabStripSnapshot
	{
		get => _painters.PanelTabs.Snapshot;
		set => _painters.PanelTabs.Snapshot = value;
	}
	private PanelTabsPainter.TabStripKey? _tabStripSnapshotKey
	{
		get => _painters.PanelTabs.SnapshotKey;
		set => _painters.PanelTabs.SnapshotKey = value;
	}

	private float GetCompanionShift() => _painters.Companion.GetShift();
	private bool IsPointInCompanion(SKPoint point) => _painters.Companion.ContainsHit(point);

	private CompanionPainter.FrameState CreateCompanionFrameState(CardPanelController controller) =>
		new(
			Mode: controller.Mode,
			Presence: controller.Presence,
			CompactOpacity: controller.CompactOpacity,
			PrimaryActivity: controller.PrimaryActivity,
			CompanionActivity: controller.CompanionActivity,
			ActivityRevision: controller.ActivityRevision);

	internal void SyncCompanionWhileHidden(CardPanelController controller) =>
		_painters.Companion.SyncWhileHidden(CreateCompanionFrameState(controller));

	private void AdvanceCompanionAnimation(CardPanelController controller) =>
		_painters.Companion.AdvanceAnimation(CreateCompanionFrameState(controller));

	private void DrawPrimaryCompactLayer(SKCanvas canvas, SKRect bounds, CardPanelController controller,
		IslandActivity activity, float weight, MediaSnapshot media, SKImage? artwork, PanelContent content,
		DateTimeOffset now, double nowSeconds, bool registerHits, bool mediaIdleFace = false)
	{
		if (weight <= 0.001f)
			return;
		int hitsBefore = _hitRegions.Count;
		try
		{
			_painters.Companion.DrawPrimaryCompactLayer(canvas, bounds, activity, weight, media.HasSession,
				controller.CompactOpacity, content, now, nowSeconds, mediaIdleFace,
				(mediaCanvas, mediaBounds) => DrawCompactMedia(mediaCanvas, mediaBounds, controller, media, content, nowSeconds));
		}
		finally
		{
			if (!registerHits && _hitRegions.Count > hitsBefore)
				_hitRegions.RemoveRange(hitsBefore, _hitRegions.Count - hitsBefore);
		}
	}

	private void DrawCompanion(SKCanvas canvas, SKRect primaryBounds, CardPanelController controller,
		SKImage? artwork, PanelContent content, double nowSeconds)
	{
		SKPoint? pointer = CompanionPointer is { } stagePointer
			? ToPanelPoint(stagePointer.X, stagePointer.Y)
			: null;
		_painters.Companion.Draw(canvas, primaryBounds, controller.Mode, controller.Presence,
			controller.CompanionActivity, ResolveIslandSurface(controller), content, nowSeconds, pointer,
			new CompanionPainter.ArtworkTransition(artwork, _ownedArtwork, _outgoingFlipArtwork,
				_trackTransitionStart, _trackTransitionDirection));
	}

	private void DrawPanelTabs(SKCanvas canvas, SKRect bounds, CardPanelController controller, float opacity, bool recording)
	{
		uint availableMask = 0;
		foreach (CardPanel panel in CardPanelController.TabOrder)
		{
			if (controller.IsPanelAvailable(panel))
				availableMask |= 1u << (int)panel;
		}
		_painters.PanelTabs.Draw(canvas, bounds, CardPanelController.TabOrder, availableMask,
			controller.CurrentPanel, opacity, recording);
	}

	private float DrawActionButton(SKCanvas canvas, float left, float centerY, string label, GlimbarIcon? icon,
		bool primary, IslandHit hit, float opacity, SKPoint? pointer) =>
		_painters.ControlsChrome.DrawActionButton(canvas, left, centerY, label, icon, primary, hit, opacity, pointer);

	private float DrawIconButton(SKCanvas canvas, float left, float centerY, GlimbarIcon icon, IslandHit hit,
		float opacity, SKPoint? pointer, bool selected = false) =>
		_painters.ControlsChrome.DrawIconButton(canvas, left, centerY, icon, hit, opacity, pointer, selected);

	private void DrawRoundedOutline(SKCanvas canvas, SKRect bounds, float radius, float opacity) =>
		_painters.ControlsChrome.DrawButtonOutline(canvas, bounds, radius, opacity);

	private void DrawHoverHighlight(SKCanvas canvas, SKRect bounds, float radius, float hover, float opacity) =>
		_painters.ControlsChrome.DrawButtonHoverHighlight(canvas, bounds, radius, hover, opacity);

	private IDisposable BeginWidgetTileRender(double animationClock, List<TileHit> hits, float sizeScale)
	{
		bool previousLightSurface = _lightSurface;
		bool previousRenderingWidget = _renderingWidget;
		SKPoint? previousPointer = Pointer;
		double previousClock = _animationClock;
		int firstHit = _hitRegions.Count;
		ApplyThemePalette(Theme);
		Pointer = null;
		_renderingWidget = true;
		_animationClock = Math.Max(previousClock, animationClock);
		return new WidgetTileRenderScope(this, previousLightSurface, previousRenderingWidget, previousPointer,
			previousClock, firstHit, hits, sizeScale);
	}

	private void DrawMusicWidgetTile(SKCanvas canvas, SKRect bounds, float opacity, WidgetTiles tile)
	{
		if (tile == WidgetTiles.MusicCover) DrawCoverWidget(canvas, bounds, opacity);
		else DrawRecordWidget(canvas, bounds, opacity);
	}

	private sealed class WidgetTileRenderScope(IslandRenderer renderer, bool previousLightSurface, bool previousRenderingWidget,
		SKPoint? previousPointer, double previousClock, int firstHit, List<TileHit> hits, float sizeScale) : IDisposable
	{
		private bool _disposed;

		public void Dispose()
		{
			if (_disposed) return;
			_disposed = true;
			for (int i = firstHit; i < renderer._hitRegions.Count; i++)
			{
				var (hit, rect) = renderer._hitRegions[i];
				hits.Add(new TileHit(hit, new SKRect(rect.Left * sizeScale, rect.Top * sizeScale,
					rect.Right * sizeScale, rect.Bottom * sizeScale)));
			}
			IslandRenderer._lightSurface = previousLightSurface;
			renderer._renderingWidget = previousRenderingWidget;
			renderer.Pointer = previousPointer;
			renderer._animationClock = previousClock;
			if (renderer._hitRegions.Count > firstHit)
				renderer._hitRegions.RemoveRange(firstHit, renderer._hitRegions.Count - firstHit);
		}
	}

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
