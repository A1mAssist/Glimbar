using Glimbar.Services.Integrations;

namespace Glimbar.Tests;

public sealed class ControllerBatteryShutdownTests
{
	[Fact]
	public async Task SlowDeviceCannotHoldUpShutdownOrPublishAfterStop()
	{
		var started = new TaskCompletionSource<Thread>(TaskCreationOptions.RunContinuationsAsynchronously);
		using var resume = new ManualResetEventSlim();
		using var service = new ControllerBatteryService();
		int changes = 0;
		service.DevicesChanged += () => Interlocked.Increment(ref changes);
		service.StartMonitoring(TimeSpan.Zero, () =>
		{
			started.SetResult(Thread.CurrentThread);
			resume.Wait(TimeSpan.FromSeconds(5));
			return [new BluetoothDeviceInfo("late", "Pad", 50, false)];
		});
		Thread worker = await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
		try
		{
			await Task.Run(service.Dispose).WaitAsync(TimeSpan.FromSeconds(1));
			Assert.True(worker.IsAlive);
		}
		finally
		{
			resume.Set();
			Assert.True(worker.Join(TimeSpan.FromSeconds(5)));
		}
		Assert.Empty(service.GetDevices());
		Assert.Equal(0, changes);
	}

	[Fact]
	public async Task IdleWorkerWakesOnShutdownAndNotifiesAfterPublishing()
	{
		var changed = new TaskCompletionSource<Thread>(TaskCreationOptions.RunContinuationsAsynchronously);
		using var service = new ControllerBatteryService();
		var device = new BluetoothDeviceInfo("active", "Pad", 73, false);
		service.DevicesChanged += () => changed.TrySetResult(Thread.CurrentThread);
		service.StartMonitoring(TimeSpan.Zero, () => [device]);
		Thread worker = await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
		Assert.Equal(device, Assert.Single(service.GetDevices()));
		service.Dispose();
		Assert.True(worker.Join(TimeSpan.FromSeconds(5)));
	}

	[Fact]
	public async Task DisposeWaitsForAnAlreadyStartedNotificationBeforeReturning()
	{
		var entered = new ManualResetEventSlim();
		var release = new ManualResetEventSlim();
		using var service = new ControllerBatteryService();
		int changes = 0;
		service.DevicesChanged += () =>
		{
			Interlocked.Increment(ref changes);
			entered.Set();
			release.Wait(TimeSpan.FromSeconds(5));
		};
		service.StartMonitoring(TimeSpan.Zero, () => [new BluetoothDeviceInfo("pad", "Pad", 80, false)]);
		Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
		Task dispose = Task.Run(service.Dispose);
		await Task.Delay(100);
		Assert.False(dispose.IsCompleted);
		release.Set();
		await dispose.WaitAsync(TimeSpan.FromSeconds(5));
		Assert.Equal(1, Volatile.Read(ref changes));
	}
}
