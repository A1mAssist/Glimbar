namespace Glimbar.Core.Clipboard;

// Index addresses the original snapshot. More counts every child for a header
// and only hidden siblings for a collapsed stack.
public record struct NoticeRow(int Index, int More, int Position, string Key, bool Header);
