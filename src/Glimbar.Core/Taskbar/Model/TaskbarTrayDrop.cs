namespace Glimbar.Core.Taskbar.Model;

public enum TaskbarTrayDropZone
{
	None,
	Bar,
	Hidden
}

public readonly record struct TaskbarTrayDrop(TaskbarTrayDropZone Zone, string? BeforeKey = null)
{
	public static readonly TaskbarTrayDrop None = new(TaskbarTrayDropZone.None);
}
