using System.Collections.Concurrent;
using Glimbar.Platform.Windows;

namespace Glimbar.Tests;

public sealed class MusicSessionSwitchTests
{
	[Fact]
	public async Task SwitchingDuringAScanImmediatelyScansOnlyTheLatestSourceEvenWithPanelClosed()
	{
		var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var next = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
		using var resume = new ManualResetEventSlim();
		var scans = new ConcurrentQueue<string>();
		using var monitor = new MusicSessionMonitor(source =>
		{
			scans.Enqueue(source);
			if (source == "one")
			{
				started.SetResult();
				resume.Wait(TimeSpan.FromSeconds(5));
			}
			else next.TrySetResult(source);
			return MusicSessionMonitor.MusicSourceSnapshot.Empty;
		});
		monitor.UpdateSource("one", false, 0);
		await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
		monitor.UpdateSource("two", false, 0.1);
		monitor.UpdateSource("three", false, 0.2);
		resume.Set();
		Assert.Equal("three", await next.Task.WaitAsync(TimeSpan.FromSeconds(3)));
		Assert.Equal(["one", "three"], scans);
	}
}
