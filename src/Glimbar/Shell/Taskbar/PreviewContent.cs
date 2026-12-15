using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

public sealed record PreviewContent
{
	public string Title { get; set; }

	public SKImage? Icon { get; set; }

	public SKImage? LargeIcon { get; set; }

	public bool Active { get; set; }

	public SKImage? Picture { get; set; }

	public PreviewContent(string title, SKImage? icon, SKImage? largeIcon, bool active, SKImage? picture = null)
	{
		this.Title = title;
		this.Icon = icon;
		this.LargeIcon = largeIcon;
		this.Active = active;
		this.Picture = picture;
	}

	public void Deconstruct(
		out string title,
		out SKImage? icon,
		out SKImage? largeIcon,
		out bool active,
		out SKImage? picture)
	{
		title = Title;
		icon = Icon;
		largeIcon = LargeIcon;
		active = Active;
		picture = Picture;
	}
}
