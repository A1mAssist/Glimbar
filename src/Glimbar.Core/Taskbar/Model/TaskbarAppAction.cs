namespace Glimbar.Core.Taskbar.Model;

public record struct TaskbarAppAction(TaskbarAppActionKind Kind, nint Window);
