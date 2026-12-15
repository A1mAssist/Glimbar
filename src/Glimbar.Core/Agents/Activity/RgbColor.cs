namespace Glimbar.Core.Agents.Activity;

public record struct RgbColor(byte R, byte G, byte B)
{
	public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";
}
