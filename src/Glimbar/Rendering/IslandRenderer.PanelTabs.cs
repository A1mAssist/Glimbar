using System;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private void DrawPanelTabs(SKCanvas canvas, SKRect bounds, CardPanelController controller, float opacity, bool recording)
	{
		_tabStripLeft = bounds.MidX;
		int tabCount = 0;
		CardPanel[] order = CardPanelController.TabOrder;
		foreach (CardPanel cardPanel in order)
		{
			if (controller.IsPanelAvailable(cardPanel))
			{
				_visibleTabs[tabCount++] = cardPanel;
			}
		}
		if (tabCount < 2 && !recording)
		{
			return;
		}
		CardPanel[] tabs = _visibleTabs;
		float tabSize = _metrics.TabSize;
		// Keep the strip centered between the privacy indicator and the 24-DIP palette button at inset 14.
		const float endInset = 40f;
		const float dividerGap = 10f;
		int extraButtons = recording ? 2 : 1;
		float spacing = MathF.Min(_metrics.TabSpacing, (bounds.Width - 2 * endInset - dividerGap * extraButtons) / (tabCount + extraButtons));
		float recordingWidth = recording ? spacing + dividerGap : 0f;
		float stripWidth = recordingWidth + tabCount * spacing + dividerGap;
		float firstX = bounds.MidX - stripWidth / 2f + recordingWidth;
		_tabStripLeft = firstX - recordingWidth - spacing / 2f;
		float centerY = bounds.Top + _metrics.TabsTop + tabSize / 2f;
		SKRect HitBounds(float x) => SKRect.Create(x - spacing / 2f, bounds.Top, spacing, _metrics.TabsTop + tabSize + 8f);
		if (recording)
		{
			float stopX = firstX - recordingWidth;
			DrawStopRecordingButton(canvas, stopX, centerY, tabSize, opacity);
			_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(46f * opacity));
			canvas.DrawRect(SKRect.Create((stopX + firstX) / 2f - 0.5f, centerY - tabSize * 0.45f, 1f, tabSize * 0.9f), _fillPaint);
			RegisterHit(IslandHit.StopRecording, HitBounds(stopX));
		}
		for (int index = 0; index < tabCount; index++)
		{
			float tabX = firstX + index * spacing;
			bool selected = tabs[index] == controller.CurrentPanel;
			SKColor iconColor = GetForegroundColor().WithAlpha((byte)((float)(selected ? 255 : GetInactiveTabAlpha()) * opacity));
			DrawCardPanelIcon(canvas, tabs[index], tabX, centerY, tabSize, iconColor);
			if (selected)
			{
				float indicatorSize = MathF.Max(2f, tabSize * 0.22f);
				_fillPaint.Color = GetAccentColor().WithAlpha((byte)(255f * opacity));
				DrawActiveTabIndicator(canvas, IconPainter.SnapCenterX(canvas, tabX, tabSize * 1.25f), centerY + tabSize * 0.5f + tabSize * 0.32f, indicatorSize);
			}
			if (tabs[index] == CardPanel.Chat && ChatEnabled)
			{
				DrawTabStatusDot(canvas, tabX, centerY, tabSize, opacity);
			}
			if (tabs[index] == CardPanel.Deck && IsDeckActive)
			{
				DrawTabStatusDot(canvas, tabX, centerY, tabSize, opacity);
			}
			RegisterHit(IslandHit.Tab, HitBounds(tabX), (int)tabs[index]);
		}
		float settingsX = firstX + tabCount * spacing + dividerGap;
		_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(46f * opacity));
		canvas.DrawRect(SKRect.Create(settingsX - (spacing + dividerGap) / 2f - 0.5f, centerY - tabSize * 0.45f, 1f, tabSize * 0.9f), _fillPaint);
		IconPainter.DrawCenteredIcon(canvas, LucideIcon.Gear, settingsX, centerY, tabSize * 1.15f, GetForegroundColor().WithAlpha((byte)((float)GetInactiveTabAlpha() * opacity)));
		RegisterHit(IslandHit.Settings, HitBounds(settingsX));
	}

	private void DrawStopRecordingButton(SKCanvas canvas, float centerX, float centerY, float iconSize, float opacity)
	{
		float radius = iconSize * 0.62f;
		SKColor recordingColor = new SKColor(byte.MaxValue, 69, 58);
		float pulse = (ReduceMotion ? 0.5f : (0.5f + 0.5f * MathF.Sin((float)(Environment.TickCount64 % 100000) / 1000f * MathF.PI)));
		_fillPaint.Color = recordingColor.WithAlpha((byte)((48f + 48f * pulse) * opacity));
		canvas.DrawCircle(centerX, centerY, radius + 3f, _fillPaint);
		_fillPaint.Color = recordingColor.WithAlpha((byte)(255f * opacity));
		canvas.DrawCircle(centerX, centerY, radius, _fillPaint);
		float squareSize = radius * 0.72f;
		_fillPaint.Color = SKColors.White.WithAlpha((byte)(255f * opacity));
		canvas.DrawRoundRect(new SKRoundRect(SKRect.Create(centerX - squareSize / 2f, centerY - squareSize / 2f, squareSize, squareSize), squareSize * 0.18f), _fillPaint);
	}

	private static void DrawCardPanelIcon(SKCanvas canvas, CardPanel panel, float centerX, float centerY, float size, SKColor color)
	{
		IconPainter.DrawCenteredIcon(canvas, panel switch
		{
			CardPanel.Media => LucideIcon.Music,
			CardPanel.Shelf => LucideIcon.Folder,
			CardPanel.Web => LucideIcon.Globe,
			CardPanel.Notifications => LucideIcon.Bell,
			CardPanel.Clipboard => LucideIcon.Clipboard,
			CardPanel.Call => LucideIcon.Headphones,
			CardPanel.Phone => LucideIcon.Smartphone,
			CardPanel.Controls => LucideIcon.Sliders,
			CardPanel.Launcher => LucideIcon.GripHorizontal,
			CardPanel.Chat => LucideIcon.Message,
			CardPanel.Agents => LucideIcon.Terminal,
			CardPanel.Deck => LucideIcon.Smartphone,
			CardPanel.Tiles => LucideIcon.Gauge,
			_ => LucideIcon.LayoutGrid,
		}, centerX, centerY, size * 1.25f, color);
	}

	private void DrawActiveTabIndicator(SKCanvas canvas, float centerX, float top, float size)
	{
		SKMatrix totalMatrix = canvas.TotalMatrix;
		if (totalMatrix.SkewX != 0f || totalMatrix.SkewY != 0f || totalMatrix.ScaleX <= 0f || totalMatrix.ScaleY <= 0f || IconPainter.PixelSnap > 0f)
		{
			canvas.DrawRect(SKRect.Create(centerX - size / 2f, top, size, size), _fillPaint);
			return;
		}
		SKPoint devicePoint = totalMatrix.MapPoint(new SKPoint(centerX, top));
		float scaledSize = size * totalMatrix.ScaleX;
		float pixelSize = MathF.Max(2f, MathF.Round(scaledSize));
		if (MathF.Abs(devicePoint.X - MathF.Floor(devicePoint.X) - 0.5f) <= 0.25f != ((int)pixelSize % 2 == 1))
		{
			pixelSize = ((pixelSize - 1f >= 2f && scaledSize - (pixelSize - 1f) < pixelSize + 1f - scaledSize) ? (pixelSize - 1f) : (pixelSize + 1f));
		}
		float pixelLeft = FrameRounding.RoundToPixel(devicePoint.X - pixelSize / 2f);
		float pixelTop = FrameRounding.RoundToPixel(devicePoint.Y);
		canvas.DrawRect(SKRect.Create((pixelLeft - totalMatrix.TransX) / totalMatrix.ScaleX, (pixelTop - totalMatrix.TransY) / totalMatrix.ScaleY, pixelSize / totalMatrix.ScaleX, pixelSize / totalMatrix.ScaleY), _fillPaint);
	}

	private int GetInactiveTabAlpha()
	{
		if (Theme.Chroma is not null)
		{
			return 176;
		}
		return 102;
	}

	private void DrawTabStatusDot(SKCanvas canvas, float centerX, float centerY, float iconSize, float opacity)
	{
		float blink = ((ReduceMotion || ((int)_animationClock & 1) == 0) ? 1f : 0.45f);
		_fillPaint.Color = _dangerRed.WithAlpha((byte)(255f * opacity * blink));
		canvas.DrawCircle(centerX + iconSize * 0.5f, centerY - iconSize * 0.42f, 3.2f, _fillPaint);
	}

}
