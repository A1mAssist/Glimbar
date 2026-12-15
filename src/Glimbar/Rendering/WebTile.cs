using SkiaSharp;

namespace Glimbar.Rendering;

public sealed record WebTile
{
	public WebSite Site { get; set; }

	public SKImage? Icon { get; set; }

	public bool Pinned { get; set; }

	public WebTile(WebSite site, SKImage? icon, bool pinned)
	{
		this.Site = site;
		this.Icon = icon;
		this.Pinned = pinned;
	}

	public bool Removable => Site.Key != BrowserChromeController.AddSite.Key;

	public void Deconstruct(out WebSite site, out SKImage? icon, out bool pinned)
	{
		site = Site;
		icon = Icon;
		pinned = Pinned;
	}
}
