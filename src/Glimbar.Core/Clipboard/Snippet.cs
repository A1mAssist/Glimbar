namespace Glimbar.Core.Clipboard;

public sealed record Snippet
{
	public string Name { get; set; }

	public string Text { get; set; }

	public Snippet(string name, string text)
	{
		this.Name = name;
		this.Text = text;

	}

	public void Deconstruct(out string name, out string text)
	{
		name = Name;
		text = Text;
	}
}
