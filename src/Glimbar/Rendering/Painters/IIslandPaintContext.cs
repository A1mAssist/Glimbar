using System;
using Glimbar.Platform.Graphics;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

// Shared drawing infrastructure only. Component state and snapshots stay with each painter.
internal interface IIslandPaintContext : IProxyPaintContext
{
	ThemePalette Theme { get; }
	SKFont MonoTitleFont { get; }
	SKFont MonoBodyFont { get; }
	SKFont LargeTitleFont { get; }
	SKColor RemoveRed { get; }
	SKColor LiveGreen { get; }
	SKColor PinOrange { get; }
	SKColor SeriesBlue { get; }
	SKColor SeriesPurple { get; }
	SKColor InvertedForegroundColor { get; }
	bool StatsFahrenheit { get; }
	void ClipRoundRect(SKCanvas canvas, SKRect rect, float radius);
	SKPaint GetSolidPaintForColor(SKColor color);
	SKRect GetAspectFillRect(SKImage image, SKRect bounds);
	TilePicture? RenderTileToReusableSurface(ref SKSurface? surface, float width, float height, float scale,
		Action<SKCanvas> draw);
}
