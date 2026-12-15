namespace Glimbar.Core.Security;

public record struct WindowFacts(bool Visible, bool Cloaked, bool ToolWindow, bool AppWindow, bool HasOwner, bool NoActivate, string Title);
