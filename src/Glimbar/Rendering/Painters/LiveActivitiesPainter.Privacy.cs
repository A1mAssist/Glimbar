using System;
using System.Collections.Generic;
using Glimbar.Core.Activities;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed partial class LiveActivitiesPainter
{
	internal void DrawPrivacyDot(SKCanvas canvas, SKRect bounds, float opacity, PrivacySnapshot privacy)
	{
		if (privacy.Any)
		{
			_fillPaint.Color = ((privacy.Camera || privacy.Screen) ? _dangerRed : _warningOrange).WithAlpha((byte)(240f * opacity));
			canvas.DrawCircle(bounds.Right - 12f, bounds.MidY, _metrics.PrivacyDotRadius, _fillPaint);
		}
	}

	internal void DrawPrivacyRow(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content, float tabStripLeft)
	{
		PrivacySnapshot privacySnapshot = content.Privacy;
		if (!privacySnapshot.Any || opacity < 0.01f)
		{
			return;
		}
		float centerY = bounds.Top + _metrics.TabsTop + _metrics.TabSize / 2f;
		float centerX = bounds.Left + 22f;
		if (!(centerX + _metrics.TabSpacing / 2f > tabStripLeft))
		{
			bool cameraOrScreen = privacySnapshot.Camera || privacySnapshot.Screen;
			_fillPaint.Color = (cameraOrScreen ? _dangerRed : _warningOrange).WithAlpha((byte)(240f * opacity));
			canvas.DrawCircle(centerX, centerY, _metrics.PrivacyDotRadius, _fillPaint);
			SKRect hitBounds = SKRect.Create(centerX - _metrics.TabSpacing / 2f, bounds.Top, _metrics.TabSpacing, _metrics.TabsTop + _metrics.TabSize + 8f);
			RegisterHit(IslandHit.PrivacyDot, hitBounds);
			float hover = GetHitAlpha(IslandHit.PrivacyDot, IsPointInRect(GetPanelPointer(), hitBounds));
			if (!(hover <= 0.003f))
			{
				DrawSensorUsage(canvas, bounds, centerX, centerY + _metrics.TabSize / 2f + 8f, opacity * hover, privacySnapshot, content.PrivacyApps ?? Array.Empty<SensorUse>());
			}
		}
	}

	private void DrawSensorUsage(SKCanvas canvas, SKRect bounds, float left, float top, float opacity, PrivacySnapshot privacy, IReadOnlyList<SensorUse> sensors)
	{
		List<string> lines = new List<string>(3);
		foreach (var group in SensorActivityReader.GroupBySensor(sensors, PackageDisplayNameResolver.GetDisplayName))
		{
			Sensor sensor = group.Sensor;
			IReadOnlyList<string> apps = group.Apps;
			string label = sensor switch
			{
				Sensor.Screen => GlimbarLocalization.Translate("Screen capture"),
				Sensor.Camera => GlimbarLocalization.Translate("Camera"),
				_ => GlimbarLocalization.Translate("Microphone"),
			};
			lines.Add(GlimbarLocalization.TranslateFormat("{0}: {1}", label, string.Join(", ", apps)));
		}
		if (lines.Count == 0)
		{
			lines.Add(GlimbarLocalization.Translate(privacy.Label));
		}
		float maxWidth = bounds.Width - 2f * (left - bounds.Left - 8f);
		float contentWidth = 0f;
		for (int lineIndex = 0; lineIndex < lines.Count; lineIndex++)
		{
			lines[lineIndex] = EllipsizeText(lines[lineIndex], _captionFont, maxWidth - 20f);
			contentWidth = MathF.Max(contentWidth, MeasureTextWidth(_captionFont, lines[lineIndex]));
		}
		SKRect rect = SKRect.Create(left - 8f, top, contentWidth + 20f, (float)lines.Count * 16f + 14f - 4f);
		_fillPaint.Color = new SKColor(22, 22, 24).WithAlpha((byte)(242f * opacity));
		DrawRoundRect(canvas, rect, ScaleByPanelFactor(9f), _fillPaint);
		_hairlineStrokePaint.StrokeWidth = 1f;
		_hairlineStrokePaint.Color = GetContrastColor().WithAlpha((byte)(36f * opacity));
		DrawRoundRect(canvas, SKRect.Inflate(rect, -0.5f, -0.5f), ScaleByPanelFactor(8.5f), _hairlineStrokePaint);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
		for (int row = 0; row < lines.Count; row++)
		{
			DrawText(canvas, lines[row], rect.Left + 10f, rect.Top + 7f + 9f + (float)row * 16f, SKTextAlign.Left, _captionFont, _textPaint);
		}
	}
}
