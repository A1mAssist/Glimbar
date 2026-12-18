using System;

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

	public int OutputSampleCapacity(int inputSamples)
	{
		int frameCount = inputSamples / _channels;
		if (frameCount <= 0)
		{
			return 0;
		}
		if (_inputFramesPerOutputFrame == 1)
		{
			return frameCount * 2;
		}
		return ((int)Math.Ceiling(frameCount / _inputFramesPerOutputFrame) + 2) * 2;
	}

	public float[] Process(ReadOnlySpan<float> input)
	{
		float[] output = new float[OutputSampleCapacity(input.Length)];
		int written = Process(input, output);
		return written == output.Length ? output : output.AsSpan(0, written).ToArray();
	}

	public int Process(ReadOnlySpan<float> input, Span<float> output)
	{
		int frameCount = input.Length / _channels;
		if (frameCount == 0)
			return 0;

		// WASAPI commonly supplies the recorder's 48 kHz rate. There is no fractional
		// position or block-boundary interpolation to preserve at a 1:1 ratio.
		if (_inputFramesPerOutputFrame == 1)
		{
			if (_channels == 2)
			{
				input[..(frameCount * 2)].CopyTo(output);
			}
			else
			{
				for (int frame = 0; frame < frameCount; frame++)
				{
					(output[frame * 2], output[frame * 2 + 1]) = ReadFrame(input, frame);
				}
			}
			return frameCount * 2;
		}

		int lastIndex = frameCount - 1;
		int written = 0;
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
			if (written + 2 > output.Length)
				throw new InvalidOperationException("Audio resampler output buffer is too small.");
			output[written++] = start.Left + (end.Left - start.Left) * fraction;
			output[written++] = start.Right + (end.Right - start.Right) * fraction;
			_position += _inputFramesPerOutputFrame;
		}

		_lastFrame = ReadFrame(input, lastIndex);
		_position -= frameCount;
		return written;
	}

	private (float Left, float Right) ReadFrame(ReadOnlySpan<float> input, int frameIndex)
	{
		int offset = frameIndex * _channels;
		float left = input[offset];
		return (left, _channels == 1 ? left : input[offset + 1]);
	}
}
