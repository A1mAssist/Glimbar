using System;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed class PanelTabsPainter(IIslandPaintContext context) : IslandPainterBase(context)
{
	internal readonly record struct TabStripKey(
		SKRect Bounds,
		uint VisibleMask,
		CardPanel Selected,
		float TabSize,
		float CenterY,
		SKColor Foreground,
		SKColor Accent,
		int InactiveAlpha,
		float Opacity,
		SKMatrix Matrix);

	private readonly CardPanel[] _visibleTabs = new CardPanel[16];
	private SKImage? _tabStripSnapshot;
	private SKRectI _tabStripSnapshotBounds;
	private TabStripKey? _tabStripSnapshotKey;
	private float _tabStripLeft;
	private (int Count, string Language, string Label) _activityTab;

	internal float TabStripLeft => _tabStripLeft;
	internal SKImage? Snapshot
	{
		get => _tabStripSnapshot;
		set => _tabStripSnapshot = value;
	}
	internal TabStripKey? SnapshotKey
	{
		get => _tabStripSnapshotKey;
		set => _tabStripSnapshotKey = value;
	}

	internal void Draw(SKCanvas canvas, SKRect bounds, CardPanelController controller, bool recording)
	{
		_tabStripLeft = bounds.MidX;
		CardPanel selectedPanel = controller.CurrentPanel;
		float opacity = controller.ExpandedOpacity;
		int tabCount = 0;
		int activityCount = 0;
		foreach (CardPanel cardPanel in CardPanelController.TabOrder)
		{
			if (!controller.IsPanelAvailable(cardPanel)) continue;
			if (cardPanel == CardPanel.Activities) activityCount = controller.ActivitySlots.Activities.Count;
			else _visibleTabs[tabCount++] = cardPanel;
		}
		if (tabCount < 2 && !recording && activityCount == 0)
		{
			return;
		}
		// Reserve the labelled tab in the snapshot bounds, but draw its live count separately.
		const float activityWidth = 78f;
		if (activityCount != 0) bounds.Right -= activityWidth;
		CardPanel[] tabs = _visibleTabs;
		float tabSize = _metrics.TabSize;
		// Keep the strip clear of the privacy indicator on the left.
		const float endInset = 40f;
		const float dividerGap = 10f;
		int extraButtons = recording ? 1 : 0;
		float spacing = MathF.Min(_metrics.TabSpacing, (bounds.Width - 2 * endInset - dividerGap * extraButtons) / (tabCount + extraButtons));
		float recordingWidth = recording ? spacing + dividerGap : 0f;
		float stripWidth = recordingWidth + tabCount * spacing;
		float firstX = bounds.MidX - stripWidth / 2f + recordingWidth;
		if (activityCount != 0) firstX += spacing / 2f;
		_tabStripLeft = firstX - recordingWidth - spacing / 2f;
		float centerY = bounds.Top + _metrics.TabsTop + tabSize / 2f;
		SKRect HitBounds(float x) => SKRect.Create(x - spacing / 2f, bounds.Top, spacing, _metrics.TabsTop + tabSize + 8f);
		if (activityCount != 0)
		{
			float left = firstX + (tabCount - 0.5f) * spacing + 4f;
			SKRect chip = SKRect.Create(left, centerY - 9f, activityWidth - 4f, 18f);
			DrawActivitiesTab(canvas, chip, activityCount, selectedPanel == CardPanel.Activities, opacity);
		}
		if (recording)
		{
			float stopX = firstX - recordingWidth;
			DrawStopRecordingButton(canvas, stopX, centerY, tabSize, opacity);
			_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(46f * opacity));
			canvas.DrawRect(SKRect.Create((stopX + firstX) / 2f - 0.5f, centerY - tabSize * 0.45f, 1f, tabSize * 0.9f), _fillPaint);
			RegisterHit(IslandHit.StopRecording, HitBounds(stopX));
		}
		else if (opacity >= 0.999f &&
			TryDrawTabStripSnapshot(canvas, bounds, tabs, tabCount, selectedPanel, spacing, firstX, centerY, tabSize, opacity))
		{
			for (int index = 0; index < tabCount; index++)
			{
				RegisterHit(IslandHit.Tab, HitBounds(firstX + index * spacing), (int)tabs[index]);
			}
			return;
		}
		for (int index = 0; index < tabCount; index++)
		{
			float tabX = firstX + index * spacing;
			bool selected = tabs[index] == selectedPanel;
			SKColor iconColor = GetForegroundColor().WithAlpha((byte)((float)(selected ? 255 : GetInactiveTabAlpha()) * opacity));
			DrawCardPanelIcon(canvas, tabs[index], tabX, centerY, tabSize, iconColor);
			if (selected)
			{
				float indicatorSize = MathF.Max(2f, tabSize * 0.22f);
				_fillPaint.Color = GetAccentColor().WithAlpha((byte)(255f * opacity));
				DrawActiveTabIndicator(canvas, IconPainter.SnapCenterX(canvas, tabX, tabSize * 1.25f), centerY + tabSize * 0.5f + tabSize * 0.32f, indicatorSize);
			}
			RegisterHit(IslandHit.Tab, HitBounds(tabX), (int)tabs[index]);
		}
	}

	private void DrawActivitiesTab(SKCanvas canvas, SKRect chip, int count, bool selected, float opacity)
	{
		const int index = (int)CardPanel.Activities;
		SKRect hit = SKRect.Inflate(chip, 1f, 4f);
		float hover = GetHitAlpha(IslandHit.Tab, IsPointInRect(GetPanelPointer(), hit), index);
		_fillPaint.Color = GetForegroundColor().WithAlpha((byte)((selected ? 255f : 32f + 32f * hover) * opacity));
		DrawRoundRect(canvas, chip, ScaleByPanelFactor(9f), _fillPaint);
		_textPaint.Color = (selected ? GetInvertedForegroundColor() : GetForegroundColor()).WithAlpha((byte)(255f * opacity));
		string language = GlimbarLocalization.CurrentLanguage.Code;
		if (_activityTab.Count != count || _activityTab.Language != language)
			_activityTab = (count, language, GlimbarLocalization.TranslateFormat("Activities {0}", count));
		DrawText(canvas, _activityTab.Label, chip.MidX, chip.MidY + 4f, SKTextAlign.Center, _captionFont, _textPaint);
		RegisterHit(IslandHit.Tab, hit, index);
	}

	private bool TryDrawTabStripSnapshot(SKCanvas canvas, SKRect bounds, CardPanel[] tabs, int tabCount,
		CardPanel selectedPanel, float spacing, float firstX, float centerY, float tabSize, float opacity)
	{
		uint visibleMask = 0;
		for (int index = 0; index < tabCount; index++)
		{
			visibleMask |= 1u << (int)tabs[index];
		}
		SKMatrix matrix = canvas.TotalMatrix;
		SKColor foreground = GetForegroundColor();
		SKColor accent = GetAccentColor();
		int inactiveAlpha = GetInactiveTabAlpha();
		var key = new TabStripKey(SnapshotBounds(bounds), visibleMask, selectedPanel, tabSize, centerY, foreground, accent, inactiveAlpha, opacity, matrix);
		if (_tabStripSnapshot == null || _tabStripSnapshotKey != key)
		{
			_tabStripSnapshot?.Dispose();
			_tabStripSnapshot = null;
			_tabStripSnapshotKey = null;
			float padding = tabSize * 1.25f + 3f;
			float leftEdge = firstX - padding;
			float rightEdge = firstX + (tabCount - 1) * spacing + padding;
			float topEdge = centerY - padding;
			float bottomEdge = centerY + padding;
			SKRect device = matrix.MapRect(new SKRect(leftEdge, topEdge, rightEdge, bottomEdge));
			int left = (int)MathF.Floor(device.Left);
			int top = (int)MathF.Floor(device.Top);
			int right = (int)MathF.Ceiling(device.Right);
			int bottom = (int)MathF.Ceiling(device.Bottom);
			int width = right - left;
			int height = bottom - top;
			if (width <= 0 || height <= 0 || width > 2048 || height > 512 || (long)width * height > 500_000)
			{
				return false;
			}
			SKImageInfo info = new(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
			using SKSurface? surface = SKSurface.Create(info);
			if (surface == null)
			{
				return false;
			}
			SKCanvas target = surface.Canvas;
			target.Clear(SKColors.Transparent);
			target.Translate(-left, -top);
			target.Concat(matrix);
			DrawTabStrip(target, tabs, tabCount, selectedPanel, spacing, firstX, centerY, tabSize, foreground, accent, opacity);
			SKImage? image = surface.Snapshot();
			if (image == null)
			{
				return false;
			}
			_tabStripSnapshot = image;
			_tabStripSnapshotBounds = new SKRectI(left, top, right, bottom);
			_tabStripSnapshotKey = key;
		}
		int save = canvas.Save();
		try
		{
			canvas.ResetMatrix();
			canvas.DrawImage(_tabStripSnapshot, _tabStripSnapshotBounds.Left, _tabStripSnapshotBounds.Top,
				new SKSamplingOptions(SKFilterMode.Nearest));
		}
		finally
		{
			canvas.RestoreToCount(save);
		}
		return true;
	}

	private void DrawTabStrip(SKCanvas canvas, CardPanel[] tabs, int tabCount, CardPanel selectedPanel,
		float spacing, float firstX, float centerY, float tabSize, SKColor foreground, SKColor accent, float opacity)
	{
		for (int index = 0; index < tabCount; index++)
		{
			float tabX = firstX + index * spacing;
			bool selected = tabs[index] == selectedPanel;
			SKColor iconColor = foreground.WithAlpha((byte)((float)(selected ? 255 : GetInactiveTabAlpha()) * opacity));
			DrawCardPanelIcon(canvas, tabs[index], tabX, centerY, tabSize, iconColor);
			if (selected)
			{
				float indicatorSize = MathF.Max(2f, tabSize * 0.22f);
				_fillPaint.Color = accent.WithAlpha((byte)(255f * opacity));
				DrawActiveTabIndicator(canvas, IconPainter.SnapCenterX(canvas, tabX, tabSize * 1.25f), centerY + tabSize * 0.5f + tabSize * 0.32f, indicatorSize);
			}
		}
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
		DrawRoundRect(canvas, SKRect.Create(centerX - squareSize / 2f, centerY - squareSize / 2f, squareSize, squareSize), squareSize * 0.18f, _fillPaint);
	}

	private static void DrawCardPanelIcon(SKCanvas canvas, CardPanel panel, float centerX, float centerY, float size, SKColor color)
	{
		IconPainter.DrawCenteredIcon(canvas, panel switch
		{
			CardPanel.Media => GlimbarIcon.Music,
			CardPanel.Shelf => GlimbarIcon.Folder,
			CardPanel.Notifications => GlimbarIcon.Bell,
			CardPanel.Clipboard => GlimbarIcon.Clipboard,
			CardPanel.Call => GlimbarIcon.Headphones,
			CardPanel.Phone => GlimbarIcon.Smartphone,
			CardPanel.Controls => GlimbarIcon.Sliders,
			CardPanel.Launcher => GlimbarIcon.GripHorizontal,
			CardPanel.Agents => GlimbarIcon.Terminal,
			CardPanel.Proxy => GlimbarIcon.Globe,
			CardPanel.Tiles => GlimbarIcon.Gauge,
			_ => GlimbarIcon.LayoutGrid,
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

	// Spring settle leaves sub-pixel float noise in the layout rect (249.99997 vs 250).
	// The tab strip is built from the same rect every frame, so quantize the key the same way
	// the album snapshots do and keep one cached image instead of rebuilding on every jitter.
	private static SKRect SnapshotBounds(SKRect bounds) =>
		new(MathF.Round(bounds.Left * 64f) / 64f, MathF.Round(bounds.Top * 64f) / 64f,
			MathF.Round(bounds.Right * 64f) / 64f, MathF.Round(bounds.Bottom * 64f) / 64f);

	internal override void DisposeResources()
	{
		_tabStripSnapshot?.Dispose();
		_tabStripSnapshot = null;
		_tabStripSnapshotKey = null;
	}
}
