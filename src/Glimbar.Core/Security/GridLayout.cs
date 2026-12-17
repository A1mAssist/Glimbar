using System;
using System.Collections.Generic;

namespace Glimbar.Core.Security;

public static class GridLayout
{
	public record struct GridLayoutValue(int PerRow, int Shown, float CardWidth, bool HasMediaToolbar = false)
	{
		public int Rows => (Shown + PerRow - 1) / PerRow;

		public float PanelHeight => 16f + (float)Rows * GridLayout.GetRowHeight(CardWidth, HasMediaToolbar) + (float)(Rows - 1) * 6f;
	}

	public const float MaxCardWidth = 220f;

	public const float SingleRowWidthThreshold = 150f;

	public const float PanelHorizontalPadding = 8f;

	public const int MaxColumns = 3;

	public const float PanelVerticalPadding = 8f;

	public const float CardGap = 6f;

	public const float CardPadding = 8f;

	public const float TitleBarHeight = 24f;

	public const float TitleContentGap = 6f;

	public const float SidePadding = 16f;

	public const float CloseButtonSize = 24f;

	public const float HeaderGap = 8f;

	public const float RowHeightRatio = 0.5625f;

	public const float MediaToolbarGap = 4f;

	public const float MediaToolbarHeight = 24f;

	public const float MediaButtonSize = 24f;

	public const float MediaButtonGap = 8f;

	private const float _minCardWidth = 40f;

	public static float GetRowHeight(float width, bool hasMediaToolbar = false)
	{
		return 46f + MathF.Round((width - 16f) * 0.5625f) + (hasMediaToolbar ? MediaToolbarGap + MediaToolbarHeight : 0f);
	}

	public static PreviewPanel LayoutWindowGrid(IReadOnlyList<(float Width, float Height)> windows, float center, float height, bool stretch = false, float maxHeight = float.PositiveInfinity, bool hasMediaToolbar = false)
	{
		if (windows.Count == 0)
		{
			return PreviewPanel.Empty;
		}
		GridLayoutValue layout = ComputeLayout(windows.Count, height, maxHeight, hasMediaToolbar);
		float panelWidth = 16f + (float)layout.PerRow * layout.CardWidth + (float)(layout.PerRow - 1) * 6f;
		float rowHeight = GetRowHeight(layout.CardWidth, hasMediaToolbar);
		List<PreviewCard> cards = new List<PreviewCard>(layout.Shown);
		for (int index = 0; index < layout.Shown; index++)
		{
			int row = index / layout.PerRow;
			int cardsInRow = Math.Min(layout.PerRow, layout.Shown - row * layout.PerRow);
			float cardLeft = (panelWidth - ((float)cardsInRow * layout.CardWidth + (float)(cardsInRow - 1) * 6f)) / 2f + (float)(index - row * layout.PerRow) * (layout.CardWidth + 6f);
			float cardTop = 8f + (float)row * (rowHeight + 6f);
			cards.Add(CreateCard(new PreviewRect(cardLeft, cardTop, layout.CardWidth, rowHeight), windows[index], stretch, hasMediaToolbar));
		}
		float maxLeft = MathF.Max(8f, height - 8f - panelWidth);
		return new PreviewPanel(Math.Clamp(center - panelWidth / 2f, 8f, maxLeft), panelWidth, layout.PanelHeight, cards);
	}

	public static PreviewPanel LayoutFitGrid(IReadOnlyList<(float Width, float Height)> windows, float center, float height, float maxWidth = float.PositiveInfinity, bool centerVertically = false, bool hasMediaToolbar = false)
	{
		if (windows.Count == 0)
		{
			return PreviewPanel.Empty;
		}
		float cardWidth = MathF.Max(40f, MathF.Min(220f, maxWidth - 16f));
		float rowHeight = GetRowHeight(cardWidth, hasMediaToolbar);
		float availableHeight = height - 16f - 16f;
		int maxRows = Math.Max(1, (int)MathF.Floor((availableHeight + 6f) / (rowHeight + 6f)));
		int columns = Math.Min(float.IsFinite(maxWidth) ? Math.Clamp((int)MathF.Floor((maxWidth - 16f + 6f) / (cardWidth + 6f)), 1, 3) : 3, (windows.Count + maxRows - 1) / maxRows);
		int shown = Math.Min(windows.Count, columns * maxRows);
		int rows = (shown + columns - 1) / columns;
		float panelWidth = 16f + (float)columns * cardWidth + (float)(columns - 1) * 6f;
		float panelHeight = 16f + (float)rows * rowHeight + (float)(rows - 1) * 6f;
		List<PreviewCard> cards = new List<PreviewCard>(shown);
		for (int index = 0; index < shown; index++)
		{
			int column = index / rows;
			int cardsInColumn = Math.Min(rows, shown - column * rows);
			float cardTop = (panelHeight - ((float)cardsInColumn * rowHeight + (float)(cardsInColumn - 1) * 6f)) / 2f + (float)(index - column * rows) * (rowHeight + 6f);
			float cardLeft = 8f + (float)column * (cardWidth + 6f);
			cards.Add(CreateCard(new PreviewRect(cardLeft, cardTop, cardWidth, rowHeight), windows[index], centerVertically, hasMediaToolbar));
		}
		float maxTop = MathF.Max(8f, height - 8f - panelHeight);
		return new PreviewPanel(0f, panelWidth, panelHeight, cards, Math.Clamp(center - panelHeight / 2f, 8f, maxTop));
	}

	public static PreviewHit? HitTest(PreviewPanel panel, float x, float y)
	{
		for (int index = 0; index < panel.Cards.Count; index++)
		{
			PreviewCard previewCard = panel.Cards[index];
			if (previewCard.Close.Contains(x, y))
			{
				return new PreviewHit(index, PreviewAction.Close);
			}
			if (previewCard.Previous.Contains(x, y))
			{
				return new PreviewHit(index, PreviewAction.Previous);
			}
			if (previewCard.PlayPause.Contains(x, y))
			{
				return new PreviewHit(index, PreviewAction.PlayPause);
			}
			if (previewCard.Next.Contains(x, y))
			{
				return new PreviewHit(index, PreviewAction.Next);
			}
			if (previewCard.Card.Contains(x, y))
			{
				return new PreviewHit(index, PreviewAction.Card);
			}
		}
		return null;
	}

	private static GridLayoutValue ComputeLayout(int count, float width, float maxHeight, bool hasMediaToolbar)
	{
		float availableWidth = width - 16f - 16f;
		float singleRowWidth = (availableWidth - (float)(count - 1) * 6f) / (float)count;
		if (singleRowWidth >= 150f)
		{
			return new GridLayoutValue(count, count, MathF.Min(220f, singleRowWidth), hasMediaToolbar);
		}
		int maxColumns = Math.Max(1, (int)MathF.Floor((availableWidth + 6f) / 156f));
		int rows = Math.Min(3, (count + maxColumns - 1) / maxColumns);
		GridLayoutValue layout = ComputeGrid(rows, count, maxColumns, availableWidth, hasMediaToolbar);
		while (rows > 1 && layout.PanelHeight > maxHeight)
		{
			layout = ComputeGrid(--rows, count, maxColumns, availableWidth, hasMediaToolbar);
		}
		return layout;
	}

	private static GridLayoutValue ComputeGrid(int rows, int count, int columns, float width, bool hasMediaToolbar)
	{
		int shown = Math.Min(count, rows * columns);
		int perRow = (shown + rows - 1) / rows;
		float cardWidth = MathF.Min(220f, (width - (float)(perRow - 1) * 6f) / (float)perRow);
		return new GridLayoutValue(perRow, shown, MathF.Max(40f, cardWidth), hasMediaToolbar);
	}

	private static PreviewCard CreateCard(PreviewRect frame, (float Width, float Height) window, bool mirror, bool hasMediaToolbar)
	{
		PreviewRect content = new PreviewRect(frame.Left + 8f, frame.Top + 8f, frame.Width - 16f, frame.Height - 16f);
		PreviewRect header = new PreviewRect(content.Left, content.Top, content.Width, 24f);
		float iconTop = header.Top + 4f;
		PreviewRect icon = new PreviewRect(mirror ? (header.Right - 16f) : header.Left, iconTop, 16f, 16f);
		PreviewRect closeButton = new PreviewRect(mirror ? header.Left : (header.Right - 24f), header.Top + 0f, 24f, 24f);
		float titleLeft = (mirror ? (closeButton.Right + 8f) : (icon.Right + 8f));
		float titleRight = (mirror ? (icon.Left - 8f) : (closeButton.Left - 8f));
		PreviewRect title = new PreviewRect(titleLeft, header.Top, MathF.Max(0f, titleRight - titleLeft), 24f);
		float pictureTop = header.Bottom + 6f;
		float toolbarSpace = hasMediaToolbar ? MediaToolbarGap + MediaToolbarHeight : 0f;
		PreviewRect pictureRoom = new PreviewRect(content.Left, pictureTop, content.Width, MathF.Max(0f, content.Bottom - pictureTop - toolbarSpace));
		PreviewRect toolbar = default;
		PreviewRect previous = default;
		PreviewRect playPause = default;
		PreviewRect next = default;
		if (hasMediaToolbar)
		{
			float toolbarTop = pictureRoom.Bottom + MediaToolbarGap;
			toolbar = new PreviewRect(content.Left, toolbarTop, content.Width, MediaToolbarHeight);
			float totalWidth = MediaButtonSize * 3f + MediaButtonGap * 2f;
			float buttonLeft = content.Left + (content.Width - totalWidth) / 2f;
			float buttonTop = toolbarTop + (MediaToolbarHeight - MediaButtonSize) / 2f;
			PreviewRect leftButton = new PreviewRect(buttonLeft, buttonTop, MediaButtonSize, MediaButtonSize);
			PreviewRect middleButton = new PreviewRect(buttonLeft + MediaButtonSize + MediaButtonGap, buttonTop, MediaButtonSize, MediaButtonSize);
			PreviewRect rightButton = new PreviewRect(buttonLeft + (MediaButtonSize + MediaButtonGap) * 2f, buttonTop, MediaButtonSize, MediaButtonSize);
			previous = mirror ? rightButton : leftButton;
			playPause = middleButton;
			next = mirror ? leftButton : rightButton;
		}
		return new PreviewCard(frame, header, icon, title, closeButton, pictureRoom, FitWindowRect(window, pictureRoom),
			toolbar, previous, playPause, next);
	}

	private static PreviewRect FitWindowRect((float Width, float Height) window, PreviewRect frame)
	{
		if (window.Width <= 0f || window.Height <= 0f || frame.Width <= 0f || frame.Height <= 0f)
		{
			return frame;
		}
		float scale = MathF.Min(1f, MathF.Min(frame.Width / window.Width, frame.Height / window.Height));
		float pictureWidth = window.Width * scale;
		float pictureHeight = window.Height * scale;
		return new PreviewRect(frame.Left + (frame.Width - pictureWidth) / 2f, frame.Top + (frame.Height - pictureHeight) / 2f, pictureWidth, pictureHeight);
	}
}
