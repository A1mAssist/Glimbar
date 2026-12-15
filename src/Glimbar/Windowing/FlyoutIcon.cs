using System;

namespace Glimbar.Windowing;

internal sealed record FlyoutIcon
{
	public string Key { get; set; }

	public string Name { get; set; }

	public byte[]? Pixels { get; set; }

	public int Size { get; set; }

	public bool Pale { get; set; }

	public bool Running { get; set; }

	public FlyoutIcon(string key, string name, byte[]? pixels, int size, bool pale, bool running)
	{
		this.Key = key;
		this.Name = name;
		this.Pixels = pixels;
		this.Size = size;
		this.Pale = pale;
		this.Running = running;
	}

	public bool MatchesVisuals(FlyoutIcon other)
	{
		if (Name == other.Name && Size == other.Size && Pale == other.Pale && Running == other.Running)
		{
			if (Pixels != other.Pixels)
			{
				if (Pixels != null && other.Pixels != null)
				{
					return ((ReadOnlySpan<byte>)Pixels.AsSpan()).SequenceEqual((ReadOnlySpan<byte>)other.Pixels);
				}
				return false;
			}
			return true;
		}
		return false;
	}

	public void Deconstruct(
		out string key,
		out string name,
		out byte[]? pixels,
		out int size,
		out bool pale,
		out bool running)
	{
		key = Key;
		name = Name;
		pixels = Pixels;
		size = Size;
		pale = Pale;
		running = Running;
	}
}
