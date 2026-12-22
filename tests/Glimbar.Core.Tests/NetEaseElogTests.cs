using System.Globalization;
using System.Text;
using System.Text.Json;
using Glimbar.Core.Media.NetEase;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class NetEaseElogTests
{
	[Fact]
	public void CodecDecodesKnownByteAndRoundTripsAllBytes()
	{
		Assert.Equal((byte)'\n', NetEaseElogCodec.Decode(0x91));
		byte[] plain = Enumerable.Range(0, 256).Select(value => (byte)value).ToArray();
		byte[] encoded = EncodeBytes(plain);
		for (int index = 0; index < plain.Length; index++)
		{
			Assert.Equal(plain[index], NetEaseElogCodec.Decode(encoded[index]));
		}
	}

	[Fact]
	public void NativeEventsDrivePlaybackAndIgnoreOtherProcessesAndOldCounters()
	{
		DateTimeOffset start = new DateTimeOffset(2026, 11, 3, 17, 0, 0, TimeSpan.FromHours(8));
		NetEaseElogParser parser = new NetEaseElogParser();
		parser.Reset(7);

		parser.ProcessLine(Event(7, 1000, "\"playOneTrackInPlayingList\"," + MetadataJson()), start);
		Assert.Null(parser.Snapshot(start));
		parser.ProcessLine(Event(7, 2000, "\"native播放资源load完成\",{\"songId\":\"123\"}"), start);

		NetEasePlaybackSnapshot? playing = parser.Snapshot(start.AddSeconds(1));
		Assert.NotNull(playing);
		Assert.Equal("123", playing.SongId);
		Assert.Equal("测试歌曲", playing.Title);
		Assert.Equal("歌手", playing.Artist);
		Assert.Equal("专辑", playing.Album);
		Assert.True(playing.IsPlaying);
		Assert.Equal(TimeSpan.FromSeconds(240), playing.Duration);
		Assert.Equal(TimeSpan.FromSeconds(1), playing.Position);
		Assert.EndsWith("?param=256y256", playing.ArtworkUrl);

		parser.ProcessLine(Event(8, 2500, "\"setPlayingPosition\",99"), start.AddSeconds(1));
		Assert.Equal(TimeSpan.FromSeconds(1), parser.Snapshot(start.AddSeconds(1))!.Position);

		parser.ProcessLine(Event(7, 3000, "\"native播放state\",2"), start.AddSeconds(2));
		Assert.False(parser.Snapshot(start.AddSeconds(10))!.IsPlaying);
		Assert.Equal(TimeSpan.FromSeconds(2), parser.Snapshot(start.AddSeconds(10))!.Position);

		parser.ProcessLine(Event(7, 4000, "\"setPlayingPosition\",30.5"), start.AddSeconds(10));
		parser.ProcessLine(Event(7, 5000, "\"native播放state\",1"), start.AddSeconds(11));
		NetEasePlaybackSnapshot? resumed = parser.Snapshot(start.AddSeconds(12));
		Assert.True(resumed!.IsPlaying);
		Assert.Equal(TimeSpan.FromSeconds(31.5), resumed.Position);

		parser.ProcessLine(Event(7, 4500, "\"setPlayingPosition\",200"), start.AddSeconds(12));
		parser.ProcessLine(Event(7, 6000, "\"setPlayingPosition\",NaN"), start.AddSeconds(12));
		Assert.Equal(TimeSpan.FromSeconds(31.5), parser.Snapshot(start.AddSeconds(12))!.Position);

		parser.ProcessLine(Event(7, 7000, "\"exitApp\""), start.AddSeconds(13));
		Assert.Null(parser.Snapshot(start.AddSeconds(13)));
	}

	[Fact]
	public void SparseMetadataKeepsKnownFieldsAndSupplementDoesNotResetProgress()
	{
		DateTimeOffset now = new DateTimeOffset(2026, 11, 3, 17, 0, 0, TimeSpan.FromHours(8));
		NetEaseElogParser parser = new NetEaseElogParser();
		parser.Reset(9);
		parser.ProcessLine(Event(9, 1000, "\"playOneTrackInPlayingList\"," + MetadataJson()), now);
		parser.ProcessLine(Event(9, 1100, "\"native播放资源load完成\",{\"songId\":\"123\"}"), now);
		parser.ProcessLine(Event(9, 1200, "\"setPlayingPosition\",80"), now);

		string sparse = "{\"id\":123,\"name\":\"测试歌曲\"}";
		parser.ProcessLine(Event(9, 1300, "\"playOneTrackInPlayingList\"," + sparse), now.AddSeconds(1));
		NetEasePlaybackSnapshot? snapshot = parser.Snapshot(now.AddSeconds(2));
		Assert.Equal("歌手", snapshot!.Artist);
		Assert.Equal("专辑", snapshot.Album);
		Assert.Equal(TimeSpan.FromSeconds(240), snapshot.Duration);
		Assert.Equal(TimeSpan.FromSeconds(82), snapshot.Position);
		Assert.True(parser.NeedsSupplement == false);

		string incomplete = "{\"id\":456,\"name\":\"下一首\",\"artists\":[{\"name\":\"新歌手\"}],\"album\":{\"name\":\"新专辑\",\"picUrl\":\"https://p1.music.126.net/new.jpg\"}}";
		parser.ProcessLine(Event(9, 2000, "\"playOneTrackInPlayingList\"," + incomplete), now.AddSeconds(3));
		parser.ProcessLine(Event(9, 2100, "\"native播放资源load完成\",{\"songId\":456}"), now.AddSeconds(3));
		parser.ProcessLine(Event(9, 2200, "\"setPlayingPosition\",12"), now.AddSeconds(3));
		Assert.Equal(TimeSpan.Zero, parser.Snapshot(now.AddSeconds(3))!.Duration);
		Assert.True(parser.NeedsSupplement);

		Assert.True(parser.ApplySupplement(new NetEaseTrackMetadata("456", "其他标题", "其他歌手", "其他专辑", TimeSpan.FromSeconds(180), "https://p1.music.126.net/cover.jpg?param=256y256")));
		NetEasePlaybackSnapshot? supplemented = parser.Snapshot(now.AddSeconds(5));
		Assert.Equal("下一首", supplemented!.Title);
		Assert.Equal("新歌手", supplemented.Artist);
		Assert.Equal("新专辑", supplemented.Album);
		Assert.Equal(TimeSpan.FromSeconds(180), supplemented.Duration);
		Assert.Equal(TimeSpan.FromSeconds(14), supplemented.Position);
		Assert.False(parser.NeedsSupplement);
		Assert.False(parser.ApplySupplement(new NetEaseTrackMetadata("999", "别人的歌", "", "", TimeSpan.FromSeconds(180), "")));
	}

	[Theory]
	[InlineData("http://p3.music.126.net/cover.jpg?x=1#frag", "https://p3.music.126.net/cover.jpg?param=256y256")]
	[InlineData("https://music.126.net/cover.jpg", "https://music.126.net/cover.jpg?param=256y256")]
	public void ArtworkUrlIsRestrictedToNetEaseHostsAndNormalized(string input, string expected)
	{
		Assert.Equal(expected, NetEaseMetadataParser.NormalizeArtworkUrl(input));
	}

	[Theory]
	[InlineData("file:///cover.jpg")]
	[InlineData("https://music.126.net.evil.test/cover.jpg")]
	[InlineData("https://example.com/cover.jpg")]
	[InlineData("https://user@music.126.net/cover.jpg")]
	public void ArtworkUrlRejectsUntrustedHostsAndSchemes(string input)
	{
		Assert.Null(NetEaseMetadataParser.NormalizeArtworkUrl(input));
	}

	[Fact]
	public void QueueLookupFindsOnlyRequestedKeyAndSongAndReportsTruncatedData()
	{
		const string json = "{\"before\":{\"skip\":[1,2]},\"list\":[{\"track\":{\"id\":123,\"name\":\"续播歌曲\",\"artists\":[{\"name\":\"歌手\"}],\"duration\":240000,\"album\":{\"picUrl\":\"http://p1.music.126.net/a.jpg\"}}}],\"after\":1}";
		byte[] utf8 = Encoding.UTF8.GetBytes(json);
		NetEaseQueueLookupResult found = NetEaseQueueLookup.Find(utf8, "list", "123");
		Assert.Equal(NetEaseQueueLookupStatus.Found, found.Status);
		Assert.Equal("续播歌曲", found.Metadata!.Title);
		Assert.Equal(TimeSpan.FromSeconds(240), found.Metadata.Duration);
		Assert.Equal("https://p1.music.126.net/a.jpg?param=256y256", found.Metadata.ArtworkUrl);
		Assert.Equal(NetEaseQueueLookupStatus.Absent, NetEaseQueueLookup.Find(utf8, "queue", "123").Status);
		Assert.Equal(NetEaseQueueLookupStatus.Absent, NetEaseQueueLookup.Find(utf8, "list", "999").Status);
		Assert.Equal(NetEaseQueueLookupStatus.Unreadable, NetEaseQueueLookup.Find(utf8.AsSpan(0, utf8.Length / 2), "list", "123").Status);
		Assert.Equal(NetEaseQueueLookupStatus.Unreadable, NetEaseQueueLookup.Find(Encoding.UTF8.GetBytes("{\"list\":{}}"), "list", "123").Status);
	}

	[Fact]
	public void SongDetailRequiresSuccessCodeAndMatchingSongId()
	{
		const string json = "{\"code\":200,\"songs\":[{\"id\":1316574753,\"name\":\"等到心疼\",\"artists\":[{\"name\":\"张学友\"}],\"album\":{\"name\":\"张学友精选\",\"picUrl\":\"https://p2.music.126.net/cover.jpg\"},\"duration\":253533}]}";
		using JsonDocument document = JsonDocument.Parse(json);
		NetEaseTrackMetadata? parsed = NetEaseMetadataParser.ParseSongDetail(document.RootElement, "1316574753");
		Assert.NotNull(parsed);
		Assert.Equal("等到心疼", parsed.Title);
		Assert.Equal("张学友", parsed.Artist);
		Assert.Equal(TimeSpan.FromMilliseconds(253533), parsed.Duration);
		Assert.Null(NetEaseMetadataParser.ParseSongDetail(document.RootElement, "1"));
		using JsonDocument busy = JsonDocument.Parse("{\"code\":-460,\"songs\":[]}");
		Assert.Null(NetEaseMetadataParser.ParseSongDetail(busy.RootElement, "1316574753"));
	}

	[Fact]
	public void ReaderTailsEncodedBytesAcrossChunksAndHandlesLogRotation()
	{
		string root = Path.Combine(Path.GetTempPath(), "glimbar-netease-tests-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(root);
		string path = Path.Combine(root, "cloudmusic.elog");
		try
		{
			DateTimeOffset now = new DateTimeOffset(2026, 11, 3, 17, 0, 0, TimeSpan.FromHours(8));
			NetEaseElogReader reader = new NetEaseElogReader();
			string first = Event(7, 1000, "\"playOneTrackInPlayingList\"," + MetadataJson()) +
				Event(7, 2000, "\"native播放资源load完成\",{\"songId\":\"123\"}");
			byte[] encoded = Encode(first);
			int split = Encoding.UTF8.GetBytes(Event(7, 1000, "\"playOneTrackInPlayingList\"," + MetadataJson())).Length + 25;
			File.WriteAllBytes(path, encoded[..split]);
			Assert.Null(reader.Poll(path, 7, now));

			File.AppendAllBytes(path, encoded[split..]);
			NetEasePlaybackSnapshot? snapshot = reader.Poll(path, 7, now);
			Assert.NotNull(snapshot);
			Assert.Equal("测试歌曲", snapshot.Title);
			Assert.Equal(TimeSpan.Zero, snapshot.Position);
			Assert.Equal(TimeSpan.FromSeconds(1), reader.Snapshot(now.AddSeconds(1))!.Position);

			byte[] pause = Encode(Event(7, 3000, "\"native播放state\",2"));
			File.WriteAllBytes(path, pause);
			NetEasePlaybackSnapshot? afterRotation = reader.Poll(path, 7, now.AddSeconds(2));
			Assert.Null(afterRotation);

			string second = Event(8, 1000, "\"playOneTrackInPlayingList\"," + MetadataJson("456", "新进程歌曲")) +
				Event(8, 2000, "\"native播放资源load完成\",{\"songId\":\"456\"}");
			File.WriteAllBytes(path, Encode(second));
			NetEasePlaybackSnapshot? newProcess = reader.Poll(path, 8, now.AddSeconds(5));
			Assert.Equal("新进程歌曲", newProcess!.Title);
			File.Delete(path);
			Assert.Null(reader.Poll(path, 8, now.AddSeconds(6)));
		}
		finally
		{
			if (Directory.Exists(root))
			{
				Directory.Delete(root, recursive: true);
			}
		}
	}

	[Fact]
	public void HistoricalReplayRestoresPlayedTimeAtRecordedRate()
	{
		DateTimeOffset localNow = new DateTimeOffset(2026, 11, 3, 17, 0, 13, TimeSpan.FromHours(8));
		NetEaseElogParser parser = new NetEaseElogParser();
		parser.Reset(7);
		string[] lines =
		[
			Event(7, 1000, "\"playOneTrackInPlayingList\"," + MetadataJson(), "1103/170000"),
			Event(7, 2000, "\"native播放资源load完成\",{\"songId\":\"123\"}", "1103/170000"),
			Event(7, 3000, "\"native播放state\",2", "1103/170005"),
			Event(7, 4000, "\"native播放state\",1", "1103/170010")
		];
		foreach (string line in lines)
		{
			Assert.True(NetEaseElogTime.TryParseHistorical(line, localNow, out DateTimeOffset observedAt));
			parser.ProcessLine(line, observedAt);
		}
		NetEasePlaybackSnapshot? snapshot = parser.Snapshot(localNow.ToUniversalTime());
		Assert.NotNull(snapshot);
		Assert.True(snapshot.IsPlaying);
		Assert.Equal(TimeSpan.FromSeconds(8), snapshot.Position);
	}

	private static string Event(int processId, ulong counter, string body, string date = "1103/170000")
	{
		return string.Create(CultureInfo.InvariantCulture, $"[{processId}:1:{date}:{counter}:INFO:app.cpp(1)] 【playing】,{body}\n");
	}

	private static string MetadataJson(string songId = "123", string title = "测试歌曲")
	{
		return "{\"track\":{\"id\":\"" + songId + "\",\"name\":\"" + title + "\",\"artists\":[{\"name\":\"歌手\"}],\"duration\":240000,\"album\":{\"name\":\"专辑\",\"picUrl\":\"http://p3.music.126.net/cover.jpg\"}}}";
	}

	private static byte[] Encode(string text) => EncodeBytes(Encoding.UTF8.GetBytes(text));

	private static byte[] EncodeBytes(ReadOnlySpan<byte> plain)
	{
		byte[] inverse = new byte[256];
		for (int value = 0; value <= 255; value++)
		{
			inverse[NetEaseElogCodec.Decode((byte)value)] = (byte)value;
		}
		byte[] encoded = new byte[plain.Length];
		for (int index = 0; index < plain.Length; index++)
		{
			encoded[index] = inverse[plain[index]];
		}
		return encoded;
	}
}
