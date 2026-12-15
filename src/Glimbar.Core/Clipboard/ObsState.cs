namespace Glimbar.Core.Clipboard;

public record struct ObsState(bool Connected, bool Recording, bool Streaming, double RecordingSince, double StreamingSince, string Scene)
{
	public static readonly ObsState Empty = new ObsState(false, false, false, 0.0, 0.0, "");

	public bool Active
	{
		get
		{
			if (Connected)
			{
				if (!Recording)
				{
					return Streaming;
				}
				return true;
			}
			return false;
		}
	}
}
