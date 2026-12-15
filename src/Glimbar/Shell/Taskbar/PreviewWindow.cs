namespace Glimbar.Shell.Taskbar;

internal sealed record PreviewWindow
{
	public nint Handle { get; set; }

	public string Title { get; set; }

	public bool Active { get; set; }

	public bool Minimized { get; set; }

	public PreviewWindow(nint handle, string title, bool active, bool minimized)
	{
		this.Handle = handle;
		this.Title = title;
		this.Active = active;
		this.Minimized = minimized;
	}

	public void Deconstruct(out nint handle, out string title, out bool active, out bool minimized)
	{
		handle = Handle;
		title = Title;
		active = Active;
		minimized = Minimized;
	}
}
