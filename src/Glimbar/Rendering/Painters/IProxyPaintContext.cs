using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal interface IProxyPaintContext
{
	SKPaint FillPaint { get; }
	SKPaint TextPaint { get; }
	SKPaint HairlineStrokePaint { get; }
	SKFont CaptionFont { get; }
	SKFont BodyFont { get; }
	SKFont MonoCaptionFont { get; }
	SKColor SuccessGreen { get; }
	SKColor WarningOrange { get; }
	SKColor DangerRed { get; }
	SKColor ConnectivityBlue { get; }
	SKColor ForegroundColor { get; }
	SKColor ContrastColor { get; }
	SKColor AccentColor { get; }
	bool RenderingWidget { get; }
	bool ReduceMotion { get; }
	bool NetworkInBits { get; }
	double AnimationClock { get; }
	SKColor MutedTextColor(int alpha, float opacity);
	float ScaleByPanelFactor(float radius);
	float MeasureTextWidth(SKFont font, string text);
	string EllipsizeText(string text, SKFont font, float maxWidth);
	void DrawText(SKCanvas canvas, string text, float x, float y, SKTextAlign alignment, SKFont font, SKPaint paint);
	void DrawRoundRect(SKCanvas canvas, SKRect rect, float radius, SKPaint paint);
	bool IsPointInRect(SKPoint? pointer, SKRect bounds);
	float GetHitAlpha(IslandHit kind, bool hovered, int index = 0);
	float GetHitScale(IslandHit kind, bool pressed, int index = 0);
	bool IsPressedHit(IslandHit kind, SKPoint? pointer, SKRect bounds, int index = 0);
	void RegisterHit(IslandHit kind, SKRect bounds, int index = 0);
	void RequestRedraw();
}
