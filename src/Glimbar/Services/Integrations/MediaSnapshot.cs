using Glimbar.Core.Media.Lyrics;

namespace Glimbar.Services.Integrations;

public sealed record MediaSnapshot
{
	public bool HasSession { get; set; }

	public bool IsPlaying { get; set; }

	public string Title { get; set; }

	public string Artist { get; set; }

	public string AppId { get; set; }

	public LyricMediaTimeline Timeline { get; set; }

	public bool CanSeek { get; set; }

	public bool CanSkipNext { get; set; }

	public bool CanSkipPrevious { get; set; }

	public int ArtworkVersion { get; set; }

	public string Album { get; set; }

	public bool ArtworkPending { get; set; }

	public static readonly MediaSnapshot Empty = new MediaSnapshot(false, false, "", "", "", LyricMediaTimeline.Empty, false, false, false, 0, "");

	public MediaSnapshot(bool hasSession, bool isPlaying, string title, string artist, string appId, LyricMediaTimeline timeline, bool canSeek, bool canSkipNext, bool canSkipPrevious, int artworkVersion, string album = "", bool artworkPending = false)
	{
		this.HasSession = hasSession;
		this.IsPlaying = isPlaying;
		this.Title = title;
		this.Artist = artist;
		this.AppId = appId;
		this.Timeline = timeline;
		this.CanSeek = canSeek;
		this.CanSkipNext = canSkipNext;
		this.CanSkipPrevious = canSkipPrevious;
		this.ArtworkVersion = artworkVersion;
		this.Album = album;
		this.ArtworkPending = artworkPending;
	}

	public void Deconstruct(
		out bool hasSession,
		out bool isPlaying,
		out string title,
		out string artist,
		out string appId,
		out LyricMediaTimeline timeline,
		out bool canSeek,
		out bool canSkipNext,
		out bool canSkipPrevious,
		out int artworkVersion,
		out string album)
	{
		hasSession = HasSession;
		isPlaying = IsPlaying;
		title = Title;
		artist = Artist;
		appId = AppId;
		timeline = Timeline;
		canSeek = CanSeek;
		canSkipNext = CanSkipNext;
		canSkipPrevious = CanSkipPrevious;
		artworkVersion = ArtworkVersion;
		album = Album;
	}
}
