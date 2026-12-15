namespace Glimbar.Core.Agents.Activity;

public record struct PartialFile(string Path, long Bytes, string? Name = null);
