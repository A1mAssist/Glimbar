using Glimbar.Core.Common;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class MaintenanceCadenceTests
{
	[Fact]
	public void FirstPassRunsThenWaitsForTheIntervalWithoutCatchUpBursts()
	{
		var cadence = new MaintenanceCadence(0.25);

		Assert.True(cadence.Consume(10.0));
		Assert.False(cadence.Consume(10.249));
		Assert.True(cadence.Consume(10.25));
		Assert.False(cadence.Consume(10.26));
		Assert.True(cadence.Consume(20.0));
		Assert.False(cadence.Consume(20.01));
	}

	[Fact]
	public void InvalidationRunsImmediatelyAndIsConsumedOnce()
	{
		var cadence = new MaintenanceCadence(1.0);
		Assert.True(cadence.Consume(5.0));

		Assert.True(cadence.Consume(5.01, invalidated: true));
		Assert.False(cadence.Consume(5.02));
		Assert.False(cadence.Consume(5.5));
		Assert.True(cadence.Consume(6.01));
	}

	[Fact]
	public void InvalidateBeforeConsumeMakesTheNextPassDue()
	{
		var cadence = new MaintenanceCadence(1.0);
		Assert.True(cadence.Consume(1.0));

		cadence.Invalidate();

		Assert.True(cadence.Consume(1.1));
		Assert.False(cadence.Consume(1.2));
	}

	[Fact]
	public void ForegroundChangeStartsAShortBurstThenFallsBackToIdleScanning()
	{
		var cadence = new ScreenshotSessionCadence();

		Assert.True(cadence.ObserveForeground(0.0, 10));
		Assert.True(cadence.InBurst(0.99));
		Assert.False(cadence.InBurst(1.0));
		Assert.True(cadence.TryBeginScan(0.0, force: false, 10));
		Assert.False(cadence.TryBeginScan(0.05, force: false, 10));
		Assert.True(cadence.TryBeginScan(0.1, force: false, 10));
		Assert.True(cadence.TryBeginScan(0.2, force: false, 10));
		Assert.True(cadence.TryBeginScan(1.0, force: false, 10));
		Assert.False(cadence.TryBeginScan(1.15, force: false, 10));
		Assert.False(cadence.TryBeginScan(1.5, force: false, 10));
		Assert.True(cadence.TryBeginScan(2.0, force: false, 10));
	}

	[Fact]
	public void ForcedForegroundScanIsNotRepeatedByTheNextObservedForeground()
	{
		var cadence = new ScreenshotSessionCadence();

		Assert.True(cadence.TryBeginScan(1.0, force: true, 42));
		Assert.True(cadence.ObserveForeground(1.0, 42));
		Assert.False(cadence.TryBeginScan(1.0, force: false, 42));
		Assert.True(cadence.TryBeginScan(1.1, force: false, 42));
	}

}
