using System.Collections.Generic;

namespace Glimbar.Core.Taskbar.Model;

public sealed record SettingsPage
{
	public string Name { get; set; }

	public string Link { get; set; }

	public IReadOnlyList<string> Keywords { get; set; }

	public SettingsPage(string name, string link, IReadOnlyList<string> keywords)
	{
		this.Name = name;
		this.Link = link;
		this.Keywords = keywords;

	}

	public void Deconstruct(out string name, out string link, out IReadOnlyList<string> keywords)
	{
		name = Name;
		link = Link;
		keywords = Keywords;
	}
}
