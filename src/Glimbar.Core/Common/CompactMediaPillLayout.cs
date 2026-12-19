using System;

namespace Glimbar.Core.Common;

public readonly record struct CompactMediaPillLayout(
	float ArtworkInset,
	float ArtworkSize,
	float VisualizerWidth,
	float VisualizerRightInset,
	float MaximumWidth)
{
	public const float MinimumWidth = 160f;
	public const float IconGap = 10f;
	public const float LabelGap = 7f;
	public const float MinimumLabelWidth = 36f;

	public float FixedWidth => ArtworkInset + ArtworkSize + IconGap * 2f + VisualizerRightInset + VisualizerWidth;

	public float AvailableTextWidth(float pillWidth) => MathF.Max(0f, pillWidth - FixedWidth);

	public float AvailableTextWidth(float animatedPillWidth, float settledPillWidth) =>
		AvailableTextWidth(MathF.Min(animatedPillWidth, settledPillWidth));

	public float TextCenterX(float pillLeft, float pillWidth)
	{
		float artworkRight = pillLeft + ArtworkInset + ArtworkSize;
		float visualizerLeft = pillLeft + pillWidth - VisualizerRightInset - VisualizerWidth;
		return (artworkRight + visualizerLeft) * 0.5f;
	}

	public bool TryResolveTextWidth(float titleWidth, float artistWidth, float availableWidth, bool titleComplete,
		out float textWidth, out bool showArtist)
	{
		textWidth = 0f;
		showArtist = false;
		if (titleWidth <= 0f || availableWidth < MinimumLabelWidth)
			return false;
		textWidth = titleWidth;
		if (titleComplete && artistWidth > 0f && titleWidth + LabelGap + artistWidth <= availableWidth + 0.01f)
		{
			textWidth += LabelGap + artistWidth;
			showArtist = true;
		}
		return true;
	}

	public float DesiredWidth(float measuredTitleWidth, float measuredArtistWidth)
	{
		float availableWidth = AvailableTextWidth(MaximumWidth);
		float titleWidth = MathF.Min(MathF.Max(0f, measuredTitleWidth), availableWidth);
		bool titleComplete = measuredTitleWidth <= availableWidth + 0.01f;
		float textWidth = TryResolveTextWidth(titleWidth, measuredArtistWidth, availableWidth, titleComplete, out float resolved, out _)
			? resolved
			: 0f;
		float minimum = MathF.Min(MinimumWidth, MaximumWidth);
		return Math.Clamp(FixedWidth + textWidth, minimum, MaximumWidth);
	}
}
