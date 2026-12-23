using System;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using SkiaSharp;

namespace Glimbar.Windowing;

internal sealed partial class TourStageRenderer
{
	private void DrawScene(SKCanvas canvas, double now)
	{
		canvas.Clear(new SKColor(0, 0, 0, 184));
		DateTimeOffset timestamp = DateTimeOffset.Now;
		if (IsFeatureScene)
		{
			DrawFeatureScene(canvas, now);
			canvas.Save();
			canvas.Translate(_cardLeft * _dpiScale, _cardTop * _dpiScale);
			canvas.Scale(_dpiScale);
			DrawCard(canvas);
			canvas.Restore();
			return;
		}
		MediaSnapshot media = CreateMedia(timestamp);
		_panels.SetCompactMediaTitleWidth(_island.MeasureCompactMediaWidth(media, _panels.CompactArtworkInset));
		PanelContent content = CreateContent(_kind, timestamp);
		_island.UseCpuChroma = _composition.UsesSoftwareAdapter || D3D12CompositionRenderer.IsSoftwareRenderingForced();
		_island.MediaLevel = 0.42f + 0.34f * MathF.Sin((float)now * 2.3f);
		_island.MusicVolume = new MusicVolume(true, 0.68f, false, double.NegativeInfinity);
		_island.MediaMeterAvailable = true;

		float islandOffsetX = _widthPx / 2f - IslandSurfaceWidth * _dpiScale / 2f;
		canvas.Save();
		canvas.Translate(islandOffsetX, 0f);
		_island.DrawFrame(canvas, _dpiScale, IslandSurfaceWidth, _panels, media, _cover, default,
			content, timestamp, now + 5.0);
		canvas.Restore();
		DrawIslandHighlight(canvas, now, islandOffsetX);

		if (_kind == TourArtworkKind.TaskbarTray)
		{
			DrawTaskbar(canvas, now);
		}

		canvas.Save();
		canvas.Translate(_cardLeft * _dpiScale, _cardTop * _dpiScale);
		canvas.Scale(_dpiScale);
		DrawCard(canvas);
		canvas.Restore();
	}

	private void DrawIslandHighlight(SKCanvas canvas, double now, float islandOffsetX)
	{
		SKRect bounds = _island.GetIslandBounds(_panels, IslandSurfaceWidth);
		bounds.Offset(islandOffsetX / _dpiScale, 0f);
		float radius = MathF.Min(_panels.CornerRadius * _island.OpenScale, MathF.Min(bounds.Width, bounds.Height) / 2f);
		DrawHighlight(canvas, bounds, radius, 6f, HighlightPulse(now));
	}

	private void DrawTaskbar(SKCanvas canvas, double now)
	{
		_taskbar.UseCpuChroma = _composition.UsesSoftwareAdapter || D3D12CompositionRenderer.IsSoftwareRenderingForced();
		TaskbarScene frameScene = _taskbarScene with { Now = DateTime.Now };
		bool hover = now - _stepStartedSeconds >= 0.3;
		var pointer = hover && _ownTraySlotIndex >= 0
			? new TaskbarPointer(_ownTraySlotIndex, -1, null, 0f)
			: TaskbarPointer.None;
		canvas.Save();
		canvas.Translate(0f, (_heightDip - TaskbarSurfaceHeight) * _dpiScale);
		_taskbar.DrawTaskbar(canvas, _dpiScale, _widthDip, TaskbarSurfaceHeight, frameScene,
			_taskbarLayout, _taskbarLayout.Width, pointer, clear: false);
		canvas.Restore();
		SKRect tray = GetTraySlotLogicalBounds();
		tray.Offset(0f, _heightDip - TaskbarSurfaceHeight);
		DrawHighlight(canvas, tray, 9f, 4f, HighlightPulse(now));
	}

	private static float HighlightPulse(double now) => 0.82f + 0.18f * MathF.Sin((float)now * 3.1f);

	private void DrawHighlight(SKCanvas canvas, SKRect bounds, float radius, float inflate, float pulse)
	{
		SKRect outline = SKRect.Inflate(bounds, inflate, inflate);
		outline.Left = MathF.Max(4f, outline.Left);
		outline.Top = MathF.Max(4f, outline.Top);
		outline.Right = MathF.Min(_widthDip - 4f, outline.Right);
		outline.Bottom = MathF.Min(_heightDip - 4f, outline.Bottom);
		float outlineRadius = MathF.Min(radius + inflate, MathF.Min(outline.Width, outline.Height) / 2f);

		canvas.Save();
		canvas.Scale(_dpiScale);
		_fillPaint.Style = SKPaintStyle.Stroke;
		_fillPaint.StrokeWidth = 10f;
		_fillPaint.Color = _theme.Accent.WithAlpha((byte)(32f * pulse));
		canvas.DrawRoundRect(outline, outlineRadius, outlineRadius, _fillPaint);
		_fillPaint.StrokeWidth = 4.5f;
		_fillPaint.Color = _theme.Accent.WithAlpha((byte)(98f * pulse));
		canvas.DrawRoundRect(outline, outlineRadius, outlineRadius, _fillPaint);
		_fillPaint.StrokeWidth = 2.4f;
		_fillPaint.Color = _theme.Accent.WithAlpha(248);
		canvas.DrawRoundRect(outline, outlineRadius, outlineRadius, _fillPaint);
		_fillPaint.StrokeWidth = 0.8f;
		_fillPaint.Color = new SKColor(255, 255, 255, 108);
		SKRect innerRect = SKRect.Inflate(outline, -1.2f, -1.2f);
		float innerRadius = MathF.Max(1f, outlineRadius - 1.2f);
		canvas.DrawRoundRect(innerRect, innerRadius, innerRadius, _fillPaint);
		canvas.Restore();
		_fillPaint.Style = SKPaintStyle.Fill;
	}

	private SKRect GetTraySlotLogicalBounds()
	{
		float slotOrigin = TaskbarOverlayRenderer.GetSlotOriginX(_widthDip, _taskbarLayout, _dpiScale);
		foreach (PlacedSlot placed in _taskbarLayout.Slots)
		{
			if (placed.Slot.Kind == TaskbarSlotKind.Tray && placed.Slot.Index == _ownTrayIndex)
			{
				return SKRect.Create(slotOrigin + placed.X, _barBounds.Top, placed.Slot.Width, _barBounds.Height);
			}
		}
		return SKRect.Create(_widthDip / 2f - 20f, _barBounds.Top, 40f, _barBounds.Height);
	}

	private SKRect GetIslandBoundsLogical()
	{
		SKRect bounds = _island.GetIslandBounds(_panels, IslandSurfaceWidth);
		bounds.Offset(_widthDip / 2f - IslandSurfaceWidth / 2f, 0f);
		return bounds;
	}

	private SKRect GetTrayBoundsLogical()
	{
		SKRect bounds = GetTraySlotLogicalBounds();
		bounds.Offset(0f, _heightDip - TaskbarSurfaceHeight);
		return bounds;
	}

	private int FindOwnTraySlotIndex()
	{
		for (int index = 0; index < _taskbarLayout.Slots.Count; index++)
		{
			PlacedSlot placed = _taskbarLayout.Slots[index];
			if (placed.Slot.Kind == TaskbarSlotKind.Tray && placed.Slot.Index == _ownTrayIndex)
			{
				return index;
			}
		}
		return -1;
	}

	private void DrawCard(SKCanvas canvas)
	{
		SKRect card = SKRect.Create(0f, 0f, CardWidth, _cardHeight);
		_fillPaint.Style = SKPaintStyle.Fill;
		_fillPaint.Color = _surfaceColor;
		canvas.DrawRoundRect(card, CardCornerRadius, CardCornerRadius, _fillPaint);
		_strokePaint.StrokeWidth = 1f;
		_strokePaint.Color = _borderColor;
		SKRect borderRect = SKRect.Inflate(card, -0.5f, -0.5f);
		canvas.DrawRoundRect(borderRect, CardCornerRadius - 0.5f, CardCornerRadius - 0.5f, _strokePaint);

		float top = CardPadding;
		foreach (string line in _titleLines)
		{
			float baseline = BaselineForTop(top, TitleLineHeight, TitleFontSize, SKFontStyleWeight.SemiBold);
			DrawText(canvas, line, CardPadding, baseline, TitleFontSize, SKFontStyleWeight.SemiBold, _primaryTextColor);
			top += TitleLineHeight;
		}
		top += 8f;
		foreach (string line in _bodyLines)
		{
			float baseline = BaselineForTop(top, BodyLineHeight, BodyFontSize, SKFontStyleWeight.Normal);
			DrawText(canvas, line, CardPadding, baseline, BodyFontSize, SKFontStyleWeight.Normal, _secondaryTextColor);
			top += BodyLineHeight;
		}

		float captionBaseline = BaselineForTop(_footerTop, ButtonHeight, CaptionFontSize, SKFontStyleWeight.Normal);
		DrawText(canvas, _counterText, CardPadding, captionBaseline, CaptionFontSize, SKFontStyleWeight.Normal, _secondaryTextColor);
		DrawButton(canvas, _skipButtonLocal, _skipLabel, primary: false, _hoveredButton == TourButton.Skip);
		DrawButton(canvas, _nextButtonLocal, _nextLabel, primary: true, _hoveredButton == TourButton.Next);
	}

	private void DrawButton(SKCanvas canvas, SKRect bounds, string label, bool primary, bool hovered)
	{
		float radius = bounds.Height / 2f;
		_fillPaint.Style = SKPaintStyle.Fill;
		if (primary)
		{
			_fillPaint.Color = hovered ? _hoverFillColor : _accentFillColor;
			canvas.DrawRoundRect(bounds, radius, radius, _fillPaint);
		}
		else
		{
			if (hovered)
			{
				_fillPaint.Color = _rowHoverColor;
				canvas.DrawRoundRect(bounds, radius, radius, _fillPaint);
			}
			_strokePaint.StrokeWidth = 1f;
			_strokePaint.Color = _borderColor;
			canvas.DrawRoundRect(SKRect.Inflate(bounds, -0.5f, -0.5f), radius - 0.5f, radius - 0.5f, _strokePaint);
		}
		float width = MeasureText(label, ButtonFontSize, SKFontStyleWeight.SemiBold);
		SKFont font = GetFont(BaseTypeface(SKFontStyleWeight.SemiBold), ButtonFontSize);
		float baseline = bounds.MidY - (font.Metrics.Ascent + font.Metrics.Descent) / 2f;
		SKColor textColor = primary ? _onAccentTextColor : _primaryTextColor;
		DrawText(canvas, label, bounds.MidX - width / 2f, baseline, ButtonFontSize, SKFontStyleWeight.SemiBold, textColor);
	}

	private bool ShouldShowHandCursor(int pixelX, int pixelY) =>
		HitTestButton(pixelX / _dpiScale, pixelY / _dpiScale) != TourButton.None;

	private TourButton HitTestButton(float x, float y)
	{
		SKRect next = SKRect.Create(_cardLeft + _nextButtonLocal.Left, _cardTop + _nextButtonLocal.Top,
			_nextButtonLocal.Width, _nextButtonLocal.Height);
		if (next.Contains(x, y))
		{
			return TourButton.Next;
		}
		SKRect skip = SKRect.Create(_cardLeft + _skipButtonLocal.Left, _cardTop + _skipButtonLocal.Top,
			_skipButtonLocal.Width, _skipButtonLocal.Height);
		return skip.Contains(x, y) ? TourButton.Skip : TourButton.None;
	}
}
