using System;
using System.Collections.Generic;

namespace Glimbar.Core.Security;

public static class GridLayout
{
	public const float MaxCardWidth = 220f;

	public const float MinCardWidth = 160f;

	public const float MaxThumbnailHeight = 150f;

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

	private const float _frameHeightBase = 46f;

	public static (float Width, float Height) GetCardSize((float Width, float Height) window,
		bool hasMediaToolbar = false, float maxCardWidth = MaxCardWidth)
	{
		float allowedCardWidth = Math.Clamp(maxCardWidth, 120f, MaxCardWidth);
		float allowedContentWidth = allowedCardWidth - 2f * CardPadding;
		float minContentWidth = MathF.Min(MinCardWidth, allowedCardWidth) - 2f * CardPadding;
		var picture = GetPictureSize(window, allowedContentWidth);
		float contentWidth = MathF.Max(minContentWidth, picture.Width);
		float toolbarSpace = hasMediaToolbar ? MediaToolbarGap + MediaToolbarHeight : 0f;
		return (contentWidth + 2f * CardPadding, _frameHeightBase + picture.Height + toolbarSpace);
	}

	public static PreviewPanel LayoutWindowGrid(IReadOnlyList<(float Width, float Height)> windows, float center, float height, bool stretch = false, float maxHeight = float.PositiveInfinity, bool hasMediaToolbar = false)
	{
		if (windows.Count == 0)
		{
			return PreviewPanel.Empty;
		}
		float screenWidth = height;
		float availableWidth = MathF.Max(MinCardWidth + 2f * CardPadding, screenWidth - 32f);
		int shown = windows.Count;
		var sizes = new (float Width, float Height)[shown];
		for (int index = 0; index < shown; index++)
		{
			sizes[index] = GetCardSize(windows[index], hasMediaToolbar);
		}

		int perRow = shown;
		float widestRow = MeasureRows(sizes, perRow);
		if (widestRow > availableWidth)
		{
			bool fits = false;
			int maxRows = Math.Min(3, shown);
			for (int rowCount = 2; rowCount <= maxRows; rowCount++)
			{
				int candidate = (shown + rowCount - 1) / rowCount;
				if (MeasureRows(sizes, candidate) <= availableWidth)
				{
					perRow = candidate;
					fits = true;
					break;
				}
			}
			if (!fits)
			{
				int maxPerRow = Math.Max(1, (int)MathF.Floor((availableWidth + CardGap) / (MinCardWidth + CardGap)));
				shown = Math.Min(shown, maxPerRow * 3);
				perRow = (shown + 2) / 3;
				float allowedCardWidth = MathF.Floor((availableWidth - CardGap * (perRow - 1)) / perRow);
				for (int index = 0; index < shown; index++)
				{
					sizes[index] = GetCardSize(windows[index], hasMediaToolbar, allowedCardWidth);
				}
			}
		}

		int rows = (shown + perRow - 1) / perRow;
		if (rows > 1)
		{
			float PanelHeightFor(int rowCount) => 16f + SumRowHeights(sizes, shown, (shown + rowCount - 1) / rowCount) + CardGap * (rowCount - 1);
			while (rows > 1 && PanelHeightFor(rows) > maxHeight)
			{
				int candidate = (shown + rows - 2) / (rows - 1);
				if (MeasureRows(sizes, candidate, shown) > availableWidth)
					break;
				perRow = candidate;
				rows--;
			}
		}

		float panelWidth = 16f + MeasureRows(sizes, perRow, shown);
		float panelHeight = 16f + SumRowHeights(sizes, shown, perRow) + CardGap * (rows - 1);
		List<PreviewCard> cards = new List<PreviewCard>(shown);
		float cardTop = 8f;
		for (int row = 0, start = 0; start < shown; row++, start += perRow)
		{
			int end = Math.Min(shown, start + perRow);
			int cardsInRow = end - start;
			float rowWidth = 0f;
			float rowHeight = 0f;
			for (int index = start; index < end; index++)
			{
				rowWidth += sizes[index].Width;
				rowHeight = MathF.Max(rowHeight, sizes[index].Height);
			}
			rowWidth += CardGap * (cardsInRow - 1);
			float cardLeft = (panelWidth - rowWidth) / 2f;
			for (int index = start; index < end; index++)
			{
				cards.Add(CreateCard(new PreviewRect(cardLeft, cardTop, sizes[index].Width, sizes[index].Height),
					windows[index], stretch, hasMediaToolbar));
				cardLeft += sizes[index].Width + CardGap;
			}
			cardTop += rowHeight + CardGap;
		}
		float maxLeft = MathF.Max(8f, screenWidth - 8f - panelWidth);
		return new PreviewPanel(Math.Clamp(center - panelWidth / 2f, 8f, maxLeft), panelWidth, panelHeight, cards);
	}

	public static PreviewPanel LayoutFitGrid(IReadOnlyList<(float Width, float Height)> windows, float center, float height, float maxWidth = float.PositiveInfinity, bool centerVertically = false, bool hasMediaToolbar = false)
	{
		if (windows.Count == 0)
		{
			return PreviewPanel.Empty;
		}
		float availableHeight = MathF.Max(100f, height - 32f);
		float maxPanelWidth = float.IsFinite(maxWidth) ? MathF.Max(MinCardWidth + 2f * CardPadding, maxWidth) : float.PositiveInfinity;
		float maxCardWidth = float.IsFinite(maxPanelWidth)
			? Math.Clamp(maxPanelWidth - 16f, 120f, MaxCardWidth)
			: MaxCardWidth;
		int shown = windows.Count;
		var sizes = new (float Width, float Height)[shown];
		void Resize(float cardWidthLimit)
		{
			for (int index = 0; index < shown; index++)
			{
				sizes[index] = GetCardSize(windows[index], hasMediaToolbar, cardWidthLimit);
			}
		}
		Resize(maxCardWidth);

		int perColumn = shown;
		bool fits = MeasureColumnHeight(sizes, perColumn, shown) <= availableHeight
			&& MeasureColumnPanelWidth(sizes, perColumn, shown) <= maxPanelWidth;
		if (!fits)
		{
			int maxColumns = Math.Min(3, shown);
			for (int columnCount = 2; columnCount <= maxColumns; columnCount++)
			{
				int candidate = (shown + columnCount - 1) / columnCount;
				if (MeasureColumnHeight(sizes, candidate, shown) > availableHeight)
					continue;
				float panelWidth = MeasureColumnPanelWidth(sizes, candidate, shown);
				if (panelWidth > maxPanelWidth)
				{
					float columnCountActual = (shown + candidate - 1) / candidate;
					float allowedCardWidth = MathF.Floor((maxPanelWidth - 16f - CardGap * (columnCountActual - 1f)) / columnCountActual);
					if (allowedCardWidth < 120f)
						continue;
					Resize(allowedCardWidth);
					panelWidth = MeasureColumnPanelWidth(sizes, candidate, shown);
				}
				if (panelWidth <= maxPanelWidth && MeasureColumnHeight(sizes, candidate, shown) <= availableHeight)
				{
					perColumn = candidate;
					fits = true;
					break;
				}
			}
		}
		if (!fits)
		{
			perColumn = Math.Max(1, (shown + 2) / 3);
			while (shown > 1 && MeasureColumnHeight(sizes, perColumn, shown) > availableHeight)
			{
				shown--;
				perColumn = Math.Max(1, (shown + 2) / 3);
			}
		}

		int columns = (shown + perColumn - 1) / perColumn;
		float panelWidthTotal = 16f + ColumnWidthsTotal(sizes, perColumn, shown) + CardGap * (columns - 1);
		float maxColumnHeight = MeasureColumnContentHeight(sizes, perColumn, shown);
		float panelHeight = 16f + maxColumnHeight;
		List<PreviewCard> cards = new List<PreviewCard>(shown);
		float cardLeft = 8f;
		for (int column = 0, start = 0; start < shown; column++, start += perColumn)
		{
			int end = Math.Min(shown, start + perColumn);
			float columnWidth = 0f;
			float columnHeight = 0f;
			for (int index = start; index < end; index++)
			{
				columnWidth = MathF.Max(columnWidth, sizes[index].Width);
				columnHeight += sizes[index].Height;
			}
			columnHeight += CardGap * (end - start - 1);
			float cardTop = 8f + (maxColumnHeight - columnHeight) / 2f;
			for (int index = start; index < end; index++)
			{
				float cardX = cardLeft + (columnWidth - sizes[index].Width) / 2f;
				cards.Add(CreateCard(new PreviewRect(cardX, cardTop, sizes[index].Width, sizes[index].Height),
					windows[index], centerVertically, hasMediaToolbar));
				cardTop += sizes[index].Height + CardGap;
			}
			cardLeft += columnWidth + CardGap;
		}
		float maxTop = MathF.Max(8f, height - 8f - panelHeight);
		return new PreviewPanel(0f, panelWidthTotal, panelHeight, cards, Math.Clamp(center - panelHeight / 2f, 8f, maxTop));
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

	public static bool IsOverPicture(PreviewPanel panel, PreviewHit? hit, float x, float y)
	{
		return hit is { Action: PreviewAction.Card } card
			&& (uint)card.Index < (uint)panel.Cards.Count
			&& panel.Cards[card.Index].Picture.Contains(x, y);
	}

	public static int? HitTestPicture(PreviewPanel panel, float x, float y)
	{
		PreviewHit? hit = HitTest(panel, x, y);
		return IsOverPicture(panel, hit, x, y) ? hit!.Value.Index : null;
	}

	private static float MeasureRows(IReadOnlyList<(float Width, float Height)> cards, int perRow, int shown = -1)
	{
		if (shown < 0) shown = cards.Count;
		float widest = 0f;
		for (int start = 0; start < shown; start += perRow)
		{
			int end = Math.Min(shown, start + perRow);
			float width = CardGap * (end - start - 1);
			for (int index = start; index < end; index++)
				width += cards[index].Width;
			widest = MathF.Max(widest, width);
		}
		return widest;
	}

	private static float SumRowHeights(IReadOnlyList<(float Width, float Height)> cards, int shown, int perRow)
	{
		float total = 0f;
		for (int start = 0; start < shown; start += perRow)
		{
			int end = Math.Min(shown, start + perRow);
			float height = 0f;
			for (int index = start; index < end; index++)
				height = MathF.Max(height, cards[index].Height);
			total += height;
		}
		return total;
	}

	private static float MeasureColumnContentHeight(IReadOnlyList<(float Width, float Height)> cards, int perColumn, int shown)
	{
		float tallest = 0f;
		for (int start = 0; start < shown; start += perColumn)
		{
			int end = Math.Min(shown, start + perColumn);
			float height = CardGap * (end - start - 1);
			for (int index = start; index < end; index++)
				height += cards[index].Height;
			tallest = MathF.Max(tallest, height);
		}
		return tallest;
	}

	private static float MeasureColumnHeight(IReadOnlyList<(float Width, float Height)> cards, int perColumn, int shown) =>
		MeasureColumnContentHeight(cards, perColumn, shown) + 16f;

	private static float ColumnWidthsTotal(IReadOnlyList<(float Width, float Height)> cards, int perColumn, int shown)
	{
		float total = 0f;
		for (int start = 0; start < shown; start += perColumn)
		{
			int end = Math.Min(shown, start + perColumn);
			float width = 0f;
			for (int index = start; index < end; index++)
				width = MathF.Max(width, cards[index].Width);
			total += width;
		}
		return total;
	}

	private static float MeasureColumnPanelWidth(IReadOnlyList<(float Width, float Height)> cards, int perColumn, int shown)
	{
		int columns = (shown + perColumn - 1) / perColumn;
		return 16f + ColumnWidthsTotal(cards, perColumn, shown) + CardGap * (columns - 1);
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
		float pictureHeight = MathF.Max(0f, content.Bottom - pictureTop - toolbarSpace);
		float pictureWidth = content.Width;
		if (window.Width > 0f && window.Height > 0f && pictureHeight > 0f)
			pictureWidth = MathF.Min(content.Width, pictureHeight * window.Width / window.Height);
		PreviewRect pictureRect = new PreviewRect(content.Left + (content.Width - pictureWidth) / 2f, pictureTop, pictureWidth, pictureHeight);
		PreviewRect toolbar = default;
		PreviewRect previous = default;
		PreviewRect playPause = default;
		PreviewRect next = default;
		if (hasMediaToolbar)
		{
			float toolbarTop = pictureRect.Bottom + MediaToolbarGap;
			toolbar = new PreviewRect(content.Left, toolbarTop, content.Width, MediaToolbarHeight);
			float totalWidth = MediaButtonSize * 3f + MediaButtonGap * 2f;
			float buttonSize = MediaButtonSize;
			float buttonGap = MediaButtonGap;
			if (totalWidth > content.Width && content.Width > 0f)
			{
				buttonSize = MathF.Max(14f, (content.Width - 8f) / 3f);
				buttonGap = MathF.Max(2f, (content.Width - buttonSize * 3f) / 2f);
				totalWidth = buttonSize * 3f + buttonGap * 2f;
			}
			float buttonLeft = content.Left + (content.Width - totalWidth) / 2f;
			float buttonTop = toolbarTop + (MediaToolbarHeight - MediaButtonSize) / 2f;
			if (buttonSize != MediaButtonSize)
				buttonTop = toolbarTop + (MediaToolbarHeight - buttonSize) / 2f;
			PreviewRect leftButton = new PreviewRect(buttonLeft, buttonTop, buttonSize, buttonSize);
			PreviewRect middleButton = new PreviewRect(buttonLeft + buttonSize + buttonGap, buttonTop, buttonSize, buttonSize);
			PreviewRect rightButton = new PreviewRect(buttonLeft + (buttonSize + buttonGap) * 2f, buttonTop, buttonSize, buttonSize);
			previous = mirror ? rightButton : leftButton;
			playPause = middleButton;
			next = mirror ? leftButton : rightButton;
		}
		return new PreviewCard(frame, header, icon, title, closeButton, pictureRect, pictureRect,
			toolbar, previous, playPause, next);
	}

	private static (float Width, float Height) GetPictureSize((float Width, float Height) window, float maxWidth)
	{
		if (window.Width <= 0f || window.Height <= 0f)
			return (maxWidth, MathF.Round(maxWidth * RowHeightRatio));
		float scale = MathF.Min(1f, MathF.Min(maxWidth / window.Width, MaxThumbnailHeight / window.Height));
		return (window.Width * scale, window.Height * scale);
	}
}
