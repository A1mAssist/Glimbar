namespace Glimbar.Core.Media.Lyrics;

public static class AnimationSpeed
{
	public const string Relaxed = "relaxed";

	public const string Normal = "normal";

	public const string Quick = "quick";

	public static float GetMultiplier(string? preset)
	{
		if (!(preset == "quick"))
		{
			if (preset == "relaxed")
			{
				return 0.75f;
			}
			return 1f;
		}
		return 1.45f;
	}
}
