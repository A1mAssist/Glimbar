using SkiaSharp;

namespace Glimbar.Services.Integrations;

public sealed record LaunchSlot
{
	public string Path { get; set; }

	public string Label { get; set; }

	public SKImage? Icon { get; set; }

	public static readonly LaunchSlot Empty = new LaunchSlot("", "", null);

	public LaunchSlot(string path, string label, SKImage? icon)
	{
		this.Path = path;
		this.Label = label;
		this.Icon = icon;
	}

	public bool IsEmpty => Path.Length == 0;

	public void Deconstruct(out string path, out string label, out SKImage? icon)
	{
		path = Path;
		label = Label;
		icon = Icon;
	}
}
