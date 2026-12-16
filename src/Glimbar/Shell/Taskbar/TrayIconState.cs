using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

public sealed record TrayIconState
{
	public string Id { get; set; }

	// Unlike the callback ID, this key survives an application's window being recreated.
	public string PreferenceKey { get; init; }

	public string Title { get; set; }

	public SKImage? Icon { get; set; }

	public bool Shown { get; set; }

	public int ProcessId { get; set; }

	public TrayIconState(string id, string title, SKImage? icon, bool shown, int processId = 0)
	{
		this.Id = id;
		PreferenceKey = id;
		this.Title = title;
		this.Icon = icon;
		this.Shown = shown;
		this.ProcessId = processId;
	}

	public void Deconstruct(out string id, out string title, out SKImage? icon, out bool shown)
	{
		id = Id;
		title = Title;
		icon = Icon;
		shown = Shown;
	}
}
