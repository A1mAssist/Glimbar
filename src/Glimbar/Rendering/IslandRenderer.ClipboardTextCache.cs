namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	internal sealed class ClipboardTextCache(string text)
	{
		public string TrimmedText { get; } = text;
		public string? PathAndQuery { get; set; }
	}
}
