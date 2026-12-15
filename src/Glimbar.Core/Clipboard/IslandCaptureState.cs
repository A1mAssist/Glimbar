namespace Glimbar.Core.Clipboard;

public record struct IslandCaptureState(bool Settling, double Since, double? RecordingSince = null, bool RecordingShown = false)
{
	public static IslandCaptureState CreateInitialState()
	{
		return default;
	}
}
