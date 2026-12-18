using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed class CalculatorWidgetPainter(IIslandPaintContext context) : WidgetPainterBase(context)
{
	internal void Draw(SKCanvas canvas, SKRect bounds, float opacity, WidgetExtras extras)
	{
		RegisterHit(IslandHit.CalcOpen, bounds);
		if (extras.CalcAnswer.Length == 0)
		{
			DrawWidgetEmptyState(canvas, bounds, GlimbarIcon.Calculator, GlimbarLocalization.Translate("Click to calculate"), opacity);
			return;
		}
		float left = bounds.Left + 12f;
		float right = bounds.Right - 12f;
		_textPaint.Color = GetMutedTextColor(153, opacity);
		DrawText(canvas, EllipsizeText(extras.CalcLine, _captionFont, right - left - 16f), left, bounds.Top + 19f, SKTextAlign.Left, _captionFont, _textPaint);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		string answer = extras.CalcAnswer;
		SKFont answerFont = ((MeasureTextWidth(_monoTitleFont, answer) <= right - left) ? _monoTitleFont : _monoBodyFont);
		DrawText(canvas, EllipsizeText(answer, answerFont, right - left), left, bounds.Bottom - 14f, SKTextAlign.Left, answerFont, _textPaint);
	}
}
