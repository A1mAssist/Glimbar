using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class PetInteractionTests
{
	[Fact]
	public void AllPetsChaseWithoutJumpingThenLieAtTheEdgeAndWakeForAPoke()
	{
		foreach (var kind in Enum.GetValues<PetKind>())
		{
			var pet = new PetSession(kind);
			pet.FollowPointer(0, 1.3f);
			var right = pet.Update(0.2);
			Assert.True(right.FacingRight);
			Assert.InRange(right.X, 0.51f, 0.99f);
			pet.FollowPointer(0.2, -0.4f);
			var turn = pet.Update(0.2);
			Assert.Equal(right.X, turn.X);
			Assert.Equal(right.Frame, turn.Frame);
			Assert.False(turn.FacingRight);
			Assert.Equal(PetClip.Walk, turn.Clip);
			var rest = pet.Update(1.3);
			Assert.Equal(0f, rest.X);
			Assert.Equal(PetClip.Sleep, rest.Clip);
			Assert.True(rest.FacingRight);
			pet.Interact(1.4);
			pet.FollowPointer(1.5, 0.9f);
			Assert.Equal(PetEffect.Heart, pet.Update(1.6).Effect);
			Assert.Equal(PetClip.Happy, pet.Update(1.9).Clip);
		}
	}

	[Theory]
	[InlineData(0f)]
	[InlineData(1f)]
	public void ACompletionCanFollowAnAlertWhoseLastFramesWereHidden(float target)
	{
		var pet = new PetSession(PetKind.Dog);
		pet.Notify(0, PetEffect.Device);
		pet.FollowPointer(0.1, target);
		Assert.Equal(PetEffect.Device, pet.Update(0.2).Effect);
		pet.Notify(4, PetEffect.Completed);
		Assert.Equal(PetEffect.Completed, pet.Update(4.1).Effect);
	}

	[Theory]
	[InlineData(PetEffect.Device, PetClip.Alert)]
	[InlineData(PetEffect.Completed, PetClip.Happy)]
	[InlineData(PetEffect.AlertMark, PetClip.Alert)]
	public void ReactionsAreTransientAndRespectReducedMotion(PetEffect effect, PetClip clip)
	{
		var pet = new PetSession(PetKind.Panda);
		pet.Notify(2, effect);
		var reaction = pet.Update(2.2);
		Assert.Equal(clip, reaction.Clip);
		Assert.Equal(effect, reaction.Effect);
		Assert.Equal(PetEffect.None, pet.Update(2.3, animate: false).Effect);
		Assert.Equal(uint.MaxValue, pet.FrameIntervalMs(2.3, animate: false));
		Assert.Equal(PetEffect.None, pet.Update(3.2).Effect);
	}
}
