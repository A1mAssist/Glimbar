using System;
using System.Globalization;
using System.Text.Json;

namespace Glimbar.Core.Media.NetEase;

public sealed class NetEaseElogParser
{
	private sealed class PlaybackState
	{
		public string SongId { get; set; } = "";
		public string Title { get; set; } = "";
		public string Artist { get; set; } = "";
		public string Album { get; set; } = "";
		public string ArtworkUrl { get; set; } = "";
		public TimeSpan Position { get; set; }
		public TimeSpan Duration { get; set; }
		public bool IsPlaying { get; set; }
		public DateTimeOffset ObservedAt { get; set; }
		public bool Ready { get; set; }
	}

	private PlaybackState _state = new PlaybackState();
	private int _processId;
	private ulong _eventCounter;

	public long Revision { get; private set; }

	public string CurrentSongId => _state.SongId;

	public bool NeedsSupplement =>
		_state.SongId.Length != 0 &&
		(_state.Title.Length == 0 || _state.Artist.Length == 0 || _state.Duration <= TimeSpan.Zero || _state.ArtworkUrl.Length == 0);

	public void Reset(int processId)
	{
		if (_processId == processId && _state.SongId.Length == 0 && _eventCounter == 0)
		{
			return;
		}
		_processId = processId;
		_eventCounter = 0;
		_state = new PlaybackState();
		Revision++;
	}

	public void ProcessLine(string line, DateTimeOffset observedAt)
	{
		if (!TryParseHeader(line, out int processId, out ulong counter, out string body) ||
			processId != _processId || counter < _eventCounter)
		{
			return;
		}
		if (body.Contains("\"exitApp\"", StringComparison.Ordinal))
		{
			_eventCounter = counter;
			_state = new PlaybackState();
			Revision++;
			return;
		}
		int marker = body.IndexOf("【playing】,", StringComparison.Ordinal);
		if (marker < 0)
		{
			return;
		}
		string rest = body.Substring(marker + "【playing】,".Length).Trim();
		if (rest.Length < 2 || rest[0] != '"')
		{
			return;
		}
		int eventEnd = rest.IndexOf('"', 1);
		if (eventEnd < 0)
		{
			return;
		}
		string eventName = rest.Substring(1, eventEnd - 1);
		string arguments = rest.Substring(eventEnd + 1).TrimStart();
		if (arguments.StartsWith(','))
		{
			arguments = arguments.Substring(1).TrimStart();
		}
		if (eventName is "playOneTrackInPlayingList" or "checkPlayPrivilege")
		{
			ApplyTrackMetadata(eventName, arguments, counter, observedAt);
		}
		else if (eventName.StartsWith("native", StringComparison.Ordinal) &&
			eventName.Contains("load完成", StringComparison.Ordinal))
		{
			ApplyNativeLoad(arguments, counter, observedAt);
		}
		else if (eventName == "setPlayingPosition")
		{
			ApplyPosition(arguments, counter, observedAt);
		}
		else if (eventName.StartsWith("native", StringComparison.Ordinal) &&
			eventName.EndsWith("state", StringComparison.Ordinal))
		{
			ApplyNativeState(arguments, counter, observedAt);
		}
	}

	public NetEasePlaybackSnapshot? Snapshot(DateTimeOffset now)
	{
		if (!_state.Ready || _state.SongId.Length == 0 || _state.Title.Length == 0)
		{
			return null;
		}
		return new NetEasePlaybackSnapshot(
			_state.SongId,
			_state.Title,
			_state.Artist,
			_state.Album,
			PositionAt(now),
			_state.Duration,
			_state.ArtworkUrl,
			_state.IsPlaying,
			now);
	}

	public bool ApplySupplement(NetEaseTrackMetadata metadata)
	{
		if (_state.SongId.Length == 0 || metadata.SongId != _state.SongId)
		{
			return false;
		}
		bool changed = false;
		if (_state.Title.Length == 0 && metadata.Title.Length > 0)
		{
			_state.Title = metadata.Title;
			changed = true;
		}
		if (_state.Artist.Length == 0 && metadata.Artist.Length > 0)
		{
			_state.Artist = metadata.Artist;
			changed = true;
		}
		if (_state.Album.Length == 0 && metadata.Album.Length > 0)
		{
			_state.Album = metadata.Album;
			changed = true;
		}
		if (_state.Duration <= TimeSpan.Zero && metadata.Duration > TimeSpan.Zero)
		{
			_state.Duration = metadata.Duration;
			changed = true;
		}
		if (_state.ArtworkUrl.Length == 0 && metadata.ArtworkUrl.Length > 0)
		{
			_state.ArtworkUrl = metadata.ArtworkUrl;
			changed = true;
		}
		if (changed)
		{
			Revision++;
		}
		return changed;
	}

	private void ApplyTrackMetadata(string eventName, string arguments, ulong counter, DateTimeOffset observedAt)
	{
		using JsonDocument? document = TryParseJson(arguments);
		NetEaseTrackMetadata? metadata = document is null ? null : NetEaseMetadataParser.ParseTrack(document.RootElement);
		if (metadata is null)
		{
			return;
		}
		if (_state.SongId.Length != 0 && _state.SongId != metadata.SongId)
		{
			if (eventName == "checkPlayPrivilege")
			{
				return;
			}
			StartNewTrack(metadata, observedAt);
			_eventCounter = counter;
			Revision++;
			return;
		}
		if (_state.SongId.Length == 0)
		{
			StartNewTrack(metadata, observedAt);
			_eventCounter = counter;
			Revision++;
			return;
		}
		bool changed = _state.Title != metadata.Title;
		_state.Title = metadata.Title;
		if (metadata.Artist.Length != 0 && _state.Artist != metadata.Artist)
		{
			_state.Artist = metadata.Artist;
			changed = true;
		}
		if (metadata.Album.Length != 0 && _state.Album != metadata.Album)
		{
			_state.Album = metadata.Album;
			changed = true;
		}
		if (metadata.Duration > TimeSpan.Zero && _state.Duration != metadata.Duration)
		{
			_state.Duration = metadata.Duration;
			changed = true;
		}
		if (metadata.ArtworkUrl.Length != 0 && _state.ArtworkUrl != metadata.ArtworkUrl)
		{
			_state.ArtworkUrl = metadata.ArtworkUrl;
			changed = true;
		}
		_eventCounter = counter;
		if (changed)
		{
			Revision++;
		}
	}

	private void StartNewTrack(NetEaseTrackMetadata metadata, DateTimeOffset observedAt)
	{
		_state = new PlaybackState
		{
			SongId = metadata.SongId,
			Title = metadata.Title,
			Artist = metadata.Artist,
			Album = metadata.Album,
			Duration = metadata.Duration,
			ArtworkUrl = metadata.ArtworkUrl,
			ObservedAt = observedAt
		};
	}

	private void ApplyNativeLoad(string arguments, ulong counter, DateTimeOffset observedAt)
	{
		using JsonDocument? document = TryParseJson(arguments);
		if (document is null || document.RootElement.ValueKind != JsonValueKind.Object ||
			!document.RootElement.TryGetProperty("songId", out JsonElement songIdValue) ||
			!NetEaseMetadataParser.TryReadSongId(songIdValue, out string songId))
		{
			return;
		}
		if (_state.SongId != songId)
		{
			_state = new PlaybackState { SongId = songId };
		}
		_state.Position = TimeSpan.Zero;
		_state.IsPlaying = true;
		_state.ObservedAt = observedAt;
		_state.Ready = true;
		_eventCounter = counter;
		Revision++;
	}

	private void ApplyPosition(string arguments, ulong counter, DateTimeOffset observedAt)
	{
		if (_state.SongId.Length == 0)
		{
			return;
		}
		string first = arguments.Split(',', 2)[0].Trim();
		if (!double.TryParse(first, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) ||
			!double.IsFinite(seconds) || seconds < 0.0 || seconds >= 86400.0)
		{
			return;
		}
		_state.Position = TimeSpan.FromSeconds(seconds);
		_state.ObservedAt = observedAt;
		_state.Ready = true;
		_eventCounter = counter;
		Revision++;
	}

	private void ApplyNativeState(string arguments, ulong counter, DateTimeOffset observedAt)
	{
		if (_state.SongId.Length == 0)
		{
			return;
		}
		string first = arguments.Split(',', 2)[0].Trim();
		if (!int.TryParse(first, NumberStyles.Integer, CultureInfo.InvariantCulture, out int status) ||
			status is not (1 or 2))
		{
			return;
		}
		_state.Position = PositionAt(observedAt);
		_state.IsPlaying = status == 1;
		_state.ObservedAt = observedAt;
		_state.Ready = true;
		_eventCounter = counter;
		Revision++;
	}

	private TimeSpan PositionAt(DateTimeOffset now)
	{
		TimeSpan position = _state.Position;
		if (_state.IsPlaying && now > _state.ObservedAt)
		{
			position += now - _state.ObservedAt;
		}
		if (_state.Duration > TimeSpan.Zero && position > _state.Duration)
		{
			position = _state.Duration;
		}
		return position < TimeSpan.Zero ? TimeSpan.Zero : position;
	}

	private static bool TryParseHeader(string line, out int processId, out ulong counter, out string body)
	{
		processId = 0;
		counter = 0;
		body = "";
		if (line.Length < 3 || line[0] != '[')
		{
			return false;
		}
		int close = line.IndexOf(']');
		if (close <= 1)
		{
			return false;
		}
		string[] parts = line.Substring(1, close - 1).Split(':', 6);
		if (parts.Length < 4 ||
			!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out processId) ||
			!ulong.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out counter))
		{
			return false;
		}
		body = line.Substring(close + 1);
		return true;
	}

	private static JsonDocument? TryParseJson(string text)
	{
		string trimmed = text.Trim();
		if (trimmed.Length == 0)
		{
			return null;
		}
		try
		{
			return JsonDocument.Parse(trimmed);
		}
		catch (JsonException)
		{
			int start = trimmed.IndexOf('{');
			int end = trimmed.LastIndexOf('}');
			if (start < 0 || end <= start)
			{
				return null;
			}
			try
			{
				return JsonDocument.Parse(trimmed.AsMemory(start, end - start + 1));
			}
			catch (JsonException)
			{
				return null;
			}
		}
	}
}
