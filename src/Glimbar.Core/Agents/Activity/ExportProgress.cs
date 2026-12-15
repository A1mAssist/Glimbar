namespace Glimbar.Core.Agents.Activity;

public record struct ExportProgress(string Name, long Bytes, double BytesPerSecond, double Elapsed);
