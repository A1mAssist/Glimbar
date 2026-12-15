using System.Diagnostics;
using Glimbar.App;
using Glimbar.Core.UiSupport;
using Glimbar.Platform.Graphics;
using SharpGen.Runtime;
using Xunit.Abstractions;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class GraphicsSynchronizationTests(ITestOutputHelper output)
{
	private static D3D12FenceTimeline.Operations StalledQueue => new(() => { }, _ => Result.Ok,
		() => 0, (_, _) => Result.Ok, () => false, () => { });

	[Fact]
	public void SignalFailureCannotPublishAnUnreachableTarget()
	{
		var attempts = new List<ulong>();
		using var timeline = new D3D12FenceTimeline(StalledQueue with
		{
			Signal = target =>
			{
				attempts.Add(target);
				return attempts.Count == 1 ? Result.Fail : Result.Ok;
			}
		});
		Assert.Throws<SharpGenException>(() => timeline.Signal());
		Assert.Equal(1UL, timeline.Signal());
		Assert.Equal(2UL, timeline.Signal());
		Assert.Equal([1UL, 1UL, 2UL], attempts);
	}

	[Fact]
	public void StoppedProgressExhaustsOneBudgetEvenWithAStaleWakeup()
	{
		using var renderer = new D3D12CompositionRenderer();
		Assert.Equal(1000u, renderer.FenceTimeoutMs);
		renderer.FenceTimeoutMs = uint.MaxValue;
		Assert.Equal(1000u, renderer.FenceTimeoutMs);
		int registrations = 0;
		using var timeline = new D3D12FenceTimeline(StalledQueue with
		{
			RegisterWait = (_, handle) =>
			{
				registrations++;
				((AutoResetEvent)handle).Set();
				return Result.Ok;
			}
		});
		ulong target = timeline.Signal();
		Assert.False(timeline.Wait(target, 0));
		Assert.Equal(0, registrations);
		var elapsed = Stopwatch.StartNew();
		Assert.False(timeline.Wait(target, renderer.FenceTimeoutMs));
		output.WriteLine($"Stalled queue returned in {elapsed.ElapsedMilliseconds} ms, budget {renderer.FenceTimeoutMs} ms.");
		Assert.InRange(elapsed.ElapsedMilliseconds, 950L, 1600L);
		Assert.Equal(1, registrations);
		timeline.Api = StalledQueue with { CompletedValue = () => target };
		Assert.True(timeline.Wait(target, 0));
	}

	[Fact]
	public void WaitFailureKeepsOneMarkerAndOnlyRetiresOnce()
	{
		int signals = 0, retirements = 0, releases = 0;
		ulong progress = 0;
		using var timeline = new D3D12FenceTimeline(StalledQueue with
		{
			Signal = _ => { signals++; return Result.Ok; },
			CompletedValue = () => progress,
			RegisterWait = (_, _) => Result.Fail,
			RetireCompletedWork = () => retirements++
		});
		var previousSink = AppLogger.Sink;
		ulong target;
		try
		{
			AppLogger.Sink = line => output.WriteLine(line);
			Assert.False(timeline.TryWaitForIdle(1000, out target));
		}
		finally { AppLogger.Sink = previousSink; }
		var slots = new WorkItemSlot<D3D12FenceTimeline>();
		slots.Add(timeline, 1, () => timeline.CanRelease(ref target), () => releases++);
		Assert.Equal(0, slots.RunReadySlots(1));
		Assert.Equal((1, 0, 0), (signals, retirements, releases));
		progress = target;
		Assert.Equal(1, slots.RunReadySlots(1));
		Assert.Equal(0, slots.RunReadySlots(1));
		Assert.Equal((1, 1, 1), (signals, retirements, releases));
	}

	[Fact]
	public void DeferredReleaseRetriesMissingSignalAndAcceptsOnlyCompletionOrConfirmedRemoval()
	{
		using var timeline = new D3D12FenceTimeline(StalledQueue with { Signal = _ => Result.Fail });
		ulong target = 0;
		Assert.False(timeline.CanRelease(ref target));
		Assert.Equal(0UL, target);
		timeline.Api = StalledQueue;
		Assert.False(timeline.CanRelease(ref target));
		Assert.Equal(1UL, target);
		timeline.Api = StalledQueue with { DeviceRemoved = () => throw new InvalidOperationException() };
		Assert.False(timeline.CanRelease(ref target));
		timeline.Api = StalledQueue with { CompletedValue = () => ulong.MaxValue };
		Assert.Throws<InvalidOperationException>(() => timeline.Wait(target, 0));
		timeline.Api = StalledQueue with { DeviceRemoved = () => true, Signal = _ => Result.Fail };
		Assert.True(timeline.CanRelease(ref target));
		Assert.True(timeline.TryWaitForIdle(10, out ulong removedTarget));
		Assert.Equal(0UL, removedTarget);
	}

	[Fact]
	public void EqualWorkBehindAnotherSlotRunsOnItsOwnTurn()
	{
		var slots = new WorkItemSlot<object>();
		var owner = new object();
		int calls = 0;
		Action free = () => calls++;
		Func<bool> done = () => true;
		int[] order = [1, 2, 1];
		foreach (int id in order) slots.Add(owner, id, done, free);
		Assert.Equal([1, 1, 1], order.Select(id => slots.RunReadySlots(id)).ToArray());
		Assert.Equal(3, calls);
		Assert.False(slots.HasSlot(1));
	}

	[Fact]
	public void BlockedOwnerCannotDelayOrRemoveAnotherEqualOwner()
	{
		var slots = new WorkItemSlot<string>();
		string first = new('a', 1), second = new('a', 1);
		var calls = new List<int>();
		Func<bool> ready = () => true;
		Action free = () => calls.Add(2);
		slots.Add(first, 1, () => false, () => calls.Add(1));
		slots.Add(first, 1, ready, free);
		slots.Add(second, 1, ready, free);
		slots.Add(second, 2, ready, free);
		slots.Add(first, 2, ready, free);
		Assert.Equal(1, slots.RunReadySlots(1));
		Assert.Equal([2], calls);
		Assert.Equal(3, slots.RunOwnerSlots(first));
		Assert.Equal(1, slots.RunReadySlots(2));
		Assert.Equal([2, 1, 2, 2, 2], calls);
	}
}
