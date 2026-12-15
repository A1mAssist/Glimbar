namespace Glimbar.Core.Common;

public record struct WallpaperFacts(bool Wanted, bool FileFound, bool OtherWallpaperShowing, bool Seen, bool GameInFront, bool Locked, bool DisplayOff, double SecondsUnseen)
{
	public bool OutOfSight
	{
		get
		{
			if (Seen && !Locked)
			{
				return DisplayOff;
			}
			return true;
		}
	}
}
