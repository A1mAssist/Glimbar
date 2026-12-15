namespace Glimbar.Rendering;

public sealed record WebSite
{
	public string Key { get; set; }

	public string Name { get; set; }

	public string Url { get; set; }

	public string IconFile { get; set; }

	public WebSite(string key, string name, string url, string iconFile = "")
	{
		this.Key = key;
		this.Name = name;
		this.Url = url;
		this.IconFile = iconFile;
	}

	public void Deconstruct(out string key, out string name, out string url, out string iconFile)
	{
		key = Key;
		name = Name;
		url = Url;
		iconFile = IconFile;
	}
}
