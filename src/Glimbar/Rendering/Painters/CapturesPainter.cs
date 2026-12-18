using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Integrations;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal readonly record struct CaptureViewState(bool GridView, float Position, int TargetIndex, int SelectedIndex, float ScrollOffset, float ScrollTarget);

internal sealed class CapturesPainter(IIslandPaintContext context) : IslandPainterBase(context)
{
	private static readonly (GlimbarIcon Icon, string Label, IslandHit Hit)[] CaptureActions =
	[
		(GlimbarIcon.Copy, "Copy", IslandHit.CaptureCopy),
		(GlimbarIcon.Folder, "Folder", IslandHit.CaptureFolder),
		(GlimbarIcon.ExternalLink, "Open", IslandHit.CaptureOpen)
	];
	internal float MaxCaptureScroll { get; private set; }
	internal float CaptureRowStride { get; private set; } = 60f;

	private static string GetCaptureKindLabel(CaptureKind kind)
	{
		return kind switch
		{
			CaptureKind.Screenshot => GlimbarLocalization.Translate("Screenshots"),
			CaptureKind.Snip => GlimbarLocalization.Translate("Snips"),
			_ => GlimbarLocalization.Translate("Recordings"),
		};
	}

	internal void DrawCapturePanel(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content, CaptureViewState view, CaptureKind kind)
	{
		SKRect body = new SKRect(bounds.Left + 16f, bounds.Top + 28f, bounds.Right - 16f, bounds.Bottom - 12f);
		IReadOnlyList<CaptureItem> captures = content.Launcher.Captures?.Invoke(kind) ?? Array.Empty<CaptureItem>();
		DrawCaptureToolbar(canvas, body, kind, view.GridView, opacity);
		SKRect viewport = new SKRect(body.Left, body.Top + 24f + 6f, body.Right, body.Bottom - 38f);
		if (captures.Count == 0)
		{
			DrawCaptureEmptyState(canvas, viewport, kind, opacity);
		}
		else if (view.GridView)
		{
			DrawCaptureList(canvas, bounds, viewport, captures, content, view, opacity);
		}
		else
		{
			DrawCaptureGallery(canvas, bounds, viewport, captures, content, view, opacity);
		}
		DrawCaptureFooter(canvas, body, kind, captures.Count, view, content.Launcher, opacity);
	}

	private void DrawCaptureToolbar(SKCanvas canvas, SKRect bounds, CaptureKind kind, bool gridView, float opacity)
	{
		float centerY = bounds.Top + 12f;
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.ChevronLeft, bounds.Left + 7f, centerY, 16f, GetForegroundColor().WithAlpha((byte)(204f * opacity)));
		RegisterHit(IslandHit.CaptureBack, SKRect.Create(bounds.Left - 6f, bounds.Top - 2f, 30f, 28f));
		IconPainter.DrawCenteredIcon(canvas, gridView ? GlimbarIcon.GalleryHorizontal : GlimbarIcon.LayoutGrid, bounds.Right - 9f, centerY, 15f, GetForegroundColor().WithAlpha((byte)(204f * opacity)));
		RegisterHit(IslandHit.CaptureGridToggle, SKRect.Create(bounds.Right - 24f, bounds.Top - 2f, 30f, 28f));
		CaptureKind[] kinds = new CaptureKind[3]
		{
			CaptureKind.Screenshot,
			CaptureKind.Snip,
			CaptureKind.Recording
		};
		float[] tabWidths = kinds.Select((CaptureKind captureKind) => MeasureTextWidth(_captionFont, GetCaptureKindLabel(captureKind)) + 20f).ToArray();
		float tabLeft = bounds.MidX - (tabWidths.Sum() + 4f * (float)(kinds.Length - 1)) / 2f;
		for (int index = 0; index < kinds.Length; index++)
		{
			SKRect tab = SKRect.Create(tabLeft, centerY - 11f, tabWidths[index], 22f);
			bool selected = kinds[index] == kind;
			if (selected)
			{
				_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(31f * opacity));
				DrawRoundRect(canvas, tab, ScaleByPanelFactor(11f), _fillPaint);
			}
			_textPaint.Color = (selected ? GetForegroundColor().WithAlpha((byte)(242f * opacity)) : GetMutedTextColor(140, opacity));
			DrawText(canvas, GetCaptureKindLabel(kinds[index]), tab.MidX, centerY + 4f, SKTextAlign.Center, _captionFont, _textPaint);
			RegisterHit(IslandHit.CaptureTab, tab, (int)kinds[index]);
			tabLeft += tabWidths[index] + 4f;
		}
	}

	private void DrawCaptureEmptyState(SKCanvas canvas, SKRect bounds, CaptureKind kind, float opacity)
	{
		IconPainter.DrawCenteredIcon(canvas, kind switch
		{
			CaptureKind.Screenshot => GlimbarIcon.Camera,
			CaptureKind.Snip => GlimbarIcon.Scissors,
			_ => GlimbarIcon.Video,
		}, bounds.MidX, bounds.MidY - 22f, 24f, GetForegroundColor().WithAlpha((byte)(128f * opacity)));
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(204f * opacity));
		DrawText(canvas, kind switch
		{
			CaptureKind.Screenshot => GlimbarLocalization.Translate("No screenshots yet"),
			CaptureKind.Snip => GlimbarLocalization.Translate("No snips yet"),
			_ => GlimbarLocalization.Translate("No recordings yet"),
		}, bounds.MidX, bounds.MidY + 10f, SKTextAlign.Center, _titleFont, _textPaint);
		_textPaint.Color = GetMutedTextColor(153, opacity);
		DrawText(canvas, GlimbarLocalization.Translate("Make one below and it shows up here."), bounds.MidX, bounds.MidY + 28f, SKTextAlign.Center, _bodyFont, _textPaint);
	}

	private void DrawCaptureGallery(SKCanvas canvas, SKRect panelBounds, SKRect viewport, IReadOnlyList<CaptureItem> captures, PanelContent content, CaptureViewState view, float opacity)
	{
		float position = view.Position;
		float cardWidth = MathF.Min(212f, viewport.Width * 0.58f);
		float cardHeight = MathF.Min(cardWidth * 9f / 16f, viewport.Height - 6f);
		if (cardHeight < 12f)
		{
			return;
		}
		cardWidth = cardHeight * 16f / 9f;
		float perspectiveDistance = cardWidth * 1.7f;
		canvas.Save();
		canvas.ClipRect(new SKRect(panelBounds.Left + 6f, viewport.Top - 4f, panelBounds.Right - 6f, viewport.Bottom + 4f));
		foreach (int index in CoverFlowLayout.GetPaintOrder(captures.Count, position))
		{
			CoverFlowPlace placement = CoverFlowLayout.CalculatePlacement((float)index - position);
			if (!(placement.Alpha <= 0.01f))
			{
				float centerX = viewport.MidX + placement.X * cardWidth;
				float centerY = viewport.MidY;
				float turnRadians = placement.Turn * 50f * MathF.PI / 180f;
				bool isTarget = index == view.TargetIndex;
				canvas.Save();
				canvas.Translate(centerX, centerY);
				canvas.Concat(new SKMatrix(MathF.Cos(turnRadians), 0f, 0f, 0f, 1f, 0f, MathF.Sin(turnRadians) / perspectiveDistance, 0f, 1f));
				canvas.Scale(placement.Scale);
				SKRect localBounds = SKRect.Create((0f - cardWidth) / 2f, (0f - cardHeight) / 2f, cardWidth, cardHeight);
				DrawCaptureCard(canvas, localBounds, captures[index], content, opacity * placement.Alpha, isTarget && view.SelectedIndex == index, true);
				canvas.Restore();
				float hitHalfWidth = cardWidth * placement.Scale * MathF.Max(MathF.Cos(turnRadians), 0.45f) / 2f;
				SKRect hitBounds = new SKRect(centerX - hitHalfWidth, centerY - cardHeight * placement.Scale / 2f, centerX + hitHalfWidth, centerY + cardHeight * placement.Scale / 2f);
				RegisterHit(IslandHit.CaptureCard, hitBounds, index);
				if (isTarget && view.SelectedIndex == index)
				{
					RegisterCaptureQuickActionHits(new SKRect(centerX - cardWidth / 2f, centerY - cardHeight / 2f, centerX + cardWidth / 2f, centerY + cardHeight / 2f), true);
				}
			}
		}
		canvas.Restore();
		int targetIndex = Math.Clamp(view.TargetIndex, 0, captures.Count - 1);
		if (targetIndex > 0)
		{
			DrawRoundIconButton(canvas, new SKPoint(viewport.Left + 14f, viewport.MidY), GlimbarIcon.ChevronLeft, IslandHit.CapturePrevious, opacity);
		}
		if (targetIndex < captures.Count - 1)
		{
			DrawRoundIconButton(canvas, new SKPoint(viewport.Right - 14f, viewport.MidY), GlimbarIcon.ChevronRight, IslandHit.CaptureNext, opacity);
		}
	}

	private void DrawRoundIconButton(SKCanvas canvas, SKPoint center, GlimbarIcon icon, IslandHit hit, float opacity)
	{
		_fillPaint.Color = SKColors.Black.WithAlpha((byte)(166f * opacity));
		canvas.DrawCircle(center, 14f, _fillPaint);
		_hairlineStrokePaint.StrokeWidth = 1f;
		_hairlineStrokePaint.Color = GetForegroundColor().WithAlpha((byte)(51f * opacity));
		canvas.DrawCircle(center, 14f, _hairlineStrokePaint);
		IconPainter.DrawCenteredIcon(canvas, icon, center.X, center.Y, 16f, GetForegroundColor().WithAlpha((byte)(242f * opacity)));
		RegisterHit(hit, SKRect.Create(center.X - 14f - 4f, center.Y - 14f - 4f, 36f, 36f));
	}

	private void DrawCaptureList(SKCanvas canvas, SKRect panelBounds, SKRect viewport, IReadOnlyList<CaptureItem> captures, PanelContent content, CaptureViewState view, float opacity)
	{
		float cardWidth = (viewport.Width - 18f) / 4f;
		float cardHeight = cardWidth * 9f / 16f;
		int rows = (captures.Count + 4 - 1) / 4;
		CaptureRowStride = cardHeight + 6f;
		MaxCaptureScroll = MathF.Max(0f, (float)rows * CaptureRowStride - 6f - viewport.Height);
		float scroll = view.ScrollOffset;
		canvas.Save();
		canvas.ClipRect(viewport);
		for (int index = 0; index < captures.Count; index++)
		{
			float top = viewport.Top + (float)(index / 4) * CaptureRowStride - scroll;
			if (!(top > viewport.Bottom) && !(top + cardHeight < viewport.Top))
			{
				SKRect cardBounds = SKRect.Create(viewport.Left + (float)(index % 4) * (cardWidth + 6f), top, cardWidth, cardHeight);
				bool selected = view.SelectedIndex == index;
				DrawCaptureCard(canvas, cardBounds, captures[index], content, opacity, selected, false);
				SKRect visibleBounds = SKRect.Intersect(cardBounds, viewport);
				if (!visibleBounds.IsEmpty)
				{
					RegisterHit(IslandHit.CaptureCard, visibleBounds, index);
				}
				if (selected && cardBounds.Top >= viewport.Top - 1f && cardBounds.Bottom <= viewport.Bottom + 1f)
				{
					RegisterCaptureQuickActionHits(cardBounds, false);
				}
			}
		}
		canvas.Restore();
		if (MaxCaptureScroll > 0f)
		{
			float height = viewport.Height;
			float thumbHeight = MathF.Max(18f, height * viewport.Height / (viewport.Height + MaxCaptureScroll));
			float thumbTop = viewport.Top + (height - thumbHeight) * (Math.Clamp(scroll, 0f, MaxCaptureScroll) / MaxCaptureScroll);
			_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(64f * opacity));
			DrawRoundRect(canvas, SKRect.Create(panelBounds.Right - 7f, thumbTop, 2f, thumbHeight), 1f, _fillPaint);
			if (view.ScrollTarget > 0.5f)
			{
				DrawRoundIconButton(canvas, new SKPoint(viewport.MidX, viewport.Top + 15f), GlimbarIcon.ChevronUp, IslandHit.CapturePrevious, opacity);
			}
			if (view.ScrollTarget < MaxCaptureScroll - 0.5f)
			{
				DrawRoundIconButton(canvas, new SKPoint(viewport.MidX, viewport.Bottom - 15f), GlimbarIcon.ChevronDown, IslandHit.CaptureNext, opacity);
			}
		}
	}

	private void DrawCaptureCard(SKCanvas canvas, SKRect rect, CaptureItem item, PanelContent content, float opacity, bool isSelected, bool isHovered)
	{
		float cornerRadius = (isHovered ? 12f : 7f);
		float radius = ScaleByPanelFactor(cornerRadius);
		canvas.Save();
		ClipRoundRect(canvas, rect, radius);
		SKImage? thumbnail = content.Launcher.Thumbnail?.Invoke(item.Path);
		if (thumbnail != null)
		{
			float fillScale = MathF.Max(rect.Width / (float)thumbnail.Width, rect.Height / (float)thumbnail.Height);
			float cropWidth = rect.Width / fillScale;
			float cropHeight = rect.Height / fillScale;
			SKRect source = SKRect.Create(((float)thumbnail.Width - cropWidth) / 2f, ((float)thumbnail.Height - cropHeight) / 2f, cropWidth, cropHeight);
			canvas.DrawImage(thumbnail, source, rect, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), GetSolidPaintForColor(SKColors.White.WithAlpha((byte)(255f * opacity))));
		}
		else
		{
			_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(20f * opacity));
			canvas.DrawRect(rect, _fillPaint);
			IconPainter.DrawCenteredIcon(canvas, item.IsVideo ? GlimbarIcon.Video : GlimbarIcon.Image, rect.MidX, rect.MidY, isHovered ? 22f : 14f, GetForegroundColor().WithAlpha((byte)(96f * opacity)));
		}
		if (item.IsVideo && !isSelected)
		{
			float playRadius = (isHovered ? 15f : 9f);
			_fillPaint.Color = SKColors.Black.WithAlpha((byte)(140f * opacity));
			canvas.DrawCircle(rect.MidX, rect.MidY, playRadius, _fillPaint);
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Play, rect.MidX + playRadius * 0.08f, rect.MidY, playRadius * 0.95f, GetForegroundColor().WithAlpha((byte)(242f * opacity)));
		}
		if (isSelected)
		{
			_fillPaint.Color = SKColors.Black.WithAlpha((byte)(158f * opacity));
			canvas.DrawRect(rect, _fillPaint);
			DrawCaptureQuickActions(canvas, rect, isHovered, opacity);
		}
		canvas.Restore();
		_hairlineStrokePaint.StrokeWidth = 1f;
		_hairlineStrokePaint.Color = GetForegroundColor().WithAlpha((byte)((float)(isSelected ? 153 : 38) * opacity));
		DrawRoundRect(canvas, rect, radius, _hairlineStrokePaint);
	}

	private static IEnumerable<SKRect> GetCaptureQuickActionRects(SKRect bounds, bool large)
	{
		SKSize buttonSize = (large ? new SKSize(58f, 44f) : new SKSize(MathF.Min(24f, (bounds.Width - 8f) / 3f), MathF.Min(24f, bounds.Height - 6f)));
		float gap = (large ? 6f : 3f);
		float groupLeft = bounds.MidX - (buttonSize.Width * 3f + gap * 2f) / 2f;
		for (int index = 0; index < 3; index++)
		{
			yield return SKRect.Create(groupLeft + (float)index * (buttonSize.Width + gap), bounds.MidY - buttonSize.Height / 2f, buttonSize.Width, buttonSize.Height);
		}
	}

	private void DrawCaptureQuickActions(SKCanvas canvas, SKRect bounds, bool large, float opacity)
	{
		int actionIndex = 0;
		foreach (SKRect button in GetCaptureQuickActionRects(bounds, large))
		{
			var (icon, labelKey, _) = CaptureActions[actionIndex++];
			_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(36f * opacity));
			DrawRoundRect(canvas, button, ScaleByPanelFactor(large ? 10f : (button.Height / 2f)), _fillPaint);
			SKColor ink = GetForegroundColor().WithAlpha((byte)(242f * opacity));
			if (large)
			{
				IconPainter.DrawCenteredIcon(canvas, icon, button.MidX, button.Top + 16f, 15f, ink);
				_textPaint.Color = ink;
				DrawText(canvas, GlimbarLocalization.Translate(labelKey), button.MidX, button.Bottom - 8f, SKTextAlign.Center, _captionFont, _textPaint);
			}
			else
			{
				IconPainter.DrawCenteredIcon(canvas, icon, button.MidX, button.MidY, 12f, ink);
			}
		}
	}

	private void RegisterCaptureQuickActionHits(SKRect bounds, bool large)
	{
		int actionIndex = 0;
		foreach (SKRect button in GetCaptureQuickActionRects(bounds, large))
		{
			RegisterHit(CaptureActions[actionIndex++].Hit, button);
		}
	}

	private void DrawCaptureFooter(SKCanvas canvas, SKRect bounds, CaptureKind kind, int count, CaptureViewState view, LauncherState launcher, float opacity)
	{
		float centerY = bounds.Bottom - 19f + 6f;
		if (count > 0)
		{
			_textPaint.Color = GetMutedTextColor(128, opacity);
			string countLabel = view.GridView
				? count.ToString()
				: $"{Math.Clamp(view.TargetIndex, 0, count - 1) + 1} / {count}";
			DrawText(canvas, countLabel, bounds.Left, centerY + 4f, SKTextAlign.Left, _monoCaptionFont, _textPaint);
		}
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Folder, bounds.Right - 9f, centerY, 15f, GetForegroundColor().WithAlpha((byte)(179f * opacity)));
		RegisterHit(IslandHit.CaptureFolder, SKRect.Create(bounds.Right - 24f, centerY - 13f, 30f, 26f), -1);
		bool isRecording = kind == CaptureKind.Recording && launcher.Recording;
		var (icon, label) = kind switch
		{
			CaptureKind.Screenshot => (GlimbarIcon.Camera, GlimbarLocalization.Translate("Take screenshot")),
			CaptureKind.Snip => (GlimbarIcon.Scissors, GlimbarLocalization.Translate("Snip an area")),
			_ => (GlimbarIcon.Record, isRecording ? GlimbarLocalization.Translate("Stop recording") : GlimbarLocalization.Translate("Record screen")),
		};
		bool enabled = kind != CaptureKind.Recording || launcher.RecordingSupported;
		float buttonWidth = 35f + MeasureTextWidth(_captionFont, label) + 16f;
		SKRect button = SKRect.Create(bounds.MidX - buttonWidth / 2f, centerY - 14f, buttonWidth, 28f);
		float enabledOpacity = (enabled ? 1f : 0.4f);
		_fillPaint.Color = (isRecording ? _dangerRed : GetForegroundColor()).WithAlpha((byte)(255f * opacity * enabledOpacity));
		DrawRoundRect(canvas, button, ScaleByPanelFactor(14f), _fillPaint);
		SKColor ink = (isRecording ? GetForegroundColor() : GetInvertedForegroundColor()).WithAlpha((byte)(255f * opacity * enabledOpacity));
		float iconX = button.Left + 14f + 7f;
		if (kind == CaptureKind.Recording)
		{
			_fillPaint.Color = (isRecording ? GetForegroundColor() : _dangerRed).WithAlpha((byte)(255f * opacity * enabledOpacity));
			if (isRecording)
			{
				DrawRoundRect(canvas, SKRect.Create(iconX - 4.5f, centerY - 4.5f, 9f, 9f), 2f, _fillPaint);
			}
			else
			{
				canvas.DrawCircle(iconX, centerY, 5f, _fillPaint);
			}
		}
		else
		{
			IconPainter.DrawCenteredIcon(canvas, icon, iconX, centerY, 14f, ink);
		}
		_textPaint.Color = ink;
		DrawText(canvas, label, iconX + 7f + 7f, centerY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
		if (enabled)
		{
			RegisterHit(IslandHit.CaptureTake, button);
		}
	}
}
