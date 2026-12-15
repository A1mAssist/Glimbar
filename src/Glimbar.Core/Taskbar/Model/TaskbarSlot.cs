namespace Glimbar.Core.Taskbar.Model;

public record struct TaskbarSlot(TaskbarSlotKind Kind, float Width, int Index = -1, string Key = "");
