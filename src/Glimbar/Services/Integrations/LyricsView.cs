namespace Glimbar.Services.Integrations;

internal readonly record struct LyricsView
{
	public MediaSnapshot Media { get; init; }

	public LyricsService.LyricsResult Lyrics { get; init; }

	public bool Enabled { get; init; }

	public bool MusicSource { get; init; }

	public LyricsView(MediaSnapshot media, LyricsService.LyricsResult lyrics, bool enabled, bool musicSource = true)
	{
		this.Media = media;
		this.Lyrics = lyrics;
		this.Enabled = enabled;
		this.MusicSource = musicSource;
	}

	public void Deconstruct(
		out MediaSnapshot media,
		out LyricsService.LyricsResult lyrics,
		out bool enabled,
		out bool musicSource)
	{
		media = Media;
		lyrics = Lyrics;
		enabled = Enabled;
		musicSource = MusicSource;
	}
}
