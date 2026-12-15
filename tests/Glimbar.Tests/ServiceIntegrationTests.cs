using System.Globalization;
using System.IO;
using System.Reflection;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Integrations;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Widgets.Data;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class ServiceIntegrationTests
{
	[Fact]
	public void ClipboardPicture_UsesExplicitImageBeforeSingleFileFallback()
	{
		var entry = new ClipboardEntry("", "", DateTimeOffset.UnixEpoch);
		Assert.Null(entry.PicturePath);
		Assert.False(entry.IsFiles);

		entry.Files = ["scan.JpG"];
		Assert.True(entry.IsFiles);
		Assert.False(entry.IsImage);
		Assert.Equal("scan.JpG", entry.PicturePath);

		entry.ImagePath = "capture.png";
		Assert.True(entry.IsImage);
		Assert.Equal("capture.png", entry.PicturePath);
		entry.ImagePath = null;
		entry.Files = ["one.png", "two.jpg"];
		Assert.Null(entry.PicturePath);
		entry.Files = ["notes.txt"];
		Assert.Null(entry.PicturePath);
		entry.Files = [];
		Assert.Null(entry.PicturePath);
		Assert.False(entry.IsFiles);
	}

	[Theory]
	[InlineData("clip.Mp4", true)]
	[InlineData("photo.CR3", true)]
	[InlineData("clip.webm.partial", false)]
	[InlineData("README", false)]
	public void MediaClassifier_UsesTheFinalExtension(string path, bool expected)
	{
		Assert.Equal(expected, MediaFileClassifier.IsMediaFile(path));
	}

	[Fact]
	public void MissingExecutable_UsesFileNameWithoutExtensionAsLabel()
	{
		string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "Editor.EXE");
		Assert.Equal("Editor", PinnedAppLauncher.GetAppLabel(path));
	}

	[Fact]
	public void Thumbnails_SkipFailedLoadsAndDeferDisposalOfTheOldestImage()
	{
		using var library = new CaptureLibraryWatcher();
		using var bitmap = new SKBitmap(1, 1);
		const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
		var type = typeof(CaptureLibraryWatcher);
		var cache = Assert.IsType<Dictionary<string, (SKImage? Image, DateTime Written)>>(
			type.GetField("_thumbnails", flags)?.GetValue(library));
		var lastUsed = Assert.IsType<Dictionary<string, long>>(type.GetField("_lastUsedAt", flags)?.GetValue(library));
		var trim = type.GetMethod("TrimThumbnailCache", flags);
		Assert.NotNull(trim);

		cache["unavailable"] = (null, default);
		Assert.Null(library.GetOrQueueThumbnail("unavailable"));
		Assert.Empty(lastUsed);
		long now = Environment.TickCount64;
		for (int index = 0; index < 24; index++)
		{
			string path = $"photo{index}";
			cache[path] = (SKImage.FromBitmap(bitmap), default);
			lastUsed[path] = now - 10000 + index;
		}
		trim.Invoke(library, null);
		Assert.Equal(25, cache.Count);

		var oldest = cache["photo0"].Image;
		Assert.NotNull(oldest);
		cache["new"] = (SKImage.FromBitmap(bitmap), default);
		lastUsed["new"] = now;
		trim.Invoke(library, null);
		Assert.False(cache.ContainsKey("photo0"));
		Assert.False(lastUsed.ContainsKey("photo0"));
		Assert.True(cache.ContainsKey("unavailable"));
		Assert.NotEqual(IntPtr.Zero, oldest.Handle);
		library.ReleaseUnusedThumbnails();
		Assert.Equal(IntPtr.Zero, oldest.Handle);
	}

	[Fact]
	public void ChatChannelChange_ClearsOnlyThatPlatformAndDoesNotStartInvalidChannels()
	{
		using var reader = new TwitchChatReader();
		var twitch = new ChatMessage(ChatPlatform.Twitch, "1", "a", "first", 0, DateTimeOffset.UnixEpoch);
		var youtube = new ChatMessage(ChatPlatform.YouTube, "1", "b", "second", 0, DateTimeOffset.UnixEpoch);
		reader.SeedDemoMessages([twitch, youtube]);
		int changes = 0;
		reader.ChatChanged += () => changes++;

		reader.ConfigureChannels(" invalid/name ", "");
		Assert.Equal(ChatStatus.Invalid, reader.TwitchSource.Status);
		Assert.Equal("invalid/name", reader.TwitchSource.Channel);
		Assert.Same(youtube, Assert.Single(reader.ChatLog.Messages));
		reader.ConfigureChannels("invalid/name", "");
		Assert.Equal(1, changes);

		reader.ConfigureChannels("", "invalid channel");
		Assert.Equal(ChatStatus.Off, reader.TwitchSource.Status);
		Assert.Equal(ChatStatus.Invalid, reader.YouTubeSource.Status);
		Assert.Empty(reader.ChatLog.Messages);
		Assert.Equal(2, changes);
	}

	[Fact]
	public void Lyrics_DisablingDuringDebounceCancelsThePendingTrack()
	{
		using var service = new LyricsService();
		var changes = new List<LyricsService.LyricsResult>();
		service.LyricsChanged += () => changes.Add(service.CurrentLyrics);
		service.SetEnabled(true);
		service.RequestLyrics("track", "artist", "title", "", TimeSpan.FromMinutes(2));
		service.RequestLyrics("track", "artist", "title", "", TimeSpan.FromMinutes(2));
		service.SetEnabled(false);

		Assert.Collection(changes,
			pending => Assert.Equal(new LyricsService.LyricsResult("track", null, true), pending),
			cleared => Assert.Equal(new LyricsService.LyricsResult("", null, false), cleared));
	}

	[Fact]
	public void OverlappingAppointmentsRefreshWhenTheShorterOneEnds()
	{
		using var service = new CalendarSubscriptionService();
		var now = DateTimeOffset.UnixEpoch;
		var longEvent = new CalendarEvent("Long", now, now.AddHours(2), false);
		var shortEvent = new CalendarEvent("Short", now.AddMinutes(5), now.AddMinutes(20), false);
		var later = new CalendarEvent("Later", now.AddMinutes(30), now.AddMinutes(50), false);
		typeof(CalendarSubscriptionService).GetField("_events", BindingFlags.NonPublic | BindingFlags.Instance)!
			.SetValue(service, new[] { longEvent, shortEvent, later });
		var first = service.GetUpcomingEvents(now, 2);
		Assert.Equal([longEvent, shortEvent], first);
		Assert.Same(first, service.GetUpcomingEvents(now.AddMinutes(10), 2, first));
		var second = service.GetUpcomingEvents(shortEvent.End, 2, first);
		Assert.Equal([longEvent, later], second);
		Assert.Equal([longEvent, shortEvent], first);
		var last = service.GetUpcomingEvents(later.End, 2, second);
		Assert.Same(longEvent, Assert.Single(last));
		Assert.Empty(service.GetUpcomingEvents(longEvent.End, 2, last));
		Assert.Empty(service.GetUpcomingEvents(now, 0, last));
		Assert.Equal([longEvent, shortEvent], service.GetUpcomingEvents(now, 2, last));
	}

	[Fact]
	public async Task Calendar_LocalSubscriptionLoadsThenClearsWhenDisabled()
	{
		string path = Path.GetTempFileName();
		try
		{
			using var service = new CalendarSubscriptionService();
			var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			service.CalendarChanged += () => changed.TrySetResult();
			var start = DateTime.UtcNow.AddHours(2);
			const string format = "yyyyMMdd'T'HHmmss'Z'";
			await File.WriteAllTextAsync(path, $"""
				BEGIN:VCALENDAR
				BEGIN:VEVENT
				DTSTART:{start.ToString(format, CultureInfo.InvariantCulture)}
				DTEND:{start.AddHours(1).ToString(format, CultureInfo.InvariantCulture)}
				SUMMARY:Review
				END:VEVENT
				END:VCALENDAR
				""");
			service.SetSubscriptionSource(path);
			await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
			Assert.Equal("", service.GetLastError());
			var appointment = Assert.Single(service.GetUpcomingEvents(DateTimeOffset.UtcNow, 1));
			Assert.Equal("Review", appointment.Title);
			Assert.Empty(service.GetUpcomingEvents(appointment.End, 1));
			service.SetSubscriptionSource("");
			Assert.Empty(service.GetEvents());
		}
		finally
		{
			File.Delete(path);
		}
	}

	[Fact]
	public void TextLayout_ReusesShapedRunsAndWrapsAtWordBoundaries()
	{
		using var layout = new TextLayoutEngine(18);
		var word = (Text: "Sample", Bold: false, Color: SKColors.White);
		var single = layout.LayoutWords([word], 0, 500);
		float width = single.Runs.Sum(placed => placed.Run.Width);
		Assert.True(width > 0);
		var wrapped = layout.LayoutWords([word, word], 0, width + 1);
		Assert.Equal(2, wrapped.Lines);
		Assert.Same(single.Runs[0].Run, wrapped.Runs[0].Run);
		Assert.Equal(0f, wrapped.Runs.First(placed => placed.Line == 1).X);
	}

	[Fact]
	public void TextLayout_KeepsCombiningAndKeycapSequencesInTheBaseFont()
	{
		using var layout = new TextLayoutEngine(18);
		var plain = Assert.Single(layout.ShapeEllipsizedText("A1", false, 500));
		var accented = Assert.Single(layout.ShapeEllipsizedText("A\u0301", false, 500));
		var keycap = Assert.Single(layout.ShapeEllipsizedText("1\uFE0F\u20E3", false, 500));
		Assert.Same(plain.Font, accented.Font);
		Assert.Same(plain.Font, keycap.Font);
	}

	[Fact]
	public void MediaCommands_LeaveEmptySnapshotUntouchedWithoutASession()
	{
		using var media = new MediaSession();
		int changes = 0;
		media.SnapshotChanged += () => changes++;
		media.TogglePlayPause();
		media.SkipNext();
		media.SkipPrevious();
		media.SeekToFraction(0.5);
		Assert.Same(MediaSnapshot.Empty, media.Snapshot);
		Assert.Null(media.ArtworkBytes);
		Assert.Equal(0, changes);
	}

	[Fact]
	public void MediaSeek_ClampsThePositionAndKeepsPublishedSnapshotsUnchanged()
	{
		using var media = new MediaSession();
		var original = MediaSnapshot.Empty with
		{
			HasSession = true,
			CanSeek = true,
			Timeline = new LyricMediaTimeline(TimeSpan.Zero, TimeSpan.FromMinutes(2), DateTimeOffset.UnixEpoch, false)
		};
		var snapshot = typeof(MediaSession).GetProperty(nameof(MediaSession.Snapshot));
		Assert.NotNull(snapshot);
		snapshot.SetValue(media, original);
		var published = new List<MediaSnapshot>();
		media.SnapshotChanged += () => published.Add(media.Snapshot);

		media.SeekToFraction(0.25);
		media.SeekToFraction(1.5);
		media.SeekToFraction(-0.5);

		Assert.Equal(TimeSpan.Zero, original.Timeline.Position);
		Assert.Collection(published,
			quarter => Assert.Equal(TimeSpan.FromSeconds(30), quarter.Timeline.Position),
			end => Assert.Equal(TimeSpan.FromMinutes(2), end.Timeline.Position),
			start => Assert.Equal(TimeSpan.Zero, start.Timeline.Position));
	}

	[Fact]
	public void StoppingAnUnavailableCameraDoesNotScheduleMoreShutdownWork()
	{
		const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
		using var camera = new CameraCaptureService();
		var generation = typeof(CameraCaptureService).GetField("_generation", flags)!;
		var state = typeof(CameraCaptureService).GetProperty(nameof(camera.State))!;
		foreach (var unavailable in new[] { CameraState.NoCamera, CameraState.Denied, CameraState.Failed })
		{
			state.SetValue(camera, unavailable);
			camera.StopCapture();
			Assert.Equal(unavailable, camera.State);
			Assert.Equal(0, generation.GetValue(camera));
			camera.ResetErrorState();
		}
		state.SetValue(camera, CameraState.Starting);
		camera.StopCapture();
		camera.StopCapture();
		Assert.Equal(CameraState.Off, camera.State);
		Assert.Equal(1, generation.GetValue(camera));
	}

	[Fact]
	public void DisposedCamera_RejectsRestartWithoutOpeningADevice()
	{
		var camera = new CameraCaptureService();
		camera.Dispose();
		camera.StartCapture();
		Assert.Equal(CameraState.Off, camera.State);
		Assert.Null(camera.CameraFrame);
	}
}
