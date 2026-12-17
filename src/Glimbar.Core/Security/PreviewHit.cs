namespace Glimbar.Core.Security;

public enum PreviewAction
{
	Card,
	Close,
	Previous,
	PlayPause,
	Next
}

public record struct PreviewHit(int Index, PreviewAction Action)
{
	public bool OnClose => Action == PreviewAction.Close;

	public PreviewHit(int index, bool onClose) : this(index, onClose ? PreviewAction.Close : PreviewAction.Card)
	{
	}
}
