namespace Glimbar.Core.Clipboard;

public sealed record BrowserExtension
{
	public string Id { get; set; }

	public string Name { get; set; }

	public string Folder { get; set; }

	public bool Enabled { get; set; }

	public bool Pinned { get; set; }

	public BrowserExtension(string id, string name, string folder, bool enabled = true, bool pinned = false)
	{
		this.Id = id;
		this.Name = name;
		this.Folder = folder;
		this.Enabled = enabled;
		this.Pinned = pinned;

	}

	public void Deconstruct(out string id, out string name, out string folder, out bool enabled, out bool pinned)
	{
		id = Id;
		name = Name;
		folder = Folder;
		enabled = Enabled;
		pinned = Pinned;
	}
}
