namespace Glimbar.Core.Media.Lyrics;

public record struct SessionFacts(string Id, PlaybackState State, bool HasTimeline, bool HasNext, bool HasPause)
{
	public bool IsFinished => State is PlaybackState.Closed or PlaybackState.Stopped;

	public int Weight => (HasTimeline ? 4 : 0) + (HasNext ? 2 : 0) + (HasPause ? 1 : 0);
}
