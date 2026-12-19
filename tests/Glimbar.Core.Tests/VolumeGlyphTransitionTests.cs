using Glimbar.Core.Media;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class VolumeGlyphTransitionTests
{
	[Fact]
	public void ClassifiesMutedAndZeroAsSilentWithoutChangingLevel()
	{
		Assert.True(VolumeGlyphTransition.IsSilent(0f, false));
		Assert.True(VolumeGlyphTransition.IsSilent(0.8f, true));
		Assert.False(VolumeGlyphTransition.IsSilent(0.2f, false));
		Assert.False(VolumeGlyphTransition.IsHigh(0.2f, false));
		Assert.True(VolumeGlyphTransition.IsHigh(0.5f, false));
		Assert.False(VolumeGlyphTransition.IsHigh(0.8f, true));
		Assert.False(VolumeGlyphTransition.IsTop(0.5f, false));
		Assert.True(VolumeGlyphTransition.IsTop(0.8f, false));
		Assert.False(VolumeGlyphTransition.IsTop(0.8f, true));
	}

	[Fact]
	public void TopWaveAnimatesIndependentlyAboveTwoThirds()
	{
		var glyph = new VolumeGlyphTransition();
		glyph.Advance(0.016f, 0.5f, false, snap: true);
		Assert.Equal(1f, glyph.HighAmount);
		Assert.Equal(0f, glyph.TopAmount);

		glyph.Advance(0.016f, 0.8f, false, snap: false);
		Assert.InRange(glyph.TopAmount, 0.001f, 0.999f);
		Assert.True(glyph.IsAnimating);

		for (int step = 0; step < 80; step++)
		{
			glyph.Advance(0.016f, 0.8f, false, snap: false);
		}
		Assert.Equal(1f, glyph.TopAmount);
		Assert.False(glyph.IsAnimating);

		glyph.Advance(0.016f, 0.5f, false, snap: true);
		Assert.Equal(1f, glyph.HighAmount);
		Assert.Equal(0f, glyph.TopAmount);
	}

	[Fact]
	public void MuteCrossfadesToXAndUnmuteRestoresWaves()
	{
		var glyph = new VolumeGlyphTransition();
		glyph.Advance(1f, 0.8f, false, snap: true);
		Assert.Equal(1f, glyph.HighWeight);
		Assert.False(glyph.IsAnimating);

		glyph.Advance(0.016f, 0.8f, true, snap: false);
		Assert.InRange(glyph.SilentWeight, 0.001f, 0.999f);
		Assert.True(glyph.IsAnimating);
		Assert.Equal(1f, glyph.SilentWeight + glyph.LowWeight + glyph.HighWeight, 3);

		for (int step = 0; step < 80; step++)
		{
			glyph.Advance(0.016f, 0.8f, true, snap: false);
		}
		Assert.Equal(1f, glyph.SilentWeight);
		Assert.Equal(0f, glyph.HighWeight);
		Assert.False(glyph.IsAnimating);

		glyph.Advance(0.016f, 0.2f, false, snap: false);
		Assert.InRange(glyph.LowWeight, 0.001f, 0.999f);
		for (int step = 0; step < 80; step++)
		{
			glyph.Advance(0.016f, 0.2f, false, snap: false);
		}
		Assert.Equal(1f, glyph.LowWeight);
		Assert.Equal(0f, glyph.SilentWeight);
		Assert.False(glyph.IsAnimating);
	}

	[Fact]
	public void SnapSwitchesImmediatelyWhenMotionIsReduced()
	{
		var glyph = new VolumeGlyphTransition();
		glyph.Advance(0.016f, 0.8f, true, snap: true);
		Assert.Equal(1f, glyph.SilentWeight);
		Assert.Equal(0f, glyph.HighWeight);
		Assert.False(glyph.IsAnimating);
	}
}
