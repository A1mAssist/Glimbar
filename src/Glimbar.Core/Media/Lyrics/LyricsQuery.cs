using System;
using System.Globalization;

namespace Glimbar.Core.Media.Lyrics;

public sealed record LyricsQuery
{
	public LyricsQueryKind Kind { get; set; }

	public string Artist { get; set; }

	public string Title { get; set; }

	public string Album { get; set; }

	public string Form { get; set; }

	public string Match { get; set; }

	public LyricsQuery(LyricsQueryKind kind, string artist, string title, string album, string form, string match = "")
	{
		Kind = kind;
		Artist = artist;
		Title = title;
		Album = album;
		Form = form;
		Match = match;
	}

	public bool IsAskable => Title.Length > 0 && Kind switch
	{
		LyricsQueryKind.Get => Artist.Length > 0,
		LyricsQueryKind.Anywhere => Match.Length > 0,
		_ => true
	};

	internal string GetDeduplicationKey() => $"{Kind}|{Artist}|{Title}|{Album}".ToUpperInvariant();

	public string BuildUrl(TimeSpan duration)
	{
		if (Kind == LyricsQueryKind.Get)
		{
			string url = $"get?artist_name={Uri.EscapeDataString(Artist)}&track_name={Uri.EscapeDataString(Title)}";
			if (Album.Length > 0)
				url += $"&album_name={Uri.EscapeDataString(Album)}";
			if (duration > TimeSpan.Zero)
				url += "&duration=" + ((int)Math.Round(duration.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
			return url;
		}
		if (Kind == LyricsQueryKind.Search)
		{
			string url = $"search?track_name={Uri.EscapeDataString(Title)}";
			return Artist.Length > 0 ? $"{url}&artist_name={Uri.EscapeDataString(Artist)}" : url;
		}
		return $"search?q={Uri.EscapeDataString(Title)}";
	}

	public void Deconstruct(
		out LyricsQueryKind kind,
		out string artist,
		out string title,
		out string album,
		out string form,
		out string match)
	{
		kind = Kind;
		artist = Artist;
		title = Title;
		album = Album;
		form = Form;
		match = Match;
	}
}
