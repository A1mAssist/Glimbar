using Glimbar.Core.Deck;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	public sealed record DeckApp
	{
		public DeckAction Action { get; set; }
		public string Path { get; set; }
		public byte[]? Icon { get; set; }

		public DeckApp(DeckAction action, string path, byte[]? icon)
		{
			Action = action;
			Path = path;
			Icon = icon;
		}

		public void Deconstruct(out DeckAction action, out string path, out byte[]? icon)
		{
			action = Action;
			path = Path;
			icon = Icon;
		}
	}
}
