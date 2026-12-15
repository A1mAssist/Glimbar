using Glimbar.Core.Media;
using Glimbar.Core.Media.Lyrics;

namespace Glimbar.Tests;

public sealed class MediaFrameTests
{
	[Fact]
	public void MixedAudioPreservesChannelsAcrossTheRingEndAndClearsDiscardedSamples()
	{
		var buffer = new AudioRingBuffer(2, 19);
		Assert.Equal(new float[28], buffer.Read(0, 14));
		// Two early frames and one past the capacity. The final half-frame is incomplete.
		float[] block = Enumerable.Range(0, 45).Select(i => i / 32f - 0.25f).ToArray();
		buffer.Write(12, block);
		buffer.Write(15, [-2, 3, 0.125f, -0.125f]);
		float[] expected = new float[44];
		for (int i = 0; i < 38; i++) expected[i + 2] = Math.Clamp(block[i + 4], -1f, 1f);
		expected[4] = -1;
		expected[5] = 1;
		expected[6] += 0.125f;
		expected[7] -= 0.125f;
		Assert.Equal(expected, buffer.Read(13, 22));
		buffer.Write(35, [0.1f, 0.2f, 0.3f]);
		Assert.Equal(new float[] { 0.1f, 0.2f, 0, 0 }, buffer.Read(35, 2));
		Assert.Equal(new float[38], buffer.Read(37, 19));
	}

	[Fact]
	public void MixClipsOnlyOnReadAndRetainsFutureAudioWhenSkippingAhead()
	{
		var buffer = new AudioRingBuffer(1, 43);
		buffer.Write(-9, [1, 1]);
		buffer.Write(6, Enumerable.Repeat(1.2f, 37).ToArray());
		buffer.Write(6, Enumerable.Repeat(-0.5f, 36).ToArray());
		buffer.Write(43, [-1]);
		var read = buffer.Read(7, 37);
		Assert.All(read[..35], sample => Assert.Equal(0.7f, sample, 5));
		Assert.Equal(1, read[35]);
		Assert.Equal(0, read[36]);
		Assert.Equal(new float[43], buffer.Read(44, 43));
	}

	[Fact]
	public void MatchingRateKeepsWholeFramesAndGivesTheConsumerItsOwnStereoArray()
	{
		float[] samples = [0.5f, -0.5f, 1];
		var stereo = new AudioResampler(48000, 2, 48000);
		var output = stereo.Process(samples);
		samples[0] = 0;
		Assert.Equal(new float[] { 0.5f, -0.5f }, output);
		Assert.Equal(new float[] { 0, 0, -0.5f, -0.5f, 1, 1 }, new AudioResampler(48000, 1, 48000).Process(samples));
	}

	[Fact]
	public void MonoInterpolationSpansBlocksAndDefersTheMissingSample()
	{
		var resampler = new AudioResampler(24000, 1, 48000);
		Assert.Equal(new float[] { 2, 2 }, resampler.Process([2]));
		Assert.Empty(resampler.Process([]));
		Assert.Equal(new float[] { 4, 4, 6, 6, 8, 8, 10, 10 }, resampler.Process([6, 10]));
	}

	[Theory]
	[InlineData(44100, 48000)]
	[InlineData(48000, 16000)]
	[InlineData(48000, 48000)]
	public void ChunkingKeepsThePhaseAndUsesOnlyTheFirstTwoChannels(int inputRate, int outputRate)
	{
		float[] input = [1, -1, 99, 3, -3, 99, 5, -5, 99, 7, -7, 99, 9, -9, 99];
		var resampler = new AudioResampler(inputRate, 3, outputRate);
		float[] split = [.. resampler.Process(input.AsSpan(0, 6)), .. resampler.Process(input.AsSpan(6, 3)),
			.. resampler.Process(input.AsSpan(9))];
		float[] stereo = [1, -1, 3, -3, 5, -5, 7, -7, 9, -9];
		var whole = new AudioResampler(inputRate, 2, outputRate).Process(stereo);
		Assert.Equal(whole, split);
	}

	[Fact]
	public void IncompleteFramesAreDiscardedAndInvalidRatesKeepTheirParameterNames()
	{
		var resampler = new AudioResampler(1, 2, 2);
		Assert.Equal(new float[] { 1, -1 }, resampler.Process([1, -1, 99]));
		Assert.Empty(resampler.Process([99]));
		Assert.Equal(new float[] { 2, -2, 3, -3 }, resampler.Process([3, -3]));
		Assert.Throws<ArgumentOutOfRangeException>("inRate", () => new AudioResampler(0, 1, 1));
		Assert.Throws<ArgumentOutOfRangeException>("inRate", () => new AudioResampler(1, 1, 0));
		Assert.Throws<ArgumentOutOfRangeException>("inChannels", () => new AudioResampler(1, 0, 1));
	}

	[Fact]
	public void TimelineUsesTheSessionOriginAndLimitsOnlyTheDurationToSevenDays()
	{
		var start = TimeSpan.FromHours(-2);
		var end = start + TimeSpan.FromDays(7);
		var position = end + TimeSpan.FromTicks(1);
		var stamp = DateTimeOffset.UnixEpoch;
		var report = TimelineReport.Create(position, start, end, stamp, true, 1.5);
		Assert.Equal(new TimelineReport(position - start, TimeSpan.FromDays(7), stamp, true, 1.5), report);
		Assert.False(report.IsBlank);
		var tooLong = TimelineReport.Create(position, start, position, null, false, 0);
		Assert.Equal(TimeSpan.Zero, tooLong.Duration);
		Assert.Equal(report.Position, tooLong.Position);
		Assert.Null(tooLong.Stamp);
		Assert.False(tooLong.IsBlank);
	}

	[Fact]
	public void InvalidOrOverflowingTimelineOffsetsFallBackIndependently()
	{
		var max = TimeSpan.MaxValue;
		var min = TimeSpan.MinValue;
		var one = TimeSpan.FromTicks(1);
		Assert.True(TimelineReport.Create(min, max, min, null, false, 1).IsBlank);
		Assert.True(TimelineReport.Create(-one, one, one, null, false, 1).IsBlank);
		Assert.True(new TimelineReport(TimeSpan.Zero, -one, null, false).IsBlank);
		var badPosition = TimelineReport.Create(max, min, min + one, null, true, 1);
		Assert.Equal(new TimelineReport(TimeSpan.Zero, one, null, true), badPosition);
		var badDuration = TimelineReport.Create(-one, min, max, null, false, 1);
		Assert.Equal(new TimelineReport(max, TimeSpan.Zero, null, false), badDuration);
	}

	[Fact]
	public void RepeatedReportMatchesTheSameInstantButPlaybackChangesStillAdvanceTheClock()
	{
		var stamp = DateTimeOffset.UnixEpoch;
		var report = new TimelineReport(TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(1), stamp, true, 2);
		var paused = report with { Stamp = stamp.ToOffset(TimeSpan.FromHours(1)), IsPlaying = false, Rate = 1 };
		Assert.True(report.Matches(paused));
		Assert.False(report.Matches(paused with { Stamp = null }));
		Assert.False(report.Matches(paused with { Position = TimeSpan.Zero }));
		Assert.False(report.Matches(paused with { Duration = TimeSpan.Zero }));
		Assert.True((report with { Stamp = null }).Matches(paused with { Stamp = null }));
		var timeline = LyricMediaTimeline.ApplyReport(LyricMediaTimeline.Empty, null, report, stamp);
		var now = stamp.AddSeconds(3);
		var updated = LyricMediaTimeline.ApplyReport(timeline, report, paused, now);
		Assert.Equal(TimeSpan.FromSeconds(11), updated.GetPosition(now.AddMinutes(1)));
		Assert.False(updated.IsPlaying);
	}

	[Fact]
	public void SessionPickerSkipsFinishedSessionsAndPrefersTimelineOverTransportControls()
	{
		var stopped = new SessionFacts("stopped", PlaybackState.Stopped, true, true, true);
		var paused = new SessionFacts("paused", PlaybackState.Paused, false, true, true);
		var timeline = new SessionFacts("timeline", PlaybackState.Opened, true, false, false);
		Assert.True(stopped.IsFinished);
		Assert.True((stopped with { State = PlaybackState.Closed }).IsFinished);
		Assert.Equal(3, paused.Weight);
		Assert.Equal(4, timeline.Weight);
		Assert.Equal(2, SessionPicker.Select([stopped, paused, timeline], "", "", stopped.Id));
		Assert.Equal(new SessionSeen("timeline", PlaybackState.Opened), new SessionSeen(timeline.Id, timeline.State));
	}
}
