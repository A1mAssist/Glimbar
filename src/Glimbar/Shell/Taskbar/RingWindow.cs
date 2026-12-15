namespace Glimbar.Shell.Taskbar;

internal sealed record RingWindow
{
	public nint Handle { get; set; }

	public string Title { get; set; }

	public string? Program { get; set; }

	public float Width { get; set; }

	public float Height { get; set; }

	public RingWindow(nint handle, string title, string? program, float width, float height)
	{
		this.Handle = handle;
		this.Title = title;
		this.Program = program;
		this.Width = width;
		this.Height = height;
	}

	public void Deconstruct(out nint handle, out string title, out string? program, out float width, out float height)
	{
		handle = Handle;
		title = Title;
		program = Program;
		width = Width;
		height = Height;
	}
}
