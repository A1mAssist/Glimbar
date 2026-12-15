using Glimbar.Core.Media.Lyrics;

namespace Glimbar.Tests;

public sealed class SpringMotionTests
{
	// Positions and velocities from the original solver, including a change of direction in flight.
	[Theory]
	[InlineData(10f, 99.55223f, 348.44498f, 103.60446f, -59.87518f)]
	[InlineData(19.979f, 70.78729f, 237.28848f, 72.708435f, -78.69733f)]
	[InlineData(20f, 70.745255f, 237.14825f, 72.66398f, -78.698555f)]
	[InlineData(20.021f, 70.703224f, 237.00854f, 72.61951f, -78.69922f)]
	[InlineData(30f, 55.473995f, 188.11623f, 56.587402f, -75.33098f)]
	public void DampingPreservesMomentumAcrossFramesAndRetargeting(
		float damping, float position, float velocity, float turnedPosition, float turnedVelocity)
	{
		var spring = new SpringState(new SpringSpec(100, damping), 5);
		spring.SetTarget(105);
		spring.Step(0.05f);
		spring.Step(0.05f);
		Assert.Equal(position, spring.Step(0.125f), 0.001f);
		Assert.Equal(velocity, spring.Velocity, 0.001f);

		spring.SetTarget(-20);
		Assert.Equal(turnedPosition, spring.Step(0.03f), 0.001f);
		Assert.Equal(turnedVelocity, spring.Velocity, 0.001f);
		for (int i = 0; i < 300 && !spring.IsSettled; i++)
			spring.Step(1f / 60);
		Assert.True(spring.IsSettled);
		Assert.Equal(-20f, spring.Position);
		Assert.Equal(0f, spring.Velocity);
	}

	[Theory]
	[InlineData(0.999f)]
	[InlineData(1.001f)]
	public void BothEndsOfTheCriticalBandUseTheCriticalSolution(float ratio)
	{
		var spring = new SpringState(new SpringSpec(1, 2 * ratio));
		var critical = new SpringState(new SpringSpec(1, 2));
		spring.SetTarget(100);
		critical.SetTarget(100);
		Assert.Equal(critical.Step(0.25f), spring.Step(0.25f));
		Assert.Equal(critical.Velocity, spring.Velocity);
	}

	[Fact]
	public void BothAxesRespectPauseSpecChangesAndTheLongFrameCutoff()
	{
		var initial = new SpringVector(4, 8);
		var spring = new TwoAxisSpring(SpringSpec.Default, initial);
		spring.SetTarget(initial);
		Assert.True(spring.IsSettled);
		spring.SetTarget(initial + new SpringVector(30, -40));
		spring.SetSpec(SpringSpec.FromResponse(0.5f, 1f, 2f));
		Assert.Equal(0.5f, spring.Spec.Response, 5);
		Assert.Equal(1f, spring.Spec.DampingRatio, 5);
		Assert.Equal(initial, spring.Step(0));
		Assert.Equal(initial, spring.Step(-1));
		var offset = spring.Step(0.25f) - initial;
		Assert.False(spring.IsSettled);
		Assert.Equal(-4f / 3f, offset.Y / offset.X, 5);
		Assert.Equal(spring.Target, spring.Step(MathF.BitIncrement(0.25f)));
		Assert.Equal(SpringVector.Zero, spring.Velocity);
		Assert.True(spring.IsSettled);
		spring.SnapTo(initial);
		Assert.Equal(initial, spring.Target);
		Assert.Equal(initial, spring.Position);
	}

	[Fact]
	public void ThrottlingUsesNineOfTwelveSamplesAndNinetyConsecutiveLightFrames()
	{
		var physics = new ScrollPhysics();
		Observe(physics, 4, 7); // Exactly 70% of a 10 ms frame budget.
		Observe(physics, 8, 8);
		physics.ObserveFrame(double.NaN, 100, 1);
		physics.ObserveFrame(8, 0, 1);
		Assert.False(physics.IsThrottled());
		Observe(physics, 1, 8);
		Assert.True(physics.IsThrottled());
		Assert.Equal(2, physics.GetSubsteps(1));
		Assert.Equal(4, physics.GetSubsteps(3));
		Observe(physics, 89, 2);
		Observe(physics, 1, 3); // Exactly 30% interrupts recovery.
		Observe(physics, 89, 2);
		Assert.True(physics.IsThrottled());
		Observe(physics, 1, 2);
		Assert.False(physics.IsThrottled());
		Assert.False(physics.IsFullRateTrialActive());
		Assert.Equal(1, physics.GetSubsteps(0));
	}

	[Fact]
	public void FailedFullRateTrialsDoubleTheHoldUntilTheCapAndThenExpire()
	{
		var physics = new ScrollPhysics();
		foreach (int holdFrames in new[] { 900, 1800, 3600, 7200, 7200 })
		{
			Observe(physics, 12, 8);
			Assert.True(physics.IsThrottled());
			Assert.False(physics.IsFullRateTrialActive());
			Observe(physics, holdFrames - 1, 5);
			Assert.True(physics.IsThrottled());
			Observe(physics, 1, 5);
			Assert.False(physics.IsThrottled());
			Assert.True(physics.IsFullRateTrialActive());
		}
		Observe(physics, 59, 5);
		Assert.True(physics.IsFullRateTrialActive());
		Observe(physics, 1, 5);
		Assert.False(physics.IsFullRateTrialActive());
		Observe(physics, 12, 8);
		Observe(physics, 900, 5);
		Assert.True(physics.IsFullRateTrialActive());
	}

	private static void Observe(ScrollPhysics physics, int frames, double milliseconds)
	{
		for (int i = 0; i < frames; i++)
			physics.ObserveFrame(milliseconds, 100, 1);
	}
}
