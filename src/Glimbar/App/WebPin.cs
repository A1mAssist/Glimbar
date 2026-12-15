namespace Glimbar.App;

public sealed record WebPin
{
	public string Name { get; set; }

	public string Url { get; set; }

	public string Icon { get; set; }

	public WebPin(string name, string url, string icon = "")
	{
		this.Name = name;
		this.Url = url;
		this.Icon = icon;
	}

	public void Deconstruct(out string name, out string url, out string icon)
	{
		name = Name;
		url = Url;
		icon = Icon;
	}
}
