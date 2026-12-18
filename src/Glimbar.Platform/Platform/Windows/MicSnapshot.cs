namespace Glimbar.Platform.Windows;

public record struct MicSnapshot(bool InUse, bool Muted, bool Available, string App = "", bool ByApp = false)
{
	public static readonly MicSnapshot Unavailable = new MicSnapshot(false, false, false, "");
}
