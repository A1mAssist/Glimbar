using System.Globalization;
using Glimbar.Core.Formatting;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal abstract class WidgetPainterBase(IIslandPaintContext context) : IslandPainterBase(context)
{
	protected void DrawWidgetCornerLabel(SKCanvas canvas, string label, float right, SKRect bounds, float opacity)
	{
		_textPaint.Color = GetAccentColor().WithAlpha((byte)(255f * opacity));
		DrawText(canvas, label.ToUpper(CultureInfo.CurrentCulture), right, bounds.Top + 19f, SKTextAlign.Right,
			_captionFont, _textPaint);
	}

	protected void DrawWidgetEmptyState(SKCanvas canvas, SKRect bounds, GlimbarIcon icon, string message, float opacity)
	{
		IconPainter.DrawCenteredIcon(canvas, icon, bounds.MidX, bounds.MidY - 8f, 18f, GetMutedTextColor(153, opacity));
		_textPaint.Color = GetMutedTextColor(153, opacity);
		DrawText(canvas, EllipsizeText(message, _captionFont, bounds.Width - 20f), bounds.MidX, bounds.MidY + 16f,
			SKTextAlign.Center, _captionFont, _textPaint);
	}

	protected SKColor ResolveTileInkColor(string preset) =>
		DatePartFormatter.ResolveHexColor(preset) is { } hex && SKColor.TryParse(hex, out var color)
			? color
			: GetAccentColor();
}
