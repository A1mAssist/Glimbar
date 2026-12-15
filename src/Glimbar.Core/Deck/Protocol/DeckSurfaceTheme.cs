namespace Glimbar.Core.Deck.Protocol;

public static class DeckSurfaceTheme
{
	public const string Glass = "glass";
	public const string Light = "light";
	public const string Dark = "dark";

	public static string ResolveTheme(string? surface) => surface switch
	{
		"glass" or "candyglass" or "christmas" or "acrylic" => Glass,
		"purewhite" or "chroma" => Light,
		_ => Dark
	};
}
