namespace Glimbar.Core.Taskbar.Model;

public sealed record TaskWindow
{
	public nint Handle { get; set; }

	public string AppKey { get; set; }

	public string Title { get; set; }

	public bool IsActive { get; set; }

	public bool IsMinimized { get; set; }

	public bool IsFlashing { get; set; }

	public TaskProgress Progress { get; set; }

	public TaskWindow(nint handle, string appKey, string title, bool isActive, bool isMinimized, bool isFlashing, TaskProgress progress = default(TaskProgress))
	{
		this.Handle = handle;
		this.AppKey = appKey;
		this.Title = title;
		this.IsActive = isActive;
		this.IsMinimized = isMinimized;
		this.IsFlashing = isFlashing;
		this.Progress = progress;

	}

	public void Deconstruct(
		out nint handle,
		out string appKey,
		out string title,
		out bool isActive,
		out bool isMinimized,
		out bool isFlashing,
		out TaskProgress progress)
	{
		handle = Handle;
		appKey = AppKey;
		title = Title;
		isActive = IsActive;
		isMinimized = IsMinimized;
		isFlashing = IsFlashing;
		progress = Progress;
	}
}
