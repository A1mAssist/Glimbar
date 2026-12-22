using System;
using System.Text.Json;

namespace Glimbar.Core.Media.NetEase;

public enum NetEaseQueueLookupStatus
{
	Found,
	Absent,
	Unreadable
}

public readonly record struct NetEaseQueueLookupResult(NetEaseQueueLookupStatus Status, NetEaseTrackMetadata? Metadata);

public static class NetEaseQueueLookup
{
	private static readonly JsonReaderOptions ReaderOptions = new JsonReaderOptions
	{
		AllowTrailingCommas = true,
		CommentHandling = JsonCommentHandling.Skip,
		MaxDepth = 64
	};

	public static NetEaseQueueLookupResult Find(ReadOnlySpan<byte> utf8Json, string key, string songId)
	{
		try
		{
			Utf8JsonReader reader = new Utf8JsonReader(utf8Json, ReaderOptions);
			if (!reader.Read())
			{
				return new NetEaseQueueLookupResult(NetEaseQueueLookupStatus.Unreadable, null);
			}
			if (reader.TokenType != JsonTokenType.StartObject)
			{
				return new NetEaseQueueLookupResult(NetEaseQueueLookupStatus.Unreadable, null);
			}
			while (reader.Read())
			{
				if (reader.TokenType == JsonTokenType.EndObject)
				{
					return new NetEaseQueueLookupResult(NetEaseQueueLookupStatus.Absent, null);
				}
				if (reader.TokenType != JsonTokenType.PropertyName)
				{
					reader.Skip();
					continue;
				}
				bool matchesKey = string.Equals(reader.GetString(), key, StringComparison.Ordinal);
				if (!matchesKey)
				{
					reader.Skip();
					continue;
				}
				if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray)
				{
					return new NetEaseQueueLookupResult(NetEaseQueueLookupStatus.Unreadable, null);
				}
				while (reader.Read())
				{
					if (reader.TokenType == JsonTokenType.EndArray)
					{
						return new NetEaseQueueLookupResult(NetEaseQueueLookupStatus.Absent, null);
					}
					if (reader.TokenType != JsonTokenType.StartObject)
					{
						reader.Skip();
						continue;
					}
					using JsonDocument document = JsonDocument.ParseValue(ref reader);
					NetEaseTrackMetadata? metadata = NetEaseMetadataParser.ParseTrack(document.RootElement);
					if (metadata is not null && metadata.SongId == songId)
					{
						return new NetEaseQueueLookupResult(NetEaseQueueLookupStatus.Found, metadata);
					}
				}
				return new NetEaseQueueLookupResult(NetEaseQueueLookupStatus.Unreadable, null);
			}
			return new NetEaseQueueLookupResult(NetEaseQueueLookupStatus.Absent, null);
		}
		catch (JsonException)
		{
			return new NetEaseQueueLookupResult(NetEaseQueueLookupStatus.Unreadable, null);
		}
	}
}
