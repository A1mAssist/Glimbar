using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.App.Features.Connectivity;
using Glimbar.Platform.Windows;

namespace Glimbar.App.Features.Lifecycle;

// Manual stress hooks, armed only when the matching GLIMBAR_TEST_* variable is set.
internal static class LifecycleTestHooks
{
	internal static void Arm(Action<Action> postToMainThread, AudioCoordinator audio)
	{
		RunHang(postToMainThread);
		RunSlowSound(postToMainThread, audio);
	}

	private static void RunHang(Action<Action> postToMainThread)
	{
		if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_HANG") != "1")
		{
			return;
		}
		AppLogger.Log("Test: the loop stops for 20 s in 15 s (GLIMBAR_TEST_HANG=1)");
		Task.Delay(TimeSpan.FromSeconds(15L)).ContinueWith(delegate
		{
			postToMainThread(() =>
			{
				AppLogger.Log("Test: the loop stops now");
				Thread.Sleep(TimeSpan.FromSeconds(20L));
				AppLogger.Log("Test: the loop runs again");
			});
		}, TaskScheduler.Default);
	}

	private static void RunSlowSound(Action<Action> postToMainThread, AudioCoordinator audio)
	{
		if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_SLOW_SOUND") != "1")
		{
			return;
		}
		AppLogger.Log("Test: the sound thread is held for 9 s in 15 s (GLIMBAR_TEST_SLOW_SOUND=1)");
		Task.Delay(TimeSpan.FromSeconds(15L)).ContinueWith(task =>
		{
			SoundDispatcher.Instance.Enqueue("the test hold", () =>
			{
				Thread.Sleep(TimeSpan.FromSeconds(9L));
			});
			for (int delaySeconds = 1; delaySeconds <= 9; delaySeconds++)
			{
				int second = delaySeconds;
				_ = Task.Delay(TimeSpan.FromSeconds(second)).ContinueWith(delegate
				{
					postToMainThread(() =>
					{
						long timestamp = Stopwatch.GetTimestamp();
						audio.PollPeakLevel();
						audio.GetLatestMicPeakLevel();
						if (second == 1)
						{
							audio.QueueVolumeChange(audio.VolumeSnapshot.Level);
						}
						AppLogger.Log($"Test: the loop ran {second} s into the hold; its sound asks took {Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds:0.0} ms");
					});
				}, TaskScheduler.Default);
			}
		}, TaskScheduler.Default);
	}
}
