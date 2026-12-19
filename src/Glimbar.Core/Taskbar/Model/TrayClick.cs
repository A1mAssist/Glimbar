namespace Glimbar.Core.Taskbar.Model;

public record struct TrayClick(uint Message, uint Version, nint Window = 0);
