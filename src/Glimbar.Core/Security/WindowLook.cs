namespace Glimbar.Core.Security;

public record struct WindowLook(nint Handle, bool Own, bool Visible, bool Minimized, bool Cloaked, bool Tool, bool NeverActive, bool Titled);
