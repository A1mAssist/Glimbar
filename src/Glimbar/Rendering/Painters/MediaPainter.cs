using Glimbar.Scene;
using Glimbar.Services.Integrations;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal readonly record struct MediaPaintState(
	IslandMode Mode,
	CardPanel CurrentPanel,
	float CompactOpacity,
	float ExpandedOpacity,
	bool TitleInPill,
	float CompactArtworkInset,
	float CompactTitleWidth,
	SKPoint ArtworkAnchor,
	float ArtworkSize,
	float ArtworkRadius,
	float NotchFlare,
	float CornerRoundness,
	bool LightSurface);

internal sealed partial class MediaPainter(IIslandPaintContext context) : IslandPainterBase(context)
{
	private bool _lightSurface;
	private float _cornerRoundness = 1f;

	internal bool UseVisualizerBars { get; set; }
	internal bool UseThemeVisualizerColor { get; set; }
	internal bool UseAlbumBackground { get; set; } = true;
	internal string ProgressBarStyle { get; set; } = "simple";
	internal MusicVolume MusicVolume { get; set; }
	internal bool MediaMeterAvailable { get; set; }
	internal float MediaLevel { get; set; }
	internal bool HasLyrics { get; set; }
	internal bool IsLyricsDrawerOpen { get; set; }
	internal SKImage? MediaSourceIcon { get; set; }

	internal bool IsSideDocked() => Side is IslandSide.Left or IslandSide.Right;

	internal void SetMediaSnapshot(MediaSnapshot media, SKImage? artwork)
	{
		_mediaSnapshot = media;
		_widgetArtwork = artwork;
	}

	internal override void DisposeResources()
	{
		DisposeArtworkResources();
		DisposeBackdropResources();
		DisposePlaybackResources();
		DisposeControlsResources();
		DisposeMusicWidgetResources();
	}
}
