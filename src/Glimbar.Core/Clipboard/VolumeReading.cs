using System;

namespace Glimbar.Core.Clipboard;

public record struct VolumeReading(float Level, bool Muted)
{
	private const float _volumeEpsilon = 0.0005f;

	public bool DiffersFrom(VolumeReading other)
	{
		if (Muted == other.Muted)
		{
			return MathF.Abs(Level - other.Level) > 0.0005f;
		}
		return true;
	}
}
