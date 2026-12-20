using System;
using Glimbar.Core.Common;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed partial class MediaPainter
{
	private const int CompactVisualizerColumns = 6;
	// Match the compact iOS waveform footprint: pitch ~0.10x pill height, tallest bar ~0.34x.
	private const float VisualizerStride = 3.6f;
	private const float VisualizerBarWidth = 1.6f;
	// MRUWaveformView widens each capsule by 0.66 * amplitude as it rises.
	private const float VisualizerBarWidthGrow = 0.66f;
	private const float VisualizerMaxHeight = 12.4f;
	private const float VisualizerPixelSize = 2f;
	private const float VisualizerPixelGap = 1.2f;
	private const float VisualizerSpringStiffness = 460f;
	private const float VisualizerSpringDamping = 30f;
	private float CompactVisualizerWidth => CompactVisualizerColumns * VisualizerStride;
	private readonly float[] _visualizerValues = new float[CompactVisualizerColumns];
	private readonly float[] _visualizerVelocities = new float[CompactVisualizerColumns];
	private readonly float[] _mediaSpectrum = new float[CompactVisualizerColumns];
	private bool _mediaSpectrumAvailable;
	private bool _visualizerWasPlaying;
	private double _visualizerLastDrawnAt = double.NegativeInfinity;

	public void SetMediaSpectrum(ReadOnlySpan<float> bands)
	{
		int count = Math.Min(bands.Length, CompactVisualizerColumns);
		for (int column = 0; column < count; column++)
			_mediaSpectrum[column] = Math.Clamp(bands[column], 0f, 1f);
		for (int column = count; column < CompactVisualizerColumns; column++)
			_mediaSpectrum[column] = 0f;
		_mediaSpectrumAvailable = true;
	}

	public void ClearMediaSpectrum() => _mediaSpectrumAvailable = false;

	internal static float MeasureCompactPillWidth(IIslandPaintContext context, MediaSnapshot media, float artworkInset)
	{
		IslandMetrics metrics = context.Metrics;
		// The drawn inset is widened by rounded corners (CardPanelController.CompactArtworkInset),
		// so measuring with the bare metric value would claim text room that is not there.
		var layout = new CompactMediaPillLayout(artworkInset, metrics.CompactArtSize,
			CompactVisualizerColumns * VisualizerStride, metrics.CompactArtInset + 4f, metrics.CompactTitleWidth);
		SKFont bodyFont = context.BodyFont;
		float titleWidth = string.IsNullOrEmpty(media.Title) ? 0f : context.MeasureTextWidth(bodyFont, media.Title);
		float artistWidth = string.IsNullOrEmpty(media.Artist) ? 0f : context.MeasureTextWidth(bodyFont, media.Artist);
		return layout.DesiredWidth(titleWidth, artistWidth);
	}

	private CompactMediaPillLayout CreateCompactPillLayout(float artworkInset) =>
		new(artworkInset, _metrics.CompactArtSize, CompactVisualizerWidth,
			_metrics.CompactArtInset + 4f, _metrics.CompactTitleWidth);

	internal void DrawCompactMedia(SKCanvas canvas, SKRect bounds, in MediaPaintState panel, MediaSnapshot media, PanelContent content, double nowSeconds)
	{
		if (IsSideDocked())
		{
			DrawSideCompactMedia(canvas, bounds, panel, media, content, nowSeconds);
			return;
		}
		float opacity = panel.CompactOpacity;
		float right = bounds.Right - _metrics.CompactArtInset - 4f;
		if (panel.TitleInPill)
		{
			DrawCompactTrackTitle(canvas, bounds, media, opacity, panel.CompactArtworkInset, panel.CompactTitleWidth);
		}
		DrawCompactVisualizer(canvas, right, bounds.MidY, opacity, media.IsPlaying, nowSeconds);
	}

	private void BuildVisualizerTargets(Span<float> targets, bool playing, double nowSeconds)
	{
		if (ReduceMotion)
		{
			for (int column = 0; column < CompactVisualizerColumns; column++)
				targets[column] = playing ? 0.45f + 0.15f * (column & 1) : 0f;
			return;
		}
		if (!playing)
		{
			targets.Clear();
			return;
		}
		if (_mediaSpectrumAvailable)
		{
			for (int column = 0; column < CompactVisualizerColumns; column++)
				targets[column] = _mediaSpectrum[column];
			return;
		}
		// Settings/tour previews and the brief capture-startup window have no
		// FFT frames yet; keep the old level-driven motion until real bands land.
		float master = MediaMeterAvailable
			? ShapeVisualizerPeak(MediaLevel)
			: 0.55f + 0.25f * MathF.Sin((float)nowSeconds * 2.3f);
		for (int column = 0; column < CompactVisualizerColumns; column++)
		{
			double phase = nowSeconds * (4.6 + column * 0.41) + column * 1.37;
			double counter = column * 2.11 - nowSeconds * (8.7 - column * 0.27);
			float pulse = 0.5f + 0.5f * (float)Math.Sin(phase);
			float ripple = 0.5f + 0.5f * (float)Math.Sin(counter);
			float wave = MathF.Pow(pulse, 2.2f) * (0.55f + 0.45f * ripple);
			float gain = 0.74f + 0.26f * column / (CompactVisualizerColumns - 1);
			targets[column] = Math.Clamp(master * gain * (0.12f + 0.88f * wave), 0f, 1f);
		}
	}

	// Core Audio's MasterPeakValue is linear amplitude; normal music rarely approaches 1.
	// Compress the low end so a small six-column indicator still shows useful movement.
	private static float ShapeVisualizerPeak(float peak)
	{
		peak = Math.Clamp(peak, 0f, 1f);
		return 1f - MathF.Exp(-4f * peak);
	}

	private bool AdvanceVisualizerSpring(ReadOnlySpan<float> targets)
	{
		if (ReduceMotion)
		{
			for (int column = 0; column < CompactVisualizerColumns; column++)
			{
				_visualizerValues[column] = targets[column];
				_visualizerVelocities[column] = 0f;
			}
			return false;
		}
		float deltaSeconds = _frameDeltaSeconds;
		if (deltaSeconds > 0f)
		{
			int steps = Math.Clamp((int)MathF.Ceiling(deltaSeconds * 90f), 1, 6);
			float step = deltaSeconds / steps;
			for (int substep = 0; substep < steps; substep++)
			{
				for (int column = 0; column < CompactVisualizerColumns; column++)
				{
					float value = _visualizerValues[column];
					float velocity = _visualizerVelocities[column];
					float acceleration = VisualizerSpringStiffness * (targets[column] - value)
						- VisualizerSpringDamping * velocity;
					velocity += acceleration * step;
					value += velocity * step;
					_visualizerValues[column] = value;
					_visualizerVelocities[column] = velocity;
				}
			}
		}
		bool unsettled = false;
		for (int column = 0; column < CompactVisualizerColumns; column++)
		{
			if (MathF.Abs(_visualizerValues[column] - targets[column]) > 0.003f
				|| MathF.Abs(_visualizerVelocities[column]) > 0.02f)
			{
				unsettled = true;
				continue;
			}
			_visualizerValues[column] = targets[column];
			_visualizerVelocities[column] = 0f;
		}
		return unsettled;
	}

	private void DrawCompactVisualizer(SKCanvas canvas, float right, float centerY, float opacity, bool playing, double nowSeconds)
	{
		Span<float> targets = stackalloc float[CompactVisualizerColumns];
		BuildVisualizerTargets(targets, playing, nowSeconds);
		bool snapStart = ShouldSnapVisualizer(playing, _visualizerWasPlaying, nowSeconds, _visualizerLastDrawnAt);
		_visualizerWasPlaying = playing;
		_visualizerLastDrawnAt = nowSeconds;
		bool unsettled = snapStart ? SnapVisualizerTargets(targets) : AdvanceVisualizerSpring(targets);
		if (playing || unsettled)
			RequestAnimationFrameIfMotionEnabled("DrawCompactVisualizer");
		_fillPaint.Color = (UseThemeVisualizerColor ? GetAccentColor() : GetMediaAccentColor()).WithAlpha((byte)(255f * opacity));
		for (int column = 0; column < CompactVisualizerColumns; column++)
		{
			float left = right - (CompactVisualizerColumns - column) * VisualizerStride;
			float level = Math.Clamp(_visualizerValues[column], 0f, 1f);
			if (UseVisualizerBars)
			{
				float centerX = left + VisualizerBarWidth * 0.5f;
				float width = VisualizerBarWidth + VisualizerBarWidthGrow * level;
				float height = MathF.Max(level * VisualizerMaxHeight, VisualizerBarWidth);
				float halfWidth = width * 0.5f;
				float halfHeight = height * 0.5f;
				var bar = new SKRect(centerX - halfWidth, centerY - halfHeight, centerX + halfWidth, centerY + halfHeight);
				canvas.DrawRoundRect(bar, halfWidth, halfWidth, _fillPaint);
				continue;
			}

			int rows = Math.Clamp(1 + (int)MathF.Floor(level * 4f), 1, 4);
			float stackHeight = rows * VisualizerPixelSize + (rows - 1) * VisualizerPixelGap;
			float top = centerY - stackHeight * 0.5f;
			for (int row = 0; row < rows; row++)
			{
				float y = top + row * (VisualizerPixelSize + VisualizerPixelGap);
				canvas.DrawRect(SKRect.Create(left, y, VisualizerPixelSize, VisualizerPixelSize), _fillPaint);
			}
		}
	}

	internal static bool ShouldSnapVisualizer(bool playing, bool wasPlaying, double nowSeconds, double lastDrawSeconds) =>
		playing && (!wasPlaying || nowSeconds - lastDrawSeconds > 0.35);

	private bool SnapVisualizerTargets(ReadOnlySpan<float> targets)
	{
		for (int column = 0; column < CompactVisualizerColumns; column++)
		{
			_visualizerValues[column] = Math.Clamp(targets[column], 0f, 1f);
			_visualizerVelocities[column] = 0f;
		}
		return false;
	}

	private void DrawCompactTrackTitle(SKCanvas canvas, SKRect bounds, MediaSnapshot media, float opacity, float artworkInset,
		float compactTitleWidth)
	{
		if (media.Title.Length == 0) return;
		CompactMediaPillLayout layout = CreateCompactPillLayout(artworkInset);
		// Lay the label out for the pill's settled width. While the pill is still springing to it,
		// clipping trims both lines evenly instead of letting the title appear first and the
		// artist trail a frame behind.
		float availableWidth = layout.AvailableTextWidth(compactTitleWidth);
		if (availableWidth < CompactMediaPillLayout.MinimumLabelWidth) return;

		string title = EllipsizeText(media.Title, _bodyFont, availableWidth);
		float titleWidth = MeasureTextWidth(_bodyFont, title);
		float artistWidth = media.Artist.Length == 0 ? 0f : MeasureTextWidth(_bodyFont, media.Artist);
		if (!layout.TryResolveTextWidth(titleWidth, artistWidth, availableWidth, title == media.Title,
			out float textWidth, out bool showArtist)) return;

		SKFontMetrics metrics = _bodyFont.Metrics;
		float baseline = bounds.MidY + TextWidthEstimator.EstimateWidth(media.Title, _bodyFont.Size, metrics.CapHeight, metrics.XHeight);
		float textLeft = layout.TextCenterX(bounds.Left, bounds.Width) - textWidth * 0.5f;
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
		DrawText(canvas, title, textLeft, baseline, SKTextAlign.Left, _bodyFont, _textPaint);
		if (!showArtist) return;
		_textPaint.Color = GetMutedTextColor(140, opacity);
		DrawText(canvas, media.Artist, textLeft + titleWidth + CompactMediaPillLayout.LabelGap, baseline,
			SKTextAlign.Left, _bodyFont, _textPaint);
	}

	private void DrawSideCompactMedia(SKCanvas canvas, SKRect bounds, in MediaPaintState panel, MediaSnapshot media, PanelContent content, double nowSeconds)
	{
		float opacity = panel.CompactOpacity;
		float midX = bounds.MidX;
		float indicatorY = bounds.Bottom - bounds.Width / 2f - 4f;
		var track = new SKRect(midX - 1f, bounds.Top + bounds.Width + 6f, midX + 1f, indicatorY - 22f);
		if (media.Timeline.HasDuration && track.Height > 8f)
		{
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)(51f * opacity));
			canvas.DrawRoundRect(track, 1f, 1f, _fillPaint);
			float progress = (float)media.Timeline.GetProgress(DateTimeOffset.Now);
			_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(208f * opacity));
			track.Bottom = track.Top + track.Height * progress;
			canvas.DrawRoundRect(track, 1f, 1f, _fillPaint);
		}
		canvas.Save();
		canvas.RotateDegrees(Side == IslandSide.Right ? -90f : 90f, midX, indicatorY);
		DrawCompactVisualizer(canvas, midX + 11f, indicatorY, opacity, media.IsPlaying, nowSeconds);
		canvas.Restore();
	}
}
