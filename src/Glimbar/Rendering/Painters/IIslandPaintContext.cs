using System;
using System.Collections.Generic;
using Glimbar.Core.Widgets;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

// Shared drawing infrastructure only. Component state and snapshots stay with each painter.
internal interface IIslandPaintContext : IProxyPaintContext
{
	ThemePalette Theme { get; }
	SKFont MonoTitleFont { get; }
	SKFont MonoBodyFont { get; }
	SKFont LargeTitleFont { get; }
	SKFont TitleFont { get; }
	SKColor RemoveRed { get; }
	SKColor LiveGreen { get; }
	SKColor PinOrange { get; }
	SKColor SeriesBlue { get; }
	SKColor SeriesPurple { get; }
	SKColor InvertedForegroundColor { get; }
	bool StatsFahrenheit { get; }
	IslandSide Side { get; }
	bool OverlayBars { get; }
	bool ClearSurface { get; }
	IslandMetrics Metrics { get; }
	float FrameDeltaSeconds { get; }
	SKPoint? PanelPointer { get; }
	SKColor SubtleWhite { get; }
	SKColor TranslucentWhite { get; }
	string[] WrapPreviewText(string text, SKFont font, float width, int maxLines);
	float MeasureSpacedText(SKFont font, string text, float spacing);
	void DrawCenteredSpacedText(SKCanvas canvas, string text, float x, float y, SKFont font, float spacing);
	void DrawLeftAlignedSpacedText(SKCanvas canvas, string text, float x, float y, SKFont font, float spacing);
	int HitRegionCount { get; }
	void ClipHitRegions(int first, SKRect clip);
	IReadOnlyList<string> WrapTextLines(string text, SKFont font, float maxWidth, int maxLines);
	IslandRenderer.TextShape GetOrCreateTextShape(string text, SKFont font);
	float GetAlignedTextLeft(float x, float width, SKTextAlign alignment);
	float EaseValueTowardsTarget(float current, float target, float rate, float deltaSeconds);
	bool IsAnimationPending(float current, float target);
	Hit PressedHit { get; }
	SKColor TilePositiveGreen { get; }
	SKColor TileNegativeRed { get; }
	void RequestAnimationFrameIfMotionEnabled(string asker);
	void ClipRoundRect(SKCanvas canvas, SKRect rect, float radius);
	SKPaint GetSolidPaintForColor(SKColor color);
	SKRect GetAspectFillRect(SKImage image, SKRect bounds);
	SKColor GetIconTint(SKImage? image, SKColor color);
	SKPaint GetGlowPaintForColor(float blurRadius, SKColor color);
	bool CanRenderWithTypeface(string text, SKFont font);
	TilePicture? RenderTileToReusableSurface(ref SKSurface? surface, float width, float height, float scale,
		Action<SKCanvas> draw);
	void DrawNotificationHudContent(SKCanvas canvas, SKRect bounds, float opacity, HudContent hud);
	bool TryDrawUncachedGlassSurface(SKCanvas canvas, SKPath path, SKRect bounds, float radius);
	bool TryDrawUncachedChromaSurface(SKCanvas canvas, SKPath path, SKRect bounds, float radius, ChromaFinish finish);
	void DrawGlassHighlight(SKCanvas canvas, SKPath path, SKRect bounds);
	float GetGlassEdgeStrength(SKRect bounds);
	void UseDarkSurface();
	float GetPressBounce(IslandHit kind);
	void RequestAnimationFrame(string asker);
	IDisposable BeginWidgetTileRender(double animationClock, List<TileHit> hits, float sizeScale);
	void DrawMusicWidgetTile(SKCanvas canvas, SKRect bounds, float opacity, WidgetTiles tile);
	void DrawGlassHighlightRect(SKCanvas canvas, SKRect bounds, float radius, bool isWidget = false);
	float DrawActionButton(SKCanvas canvas, float left, float centerY, string label, GlimbarIcon? icon, bool primary, IslandHit hit, float opacity, SKPoint? pointer);
	float DrawIconButton(SKCanvas canvas, float left, float centerY, GlimbarIcon icon, IslandHit hit, float opacity, SKPoint? pointer, bool selected = false);
	void DrawProgressStyle(IslandRenderer.BarFrame frame, string style, string title, bool playing);
	bool IsHitAnimationIdle(IslandHit kind);
}
