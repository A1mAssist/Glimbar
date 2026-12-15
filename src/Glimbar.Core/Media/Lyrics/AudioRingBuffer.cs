using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Glimbar.Core.Media.Lyrics;

public sealed class AudioRingBuffer
{
	private readonly int _channels;

	private readonly int _capacityFrames;

	private readonly float[] _samples;

	private long _nextFrame;

	public AudioRingBuffer(int channels, int capacityFrames)
	{
		if (channels <= 0)
		{
			throw new ArgumentOutOfRangeException(nameof(channels));
		}
		if (capacityFrames <= 0)
		{
			throw new ArgumentOutOfRangeException(nameof(capacityFrames));
		}
		_channels = channels;
		_capacityFrames = capacityFrames;
		_samples = new float[channels * capacityFrames];
	}

	public void Write(long startFrame, ReadOnlySpan<float> samples)
	{
		var (skip, offset, count) = GetOverlap(startFrame, samples.Length / _channels);
		int first = Math.Min(count, _samples.Length - offset);
		Mix(samples.Slice(skip, first), _samples.AsSpan(offset, first));
		if (count > first) Mix(samples.Slice(skip + first, count - first), _samples.AsSpan(0, count - first));
	}

	public float[] Read(long startFrame, int frameCount)
	{
		float[] output = new float[frameCount * _channels];
		var (skip, offset, count) = GetOverlap(startFrame, frameCount);
		int first = Math.Min(count, _samples.Length - offset);
		CopyClamped(_samples.AsSpan(offset, first), output.AsSpan(skip, first));
		if (count > first) CopyClamped(_samples.AsSpan(0, count - first), output.AsSpan(skip + first, count - first));
		DiscardBefore(startFrame + frameCount);
		return output;
	}

	// Intersect in frames once per block. Interleaved samples then occupy at most two spans.
	private (int Skip, int Offset, int Count) GetOverlap(long startFrame, int frameCount)
	{
		long start = Math.Max(startFrame, _nextFrame);
		long end = Math.Min(startFrame + frameCount, _nextFrame + _capacityFrames);
		if (end <= start) return default;
		return ((int)(start - startFrame) * _channels, GetOffset(start), (int)(end - start) * _channels);
	}

	private static void Mix(ReadOnlySpan<float> input, Span<float> output)
	{
		var source = MemoryMarshal.Cast<float, Vector<float>>(input);
		var target = MemoryMarshal.Cast<float, Vector<float>>(output);
		for (int i = 0; i < source.Length; i++) target[i] += source[i];
		for (int i = source.Length * Vector<float>.Count; i < input.Length; i++) output[i] += input[i];
	}

	private static void CopyClamped(ReadOnlySpan<float> input, Span<float> output)
	{
		var source = MemoryMarshal.Cast<float, Vector<float>>(input);
		var target = MemoryMarshal.Cast<float, Vector<float>>(output);
		for (int i = 0; i < source.Length; i++)
			target[i] = Vector.Clamp(source[i], -Vector<float>.One, Vector<float>.One);
		for (int i = source.Length * Vector<float>.Count; i < input.Length; i++) output[i] = Math.Clamp(input[i], -1f, 1f);
	}

	private void DiscardBefore(long frame)
	{
		if (frame > _nextFrame)
		{
			int count = (int)Math.Min(frame - _nextFrame, _capacityFrames) * _channels;
			int offset = GetOffset(_nextFrame);
			int first = Math.Min(count, _samples.Length - offset);
			Array.Clear(_samples, offset, first);
			if (count > first) Array.Clear(_samples, 0, count - first);
			_nextFrame = frame;
		}
	}

	private int GetOffset(long frame)
	{
		return (int)(frame % _capacityFrames) * _channels;
	}
}
