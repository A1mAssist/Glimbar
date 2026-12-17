using System;
using System.Collections.Generic;

namespace Glimbar.Core.Widgets.Data;

public sealed record PetFrame(string[] Rows, float Seconds, float OffsetX = 0f, float OffsetY = 0f);

public sealed class PetAnimationClip
{
	public PetAnimationClip(PetClip kind, bool loop, IReadOnlyList<PetFrame> frames)
	{
		if (frames.Count == 0)
			throw new ArgumentException("A pet animation clip needs at least one frame.", nameof(frames));

		Clip = kind;
		Loop = loop;
		Frames = frames;
		float total = 0f;
		for (int index = 0; index < frames.Count; index++)
			total += MathF.Max(0.01f, frames[index].Seconds);
		DurationSeconds = total;
	}

	public PetClip Clip { get; }

	public bool Loop { get; }

	public IReadOnlyList<PetFrame> Frames { get; }

	public float DurationSeconds { get; }

	public PetFrame FrameAt(double elapsedSeconds, out int frameIndex, out float frameProgress)
	{
		double duration = DurationSeconds;
		double local = Math.Max(0.0, elapsedSeconds);
		local = Loop ? local % duration : Math.Min(local, duration - 0.0001);
		double cursor = 0.0;
		for (int index = 0; index < Frames.Count; index++)
		{
			double seconds = Math.Max(0.01f, Frames[index].Seconds);
			if (local < cursor + seconds || index == Frames.Count - 1)
			{
				frameIndex = index;
				frameProgress = (float)Math.Clamp((local - cursor) / seconds, 0.0, 1.0);
				return Frames[index];
			}
			cursor += seconds;
		}

		frameIndex = Frames.Count - 1;
		frameProgress = 1f;
		return Frames[^1];
	}
}
