using System.Diagnostics;
using System.IO;
using Glimbar.App;
using Glimbar.App.Features.Activity;
using Glimbar.App.Features.Lifecycle;
using Glimbar.Core.Integrations;
using Glimbar.Platform.Graphics;
using Glimbar.Services.Integrations;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class StartupServiceTests
{
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

	[Fact]
	public void DesktopWidgetsFollowPresetChangesEvenWhenTheWidgetListIsReused()
	{
		var empty = new AppSettings();
		var settings = empty with { DesktopWidgets = [new DesktopWidget("Clock", 160, 330)] };
		Assert.False(LifecycleCoordinator.ShouldSyncDesktopWidgets(empty, null));
		Assert.True(LifecycleCoordinator.ShouldSyncDesktopWidgets(settings, null));
		Assert.True(LifecycleCoordinator.ShouldSyncDesktopWidgets(empty, settings));
		Assert.True(LifecycleCoordinator.ShouldSyncDesktopWidgets(settings with { ClockStyle = "analog" }, settings));
		Assert.True(LifecycleCoordinator.ShouldSyncDesktopWidgets(settings with { DayClockSize = 125 }, settings));
		Assert.False(LifecycleCoordinator.ShouldSyncDesktopWidgets(settings with { ShowDownloadActivity = false }, settings));
	}

	[Theory]
	[InlineData(true, false, false, false, true)]
	[InlineData(false, true, true, false, false)]
	[InlineData(false, true, false, true, true)]
	[InlineData(false, false, true, true, true)]
	[InlineData(false, false, false, true, false)]
	public void PrivacyListeningNeedsAnIndicatorOrACallConsumer(bool indicator, bool camera, bool calls, bool inCall, bool expected)
	{
		var settings = new AppSettings { ShowPrivacyIndicator = indicator, CameraEnabled = camera, ShowCallActivity = calls };
		Assert.Equal(expected, LiveActivityCoordinator.NeedsPrivacyMonitoring(settings, inCall));
	}

	[Fact]
	public async Task CaptureStartupDoesNotWaitForFolderIoAndDropsAnObsoleteScan()
	{
		var root = Directory.CreateTempSubdirectory();
		using var release = new ManualResetEventSlim();
		var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		int scans = 0, updates = 0;
		string stale = Path.Combine(root.FullName, "stale");
		string pictures = root.CreateSubdirectory("pictures").FullName;
		string videos = root.CreateSubdirectory("videos").FullName;
		try
		{
			File.WriteAllText(Path.Combine(pictures, "sample.png"), "test");
			File.WriteAllText(Path.Combine(videos, "clip.mp4"), "test");
			using var library = new CaptureLibraryWatcher(() =>
			{
				if (Interlocked.Increment(ref scans) > 1) return (pictures, videos);
				entered.SetResult();
				release.Wait(Timeout);
				return (stale, stale);
			});
			library.Changed += () => { Interlocked.Increment(ref updates); published.TrySetResult(); };
			library.Refresh();
			Assert.Equal(0, scans);
			library.SetEnabled(true);
			await entered.Task.WaitAsync(Timeout);
			Assert.Empty(library.GetCaptures(CaptureKind.Screenshot));
			library.SetEnabled(false);
			library.SetEnabled(true);
			library.SetEnabled(true);
			release.Set();
			await published.Task.WaitAsync(Timeout);
			Assert.False(Directory.Exists(stale));
			Assert.Equal(2, scans);
			Assert.Equal(1, updates);
			Assert.Single(library.GetCaptures(CaptureKind.Screenshot));
			Assert.Single(library.GetCaptures(CaptureKind.Recording));
			library.SetEnabled(false);
			Assert.Empty(library.GetCaptures(CaptureKind.Screenshot));
			Assert.Null(library.GetOrQueueThumbnail(Path.Combine(pictures, "sample.png")));
		}
		finally
		{
			release.Set();
			root.Delete(recursive: true);
		}
	}

	[Fact]
	public void ReconnectingASecondaryDoesNotAccumulateWinEventSubscribers()
	{
		// No HWND is bound. Feed a filtered order change without a system hook or a desktop scan.
		using var primary = new ForegroundWindowWatcher();
		int first = 0, second = 0;
		primary.TopmostOrderChanged += () => first++;
		for (int i = 0; i < 5; i++)
		{
			using var secondary = new ForegroundWindowWatcher(primary);
			secondary.TopmostOrderChanged += () => second++;
			primary.DispatchWindowEvent(0x8002);
		}
		primary.DispatchWindowEvent(0x8002);
		Assert.Equal(6, first);
		Assert.Equal(5, second);
	}

	[Fact]
	public async Task ClearingExportFoldersDiscardsPendingActivityAndDetachesSubscriptions()
	{
		var root = Directory.CreateTempSubdirectory();
		try
		{
			using var exports = new ExportFolderWatcher(Stopwatch.StartNew());
			int wakes = 0;
			var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			exports.RefreshRequested += () => { Interlocked.Increment(ref wakes); pending.TrySetResult(); };
			await exports.SetWatchFoldersAsync([root.FullName, root.FullName]);
			Assert.False(exports.NeedsPolling());
			File.WriteAllText(Path.Combine(root.FullName, "export.mp4"), "test");
			await pending.Task.WaitAsync(Timeout);
			Assert.True(exports.NeedsPolling());
			await exports.SetWatchFoldersAsync([]);
			exports.PollExports();
			Assert.False(exports.NeedsPolling());
			Assert.Empty(exports.ActiveExports);
			Assert.Equal(1, wakes);
		}
		finally { root.Delete(recursive: true); }
	}

	[Fact]
	public async Task DownloadWatcherStartsOnceAndGoesIdleWhenDisabled()
	{
		var root = Directory.CreateTempSubdirectory();
		int resolutions = 0;
		try
		{
			using var downloads = new DownloadFolderWatcher(() =>
			{
				Interlocked.Increment(ref resolutions);
				return root.FullName;
			});
			var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			downloads.RefreshRequested += () => ready.TrySetResult();
			downloads.SetEnabled(false);
			downloads.PollDownloads();
			Assert.False(downloads.NeedsPolling());
			Assert.Equal(0, resolutions);
			downloads.SetEnabled(true);
			downloads.SetEnabled(true);
			await ready.Task.WaitAsync(Timeout);
			Assert.True(downloads.NeedsPolling());
			Assert.Equal(1, resolutions);
			downloads.SetEnabled(false);
			Assert.False(downloads.NeedsPolling());
			Assert.Empty(downloads.ActiveDownloads);
			ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
			downloads.SetEnabled(true);
			await ready.Task.WaitAsync(Timeout);
			Assert.Equal(2, resolutions);
			downloads.Dispose();
			downloads.SetEnabled(true);
			Assert.False(downloads.NeedsPolling());
		}
		finally { root.Delete(recursive: true); }
	}
}
