namespace Glimbar.Core.Clipboard;

public record struct RecordingActivity(bool Active, double SinceSeconds)
{
	public static readonly RecordingActivity Empty = new RecordingActivity(false, 0.0);
}
