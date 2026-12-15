using System;
using System.Collections.Generic;

namespace Glimbar.Core.Media.Lyrics;

public sealed class AudioResampler
{
	private const float InterpolationEpsilon = 1e-6f;

	private readonly int _channels;
	private readonly double _inputFramesPerOutputFrame;
	private double _position;
	private (float Left, float Right)? _lastFrame;

	public AudioResampler(int inRate, int inChannels, int outRate)
	{
		if (inRate <= 0 || outRate <= 0)
			throw new ArgumentOutOfRangeException(nameof(inRate));
		if (inChannels <= 0)
			throw new ArgumentOutOfRangeException(nameof(inChannels));

		_channels = inChannels;
		_inputFramesPerOutputFrame = (double)inRate / outRate;
	}

	public float[] Process(ReadOnlySpan<float> input)
	{
		int frameCount = input.Length / _channels;
		if (frameCount == 0)
			return Array.Empty<float>();

		// WASAPI commonly supplies the recorder's 48 kHz rate. There is no fractional
		// position or block-boundary interpolation to preserve at a 1:1 ratio.
		if (_inputFramesPerOutputFrame == 1)
		{
			if (_channels == 2) return input[..(frameCount * 2)].ToArray();
			var pairs = new float[frameCount * 2];
			for (int frame = 0; frame < frameCount; frame++)
				(pairs[frame * 2], pairs[frame * 2 + 1]) = ReadFrame(input, frame);
			return pairs;
		}

		int lastIndex = frameCount - 1;
		int capacity = (int)(frameCount / _inputFramesPerOutputFrame + 2) * 2;
		var stereo = new List<float>(capacity);
		while (true)
		{
			int index = (int)Math.Floor(_position);
			float fraction = (float)(_position - index);
			bool interpolate = fraction > InterpolationEpsilon;
			if (index > lastIndex || (index == lastIndex && interpolate))
				break;

			// A negative index bridges the last frame of the previous block and this block's first.
			if (index < 0 && !_lastFrame.HasValue)
			{
				_position = 0;
				continue;
			}
			var start = index < 0 ? _lastFrame.GetValueOrDefault() : ReadFrame(input, index);
			var end = interpolate ? ReadFrame(input, index + 1) : start;
			stereo.Add(start.Left + (end.Left - start.Left) * fraction);
			stereo.Add(start.Right + (end.Right - start.Right) * fraction);
			_position += _inputFramesPerOutputFrame;
		}

		_lastFrame = ReadFrame(input, lastIndex);
		_position -= frameCount;
		return stereo.ToArray();
	}

	private (float Left, float Right) ReadFrame(ReadOnlySpan<float> input, int frameIndex)
	{
		int offset = frameIndex * _channels;
		float left = input[offset];
		return (left, _channels == 1 ? left : input[offset + 1]);
	}
}
