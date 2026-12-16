using System;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private void DrawControlListPanel(SKCanvas canvas, SKRect bounds, ControlsState controls, ControlListState list,
		float opacity, SKPoint? pointer)
	{
		if (_lastControlListKind != list.Kind)
		{
			_lastControlListKind = list.Kind;
			_controlListOffset = float.NaN;
		}
		DrawControlListHeader(canvas, bounds, list, opacity, pointer);
		SKRect body = new(bounds.Left, bounds.Top + 24f, bounds.Right, bounds.Bottom);
		if (list.Kind == ControlListKind.NightLight)
		{
			DrawNightLightPanel(canvas, body, controls, opacity, pointer);
			return;
		}
		if (list.Message.Length > 0)
		{
			body.Top = DrawControlListMessage(canvas, body, list.Message, opacity);
		}
		if (list.Rows.Count > 0)
		{
			DrawControlListRows(canvas, body, list, opacity, pointer);
		}
		else
		{
			ControlListScrollMetrics = default;
		}
	}

	private void DrawControlListHeader(SKCanvas canvas, SKRect bounds, ControlListState list, float opacity, SKPoint? pointer)
	{
		float linksLeft = DrawControlListLink(canvas, GlimbarLocalization.Translate("Done"), bounds.Right, bounds.Top,
			IslandHit.ControlListClose, GetAccentColor(), opacity, pointer);
		if (list.Link.Length > 0)
		{
			linksLeft = DrawControlListLink(canvas, list.Link, linksLeft - 14f, bounds.Top,
				IslandHit.ControlListLink, GetForegroundColor(), opacity, pointer);
		}
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
		string title = EllipsizeText(list.Title, _captionFont, linksLeft - 10f - bounds.Left);
		DrawText(canvas, title, bounds.Left, bounds.Top + 14f, SKTextAlign.Left, _captionFont, _textPaint);
	}

	private float DrawControlListLink(SKCanvas canvas, string label, float right, float top, IslandHit hit,
		SKColor color, float opacity, SKPoint? pointer)
	{
		float left = right - MeasureTextWidth(_captionFont, label);
		SKRect hitBounds = new(left - 6f, top - 2f, right + 6f, top + 21f);
		float hover = GetHitAlpha(hit, IsPointInRect(pointer, hitBounds));
		float alpha = color == GetForegroundColor() ? 153f + 86f * hover : 208f + 47f * hover;
		_textPaint.Color = color.WithAlpha((byte)(alpha * opacity));
		DrawText(canvas, label, right, top + 14f, SKTextAlign.Right, _captionFont, _textPaint);
		RegisterHit(hit, hitBounds);
		return left;
	}

	private float DrawControlListMessage(SKCanvas canvas, SKRect bounds, string message, float opacity)
	{
		_textPaint.Color = GetMutedTextColor(192, opacity);
		float baseline = bounds.Top + 16f;
		foreach (string line in WrapTextLines(message, _captionFont, bounds.Width - 8f, 4))
		{
			DrawText(canvas, line, bounds.Left, baseline, SKTextAlign.Left, _captionFont, _textPaint);
			baseline += 16f;
		}
		return baseline - 6f;
	}

	private void DrawControlListRows(SKCanvas canvas, SKRect viewport, ControlListState list, float opacity, SKPoint? pointer)
	{
		const float rowHeight = 26f;
		const float gap = 2f;
		const float stride = rowHeight + gap;
		float contentHeight = list.Rows.Count * stride - gap;
		ControlListScrollMetrics = (Content: contentHeight, Viewport: viewport.Height);
		float targetOffset = ScrollGeometry.ClampOffset(list.Scroll, contentHeight, viewport.Height);
		if (float.IsNaN(_controlListOffset) || ReduceMotion || PressedHit.Kind == IslandHit.ControlListRow)
		{
			_controlListOffset = targetOffset;
		}
		_controlListOffset = EaseValueTowardsTarget(_controlListOffset, targetOffset, 22f, _frameDeltaSeconds);
		if (MathF.Abs(_controlListOffset - targetOffset) > 0.2f)
		{
			NeedsRedraw = true;
		}
		else
		{
			_controlListOffset = targetOffset;
		}

		bool canScroll = ScrollGeometry.CanScroll(contentHeight, viewport.Height);
		float rowWidth = viewport.Width - (canScroll ? 9f : 0f);
		SKRect rowsBounds = new(viewport.Left, viewport.Top, viewport.Left + rowWidth, viewport.Bottom);
		using SKRoundRect clip = new(rowsBounds, ScaleByPanelFactor(8f));
		canvas.Save();
		canvas.ClipRoundRect(clip, SKClipOperation.Intersect, antialias: true);
		for (int index = 0; index < list.Rows.Count; index++)
		{
			float top = viewport.Top + index * stride - _controlListOffset;
			SKRect rowBounds = SKRect.Create(viewport.Left, top, rowWidth, rowHeight);
			if (rowBounds.Bottom <= viewport.Top || rowBounds.Top >= viewport.Bottom) continue;

			SKRect visible = SKRect.Intersect(rowBounds, viewport);
			DrawControlListRow(canvas, rowBounds, list, index, IsPointInRect(pointer, visible), opacity);
			RegisterHit(IslandHit.ControlListRow, visible, index);
		}
		canvas.Restore();
		if (canScroll)
		{
			ScrollThumb thumb = ScrollGeometry.GetThumb(_controlListOffset, contentHeight, viewport.Height, viewport.Height, 18f);
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)(80f * opacity));
			canvas.DrawRoundRect(SKRect.Create(viewport.Right - 3f, viewport.Top + thumb.Start, 3f, thumb.Length), 1.5f, 1.5f, _fillPaint);
		}
	}

	private void DrawControlListRow(SKCanvas canvas, SKRect bounds, ControlListState list, int index, bool hovered, float opacity)
	{
		ControlListRow row = list.Rows[index];
		float hover = GetHitAlpha(IslandHit.ControlListRow, hovered, index);
		_fillPaint.Color = TranslucentWhite.WithAlpha((byte)(((row.Active ? 46f : 20f) + 18f * hover) * opacity));
		using SKRoundRect background = new(bounds, ScaleByPanelFactor(8f));
		canvas.DrawRoundRect(background, _fillPaint);
		SKColor titleColor = GetForegroundColor().WithAlpha((byte)((row.Active ? 255f : 208f) * opacity));
		SKColor iconColor = row.Active ? GetAccentColor().WithAlpha((byte)(255f * opacity)) : titleColor;
		IconPainter.DrawCenteredIcon(canvas, GetControlRowIcon(list.Kind, row), bounds.Left + 14f, bounds.MidY, 14f, iconColor);

		float textRight = bounds.Right - 9f;
		if (row.Locked)
		{
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Lock, textRight - 5f, bounds.MidY, 11f, GetMutedTextColor(144, opacity));
			textRight -= 17f;
		}
		bool showHover = hover > 0.5f && row.Hover.Length > 0 && !row.Busy;
		string detail = showHover ? row.Hover : row.Detail;
		if (detail.Length > 0)
		{
			detail = EllipsizeText(detail, _captionFont, bounds.Width * 0.45f);
			_textPaint.Color = showHover ? GetForegroundColor().WithAlpha((byte)(240f * opacity)) : GetMutedTextColor(160, opacity);
			DrawText(canvas, detail, textRight, bounds.MidY + 4f, SKTextAlign.Right, _captionFont, _textPaint);
			textRight -= MeasureTextWidth(_captionFont, detail) + 8f;
		}
		float textLeft = bounds.Left + 27f;
		_textPaint.Color = titleColor;
		DrawText(canvas, EllipsizeText(row.Title, _captionFont, textRight - textLeft), textLeft, bounds.MidY + 4f,
			SKTextAlign.Left, _captionFont, _textPaint);
	}

	private static GlimbarIcon GetControlRowIcon(ControlListKind kind, ControlListRow row) => kind switch
	{
		ControlListKind.WiFi => row.Bars switch
		{
			0 => GlimbarIcon.WifiOff,
			1 => GlimbarIcon.WifiLow,
			2 => GlimbarIcon.WifiHigh,
			_ => GlimbarIcon.Wifi,
		},
		ControlListKind.PowerPlans => row.Active ? GlimbarIcon.Check : GlimbarIcon.Zap,
		_ => GetBatteryDeviceIcon(row.Device),
	};

	private void DrawNightLightPanel(SKCanvas canvas, SKRect bounds, ControlsState controls, float opacity, SKPoint? pointer)
	{
		SKRect slider = SKRect.Create(bounds.Left, bounds.Top + 2f, bounds.Width, 54f);
		int strength = controls.NightLightStrength.GetValueOrDefault();
		float fraction = Math.Clamp(strength / 100f, 0f, 1f);
		float hover = GetHitAlpha(IslandHit.NightLightStrength,
			PressedHit.Kind == IslandHit.NightLightStrength || IsPointInRect(pointer, slider));
		using SKRoundRect track = new(slider, ScaleByPanelFactor(16f));
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)((20f + 8f * hover) * opacity));
		canvas.DrawRoundRect(track, _fillPaint);

		float fillRight = slider.Left + slider.Width * fraction;
		SKRect filled = new(slider.Left, slider.Top, fillRight, slider.Bottom);
		SKRect unfilled = new(fillRight, slider.Top, slider.Right, slider.Bottom);
		canvas.Save();
		canvas.ClipRoundRect(track, SKClipOperation.Intersect, antialias: true);
		_fillPaint.Color = _nightLightOrange.WithAlpha((byte)(255f * opacity * (controls.NightLight ? 1f : 0.45f)));
		if (fraction > 0.001f) canvas.DrawRect(filled, _fillPaint);
		canvas.Restore();

		string percentage = $"{strength}%";
		DrawNightLightStrengthLabel(unfilled, GetForegroundColor());
		DrawNightLightStrengthLabel(filled, controls.NightLight ? new SKColor(28, 18, 0) : GetForegroundColor());
		RegisterHit(IslandHit.NightLightStrength, slider);
		SKRect toggle = SKRect.Create(bounds.Left, slider.Bottom + 8f, bounds.Width, 40f);
		DrawToggleRow(canvas, toggle, GlimbarLocalization.Translate("Night light"), GlimbarIcon.Moon, _nightLightOrange,
			controls.NightLight, IslandHit.NightLightToggle, opacity, pointer);

		void DrawNightLightStrengthLabel(SKRect clip, SKColor color)
		{
			canvas.Save();
			canvas.ClipRect(clip);
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Moon, slider.Left + 22f, slider.MidY, 17f,
				color.WithAlpha((byte)(255f * opacity)));
			_textPaint.Color = color.WithAlpha((byte)(240f * opacity));
			DrawText(canvas, GlimbarLocalization.Translate("Strength"), slider.Left + 40f, slider.MidY + 4f,
				SKTextAlign.Left, _captionFont, _textPaint);
			DrawText(canvas, percentage, slider.Right - 16f, slider.MidY + 4f, SKTextAlign.Right, _monoCaptionFont, _textPaint);
			canvas.Restore();
		}
	}

	private void DrawToggleRow(SKCanvas canvas, SKRect bounds, string title, GlimbarIcon icon, SKColor color,
		bool isOn, IslandHit hit, float opacity, SKPoint? pointer)
	{
		float hover = GetHitAlpha(hit, IsPointInRect(pointer, bounds));
		using SKRoundRect background = new(bounds, ScaleByPanelFactor(14f));
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)((20f + 12f * hover) * opacity));
		canvas.DrawRoundRect(background, _fillPaint);
		if (isOn)
		{
			_fillPaint.Color = color.WithAlpha((byte)(60f * opacity));
			canvas.DrawRoundRect(background, _fillPaint);
		}
		SKPoint center = new(bounds.Left + 22f, bounds.MidY);
		_fillPaint.Color = isOn ? color.WithAlpha((byte)(255f * opacity)) : GetContrastColor().WithAlpha((byte)(28f * opacity));
		canvas.DrawCircle(center, 12f, _fillPaint);
		IconPainter.DrawCenteredIcon(canvas, icon, center.X, center.Y, 14f,
			(isOn ? SKColors.White : GetForegroundColor()).WithAlpha((byte)(255f * opacity)));
		string status = GlimbarLocalization.Translate(isOn ? "On" : "Off");
		_textPaint.Color = GetMutedTextColor(160, opacity);
		DrawText(canvas, status, bounds.Right - 14f, bounds.MidY + 4f, SKTextAlign.Right, _captionFont, _textPaint);
		float titleLeft = bounds.Left + 42f;
		float titleWidth = bounds.Right - 22f - MeasureTextWidth(_captionFont, status) - titleLeft;
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
		DrawText(canvas, EllipsizeText(title, _captionFont, titleWidth), titleLeft, bounds.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
		RegisterHit(hit, bounds);
	}
}
