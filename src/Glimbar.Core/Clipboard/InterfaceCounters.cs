namespace Glimbar.Core.Clipboard;

public record struct InterfaceCounters(ulong Luid, uint Type, bool IsHardware, bool IsFilter, bool IsUp, ulong Received, ulong Sent);
