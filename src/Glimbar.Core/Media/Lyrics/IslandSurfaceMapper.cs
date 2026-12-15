using Glimbar.Core.Rules;

namespace Glimbar.Core.Media.Lyrics;

public static class IslandSurfaceMapper
{
	public const string Black = "black";
	public const string Glass = "glass";
	public const string None = "none";

	public static StripBackground ParseBackground(string? value) => value?.Trim().ToLowerInvariant() switch
	{
		Glass => StripBackground.Glass,
		None => StripBackground.None,
		_ => StripBackground.Black
	};

	public static string ToSettingValue(StripBackground background) => background switch
	{
		StripBackground.Glass => Glass,
		StripBackground.None => None,
		_ => Black
	};

	public static IslandSurface ResolveSurface(StripBackground background, bool isBlackRequested, bool isOpaque, bool isDark, bool isSlim)
	{
		if (isOpaque && isDark && background == StripBackground.None)
			return IslandSurface.Clear;
		if (isBlackRequested && (isOpaque || isSlim) && background != StripBackground.Glass)
			return IslandSurface.Black;
		return IslandSurface.Theme;
	}

	public static bool IsGlassActive(StripBackground background, bool isVisible, bool isSlim) =>
		(!isVisible && !isSlim) || background == StripBackground.Glass;
}
