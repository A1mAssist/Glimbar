using Glimbar.Core.Media.Lyrics;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class AudioPipelineTests
{
	[Fact]
	public void RingBufferMixesOverlapAndDropsFramesBeforeNextWindow()
	{
		var buffer = new AudioRingBuffer(1, 4);
		buffer.Write(0, [0.1f, 0.2f, 0.3f, 0.4f]);
		buffer.Write(2, [0.1f, 0.2f]);

		float[] mixed = buffer.Read(0, 4);
		Assert.Equal(0.1f, mixed[0], 4);
		Assert.Equal(0.2f, mixed[1], 4);
		Assert.Equal(0.4f, mixed[2], 4);
		Assert.Equal(0.6f, mixed[3], 4);

		float[] discarded = buffer.Read(0, 4);
		Assert.All(discarded, sample => Assert.Equal(0f, sample));
	}

	[Fact]
	public void RingBufferWrapsAndSoftLimitsWithoutHardClipping()
	{
		var wrap = new AudioRingBuffer(2, 4);
		wrap.Write(0, [0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f]);
		wrap.Read(0, 4);
		wrap.Write(4, [0.05f, 0.1f, 0.15f, 0.2f, 0.25f, 0.3f, 0.35f, 0.4f]);
		Assert.Equal([0.05f, 0.1f, 0.15f, 0.2f, 0.25f, 0.3f, 0.35f, 0.4f], wrap.Read(4, 4));

		var limiter = new AudioRingBuffer(1, 4);
		limiter.Write(0, [0.8f, -0.8f, 1.5f, -1.5f]);
		float[] limited = limiter.Read(0, 4);
		Assert.Equal(0.8f, limited[0], 5);
		Assert.Equal(-0.8f, limited[1], 5);
		Assert.InRange(limited[2], 0.8f, 1f);
		Assert.True(limited[2] > limited[0]);
		Assert.InRange(limited[3], -1f, -0.8f);
		Assert.True(limited[3] < limited[1]);
		Assert.Equal(2, limiter.LimitedSamples);
		Assert.Throws<ArgumentOutOfRangeException>(() => new AudioRingBuffer(0, 4));
		Assert.Throws<ArgumentOutOfRangeException>(() => new AudioRingBuffer(1, 0));
	}

	[Fact]
	public void ResamplerPreservesOneToOneAndMonoToStereo()
	{
		var stereo = new AudioResampler(48_000, 2, 48_000);
		float[] input = [0.1f, 0.2f, 0.3f, 0.4f];
		float[] output = new float[4];
		Assert.Equal(4, stereo.Process(input, output));
		Assert.Equal(input, output);
		Assert.Equal(4, stereo.OutputSampleCapacity(4));

		var mono = new AudioResampler(44_100, 1, 44_100);
		float[] monoOutput = new float[4];
		Assert.Equal(4, mono.Process([0.25f, -0.5f], monoOutput));
		Assert.Equal([0.25f, 0.25f, -0.5f, -0.5f], monoOutput);
		Assert.Throws<ArgumentOutOfRangeException>(() => new AudioResampler(0, 2, 48_000));
		Assert.Throws<ArgumentOutOfRangeException>(() => new AudioResampler(48_000, 0, 48_000));
	}

	[Fact]
	public void ResamplerStaysContinuousAcrossBlockBoundaries()
	{
		float[] monoInput = Enumerable.Range(1, 100).Select(index => (float)index).ToArray();
		float[] oneShot = new AudioResampler(48_000, 1, 44_100).Process(monoInput);
		var split = new AudioResampler(48_000, 1, 44_100);
		float[] joined = split.Process(monoInput.AsSpan(0, 50)).Concat(split.Process(monoInput.AsSpan(50))).ToArray();
		Assert.Equal(oneShot.Length, joined.Length);
		for (int index = 0; index < oneShot.Length; index++)
		{
			Assert.Equal(oneShot[index], joined[index], 4);
		}
		Assert.InRange(oneShot.Length, 180, 190);
		Assert.Equal(1f, oneShot[0], 4);
		Assert.Equal(1f, oneShot[1], 4);

		float[] stereoInput = Enumerable.Range(1, 120).SelectMany(frame => new[] { (float)frame, frame * 10f }).ToArray();
		float[] singleStereo = new AudioResampler(44_100, 2, 48_000).Process(stereoInput);
		var stereo = new AudioResampler(44_100, 2, 48_000);
		float[] combined = stereo.Process(stereoInput.AsSpan(0, 160)).Concat(stereo.Process(stereoInput.AsSpan(160))).ToArray();
		Assert.Equal(singleStereo.Length, combined.Length);
		for (int index = 0; index < singleStereo.Length; index++)
		{
			Assert.Equal(singleStereo[index], combined[index], 4);
		}
		Assert.True(singleStereo.Length > stereoInput.Length);
	}

	[Fact]
	public void ResamplerRejectsTooSmallOutputBuffer()
	{
		var resampler = new AudioResampler(2, 1, 1);
		float[] tiny = new float[1];
		Assert.Throws<InvalidOperationException>(() => resampler.Process([1f, 2f], tiny));
	}
}
