using System;
using Glimbar.Core.Integrations;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Core.Clipboard;

namespace Glimbar.Core.Media.Lyrics;

public static class LyricStyleCatalog
{
	public const string Album = "album";

	public const string Plain = "plain";

	public const string Wave = "wave";

	public const string Pixels = "pixels";

	public const string Comet = "comet";

	public const string Shape = "shape";

	public const string Simple = "simple";

	public const string Hearts = "hearts";

	public static readonly string[] ParticleStyles = new string[6]
	{
		"wave",
		"pixels",
		"comet",
		"shape",
		"simple",
		"hearts"
	};

	public static string NormalizeStyle(string? key)
	{
		if (key == null || !ParticleStyles.Contains(key, StringComparer.OrdinalIgnoreCase))
		{
			return "wave";
		}
		return key.ToLowerInvariant();
	}

	public static bool IsParticleStyle(string? style)
	{
		return !string.Equals(style, "plain", StringComparison.OrdinalIgnoreCase);
	}

	public static float[] BuildWeights(string seed, int count)
	{
		uint state = 7;
		foreach (char character in seed)
			state = state * 31 + character;

		float NextSample()
		{
			state = state * 1664525 + 1013904223;
			return state / 4294967296f;
		}

		var weights = new float[count];
		float level = 0.5f;
		for (int index = 0; index < count; index++)
		{
			level = Math.Clamp(level + (NextSample() - 0.5f) * 0.45f, 0.15f, 1f);
			float edge = Math.Min(1f, Math.Min((index + 2) / 10f, (count - index) / 8f + 0.2f));
			weights[index] = Math.Max(0.14f, level * (0.6f + 0.4f * NextSample()) * edge);
		}
		return weights;
	}

	public static float QuantizeLevel(float value, int direction)
	{
		float step = ((direction > 0) ? 0.05f : (-0.05f));
		return Math.Clamp(MathF.Round((value + step) * 20f) / 20f, 0f, 1f);
	}
}
