using System.Diagnostics;
using Glimbar.App.Features.Media;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using SkiaSharp;
using Xunit;
using Xunit.Abstractions;

namespace Glimbar.Tests;

public sealed class MediaTrackChangeTests(ITestOutputHelper output)
{
	private static readonly MediaSession.MediaClock Playing = new(true, default, true, true, true);

	private static byte[] Cover(SKColor color)
	{
		using var bitmap = new SKBitmap(32, 32);
		bitmap.Erase(color);
		using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
		return png.ToArray();
	}

	[Theory]
	[InlineData(false, false)]
	[InlineData(false, true)]
	[InlineData(true, false)]
	[InlineData(true, true)]
	public async Task FirstVisibleTitleFrameDoesNotWaitForTheThumbnailGetter(bool expanded, bool reduceMotion)
	{
		using var session = new MediaSession(); // No InitializeAsync: no system player or real commands.
		var metrics = new IslandMetrics();
		var panel = new CardPanelController(metrics);
		panel.SetTitleInPill(true);
		panel.SetMediaSessionAvailable(true);
		panel.SetMediaPlaying(true);
		panel.SetOpenRequested(expanded);
		panel.SnapToTargets();
		using var renderer = new IslandRenderer(metrics)
		{
			Theme = ThemePalette.Resolve("pureblack", "blue"), UseAlbumBackground = false, ReduceMotion = reduceMotion
		};
		using var frame = new SKBitmap(512, 220);
		using var canvas = new SKCanvas(frame);
		(SKColor Art, int Ink) Draw(double now, SKImage? artwork)
		{
			canvas.Clear(SKColors.Transparent);
			renderer.DrawFrame(canvas, 1, frame.Width, panel, session.Snapshot, artwork, default,
				PanelContent.Empty, DateTimeOffset.UnixEpoch, now);
			var bounds = renderer.GetIslandBounds(panel, frame.Width);
			int ink = 0;
			var text = expanded ? SKRect.Create(bounds.Left + 112, bounds.Top + 36, 120, 40) : SKRect.Inflate(bounds, -48, -6);
			for (int y = (int)text.Top; y < text.Bottom; y++)
				for (int x = (int)text.Left; x < text.Right; x++)
					if (frame.GetPixel(x, y).Green > 8) ink++;
			var art = frame.GetPixel((int)(bounds.Left + panel.ArtworkAnchor.X + panel.ArtworkSize / 2),
				(int)(bounds.Top + panel.ArtworkAnchor.Y + panel.ArtworkSize / 2));
			return (art, ink);
		}

		int version = 0;
		await session.ApplyMetadata(Playing, "offline", " ", "", "", _ => Task.FromResult<byte[]?>(Cover(SKColors.Blue)));
		Assert.True(session.TryTakeUpdatedArtwork(ref version, out var first));
		using var oldCover = first;
		var before = Draw(1, first);
		Assert.True(before.Art.Blue > 200);
		var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		using var resume = new ManualResetEventSlim();
		var elapsed = Stopwatch.StartNew();
		Task loading = session.ApplyMetadata(Playing, "offline", "NEXT", "", "", _ =>
		{
			started.SetResult();
			resume.Wait(TimeSpan.FromSeconds(5));
			return Task.FromResult<byte[]?>(Cover(SKColors.Red));
		});
		double metadataMs = elapsed.Elapsed.TotalMilliseconds;
		try
		{
			await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
			Assert.True(session.Snapshot.ArtworkPending);
			var firstFrame = Draw(2, first);
			double firstDrawMs = elapsed.Elapsed.TotalMilliseconds;
			// The expanded card fades the outgoing title for 200 ms. At 60 Hz the first
			// non-transparent incoming frame is the next sample after that boundary.
			if (expanded && !reduceMotion)
			{
				Assert.Equal(before.Ink, firstFrame.Ink);
				Assert.True(Draw(2 + 13d / 60, first).Ink > before.Ink);
			}
			else Assert.True(firstFrame.Ink > before.Ink);
			output.WriteLine($"Metadata commit: {metadataMs:F3} ms; first CPU draw including worker start and pixel probe: {firstDrawMs:F3} ms.");
			Assert.Equal(!reduceMotion, firstFrame.Art.Blue > 200);
			Assert.True(Draw(2.5, first).Art.Blue < 100);
			Assert.False(loading.IsCompleted);
		}
		finally { resume.Set(); }
		double releasedMs = elapsed.Elapsed.TotalMilliseconds;
		await loading.WaitAsync(TimeSpan.FromSeconds(3));
		double coverMs = elapsed.Elapsed.TotalMilliseconds;
		Assert.False(session.Snapshot.ArtworkPending);
		Assert.True(session.TryTakeUpdatedArtwork(ref version, out var next));
		using var newCover = next;
		Assert.True(Draw(2.52, next).Art.Red > 200);
		output.WriteLine($"Cover after unblock: {coverMs - releasedMs:F3} ms; first draw with cover: {elapsed.Elapsed.TotalMilliseconds - coverMs:F3} ms.");
	}

	[Fact]
	public async Task SupersededReadCannotReplaceANewerCoverEvenWhenTheTrackNameRepeats()
	{
		using var session = new MediaSession();
		var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
		var late = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
		Task old = session.ApplyMetadata(Playing, "offline", "Same", "", "", token =>
		{
			started.SetResult(token);
			return late.Task;
		});
		var token = await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
		var current = Cover(SKColors.Red);
		await session.ApplyMetadata(Playing, "offline", "Same", "", "", _ => Task.FromResult<byte[]?>(current));
		var snapshot = session.Snapshot;
		Assert.True(token.IsCancellationRequested);
		late.SetResult(Cover(SKColors.Blue));
		await old.WaitAsync(TimeSpan.FromSeconds(3));
		Assert.Same(snapshot, session.Snapshot);
		Assert.Same(current, session.ArtworkBytes);
	}

	[Fact]
	public async Task IdenticalRefreshDoesNotWakeTheRendererButAnotherTrackSharingItsCoverDoes()
	{
		using var session = new MediaSession();
		byte[] bytes = Cover(SKColors.Red);
		Task Refresh(string title) => session.ApplyMetadata(Playing, "offline", title, "", "Album",
			_ => Task.FromResult<byte[]?>(bytes.ToArray()));
		await Refresh("First");
		var original = session.Snapshot;
		int signals = 0;
		session.SnapshotChanged += () => Interlocked.Increment(ref signals);
		await Refresh("First");
		Assert.Same(original, session.Snapshot);
		Assert.Equal(0, signals);
		await Refresh("Next");
		Assert.Equal("Next", session.Snapshot.Title);
		Assert.False(session.Snapshot.ArtworkPending);
		Assert.Equal(original.ArtworkVersion, session.Snapshot.ArtworkVersion);
		Assert.Equal(1, signals);
	}

	[Fact]
	public void ClockOnlyChangesDoNotRepaintAHorizontallyDockedPill()
	{
		var panel = new CardPanelController(new IslandMetrics());
		panel.SetMediaSessionAvailable(true);
		panel.SetMediaPlaying(true);
		panel.SnapToTargets();
		Assert.Equal(IslandMode.Compact, panel.Mode);
		Assert.False(MediaCoordinator.ShowsTransportChanges(panel));
		panel.SetSidePlacement(true);
		Assert.True(MediaCoordinator.ShowsTransportChanges(panel));
		panel.SetSidePlacement(false);
		panel.SetOpenRequested(true);
		panel.SnapToTargets();
		Assert.True(MediaCoordinator.ShowsTransportChanges(panel));
	}
}
