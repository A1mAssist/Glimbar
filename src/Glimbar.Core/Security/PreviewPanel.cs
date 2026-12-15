using System;
using System.Collections.Generic;

namespace Glimbar.Core.Security;

public sealed record PreviewPanel
{
	public float Left { get; set; }

	public float Width { get; set; }

	public float Height { get; set; }

	public IReadOnlyList<PreviewCard> Cards { get; set; }

	public float Top { get; set; }

	public static readonly PreviewPanel Empty = new PreviewPanel(0f, 0f, 0f, Array.Empty<PreviewCard>());

	public PreviewPanel(float left, float width, float height, IReadOnlyList<PreviewCard> cards, float top = 0f)
	{
		this.Left = left;
		this.Width = width;
		this.Height = height;
		this.Cards = cards;
		this.Top = top;

	}

	public void Deconstruct(
		out float left,
		out float width,
		out float height,
		out IReadOnlyList<PreviewCard> cards,
		out float top)
	{
		left = Left;
		width = Width;
		height = Height;
		cards = Cards;
		top = Top;
	}
}
