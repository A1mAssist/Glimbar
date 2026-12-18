using System;

namespace Glimbar.Platform.Interop;

internal sealed record RecentFile
{
	public string Path { get; set; }

	public string Name { get; set; }

	public DateTime When { get; set; }

	public RecentFile(string path, string name, DateTime when)
	{
		this.Path = path;
		this.Name = name;
		this.When = when;
	}

	public void Deconstruct(out string path, out string name, out DateTime when)
	{
		path = Path;
		name = Name;
		when = When;
	}
}
