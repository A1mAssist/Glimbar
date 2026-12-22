using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace Glimbar.Core.Media.NetEase;

public enum NetEaseMediaCommand
{
	TogglePlayPause,
	Next,
	Previous
}

public sealed record NetEaseTrackMetadata(
	string SongId,
	string Title,
	string Artist,
	string Album,
	TimeSpan Duration,
	string ArtworkUrl);

public sealed record NetEasePlaybackSnapshot(
	string SongId,
	string Title,
	string Artist,
	string Album,
	TimeSpan Position,
	TimeSpan Duration,
	string ArtworkUrl,
	bool IsPlaying,
	DateTimeOffset SampledAt);

public static class NetEaseMetadataParser
{
	private const int MaxTextLength = 4096;
	private const double MaxDurationSeconds = 86400.0;

	public static NetEaseTrackMetadata? ParseTrack(JsonElement root)
	{
		if (root.ValueKind != JsonValueKind.Object)
		{
			return null;
		}
		JsonElement track = root;
		if (root.TryGetProperty("track", out JsonElement nested) && nested.ValueKind == JsonValueKind.Object)
		{
			track = nested;
		}
		if (!track.TryGetProperty("id", out JsonElement idValue) || !TryReadSongId(idValue, out string songId))
		{
			return null;
		}
		if (!track.TryGetProperty("name", out JsonElement nameValue) || nameValue.ValueKind != JsonValueKind.String)
		{
			return null;
		}
		string title = (nameValue.GetString() ?? "").Trim();
		if (title.Length == 0 || title.Length > MaxTextLength)
		{
			return null;
		}
		string artist = ReadArtists(track);
		if (artist.Length > MaxTextLength)
		{
			return null;
		}
		string album = "";
		string artworkUrl = "";
		if (track.TryGetProperty("album", out JsonElement albumValue) && albumValue.ValueKind == JsonValueKind.Object)
		{
			if (albumValue.TryGetProperty("name", out JsonElement albumName) && albumName.ValueKind == JsonValueKind.String)
			{
				album = albumName.GetString() ?? "";
			}
			if (albumValue.TryGetProperty("picUrl", out JsonElement picUrl) && picUrl.ValueKind == JsonValueKind.String)
			{
				artworkUrl = NormalizeArtworkUrl(picUrl.GetString()) ?? "";
			}
		}
		if (album.Length > MaxTextLength)
		{
			return null;
		}
		double durationSeconds = 0.0;
		if (track.TryGetProperty("duration", out JsonElement durationValue) && durationValue.ValueKind == JsonValueKind.Number)
		{
			if (!durationValue.TryGetDouble(out double durationMilliseconds))
			{
				return null;
			}
			durationSeconds = durationMilliseconds / 1000.0;
		}
		if (!double.IsFinite(durationSeconds) || durationSeconds < 0.0 || durationSeconds >= MaxDurationSeconds)
		{
			return null;
		}
		return new NetEaseTrackMetadata(songId, title, artist, album, TimeSpan.FromSeconds(durationSeconds), artworkUrl);
	}

	public static NetEaseTrackMetadata? ParseSongDetail(JsonElement root, string expectedSongId)
	{
		if (root.ValueKind != JsonValueKind.Object ||
			!root.TryGetProperty("code", out JsonElement code) ||
			!code.TryGetInt32(out int status) || status != 200 ||
			!root.TryGetProperty("songs", out JsonElement songs) || songs.ValueKind != JsonValueKind.Array)
		{
			return null;
		}
		foreach (JsonElement song in songs.EnumerateArray())
		{
			NetEaseTrackMetadata? metadata = ParseTrack(song);
			if (metadata is not null && metadata.SongId == expectedSongId)
			{
				return metadata;
			}
		}
		return null;
	}

	public static bool TryReadSongId(JsonElement value, out string songId)
	{
		songId = "";
		ulong parsed;
		if (value.ValueKind == JsonValueKind.Number)
		{
			if (!value.TryGetUInt64(out parsed) || parsed == 0)
			{
				return false;
			}
		}
		else if (value.ValueKind == JsonValueKind.String)
		{
			if (!ulong.TryParse(value.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out parsed) || parsed == 0)
			{
				return false;
			}
		}
		else
		{
			return false;
		}
		songId = parsed.ToString(CultureInfo.InvariantCulture);
		return true;
	}

	public static string? NormalizeArtworkUrl(string? value)
	{
		if (string.IsNullOrWhiteSpace(value) || value.Length > MaxTextLength ||
			!Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) ||
			(uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
			string.IsNullOrEmpty(uri.Host) ||
			!string.IsNullOrEmpty(uri.UserInfo))
		{
			return null;
		}
		string host = uri.Host;
		if (!host.Equals("music.126.net", StringComparison.OrdinalIgnoreCase) &&
			!host.EndsWith(".music.126.net", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		UriBuilder builder = new UriBuilder(uri)
		{
			Scheme = Uri.UriSchemeHttps,
			Port = uri.IsDefaultPort ? -1 : uri.Port,
			Query = "param=256y256",
			Fragment = ""
		};
		return builder.Uri.AbsoluteUri;
	}

	private static string ReadArtists(JsonElement track)
	{
		if (!track.TryGetProperty("artists", out JsonElement artists) || artists.ValueKind != JsonValueKind.Array)
		{
			return "";
		}
		List<string> names = new List<string>();
		foreach (JsonElement artist in artists.EnumerateArray())
		{
			if (artist.ValueKind == JsonValueKind.Object &&
				artist.TryGetProperty("name", out JsonElement name) &&
				name.ValueKind == JsonValueKind.String)
			{
				string? text = name.GetString();
				if (!string.IsNullOrEmpty(text))
				{
					names.Add(text);
				}
			}
		}
		return string.Join("/", names);
	}
}
