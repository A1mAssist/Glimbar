namespace Glimbar.Core.Media.Lyrics;

public static class FadeWeight
{
	public static float Compute(bool isHovered, bool isActive, bool isVisible, float activeWeight, float idleWeight, float dim)
	{
		return ((!isHovered) ? (isVisible ? 1f : idleWeight) : (isActive ? activeWeight : 0f)) * (1f - dim);
	}
}
