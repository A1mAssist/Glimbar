using Glimbar.Core.Wallpaper;

namespace Glimbar.Core.Common;

public static class WallpaperActionPlanner
{
	public const double HiddenGraceSeconds = 60.0;

	public static WallpaperAction ChooseAction(WallpaperFacts facts)
	{
		if (!facts.Wanted || !facts.FileFound || facts.OtherWallpaperShowing)
		{
			return WallpaperAction.Stop;
		}
		if (facts.OutOfSight)
		{
			if (!(facts.SecondsUnseen >= 60.0))
			{
				return WallpaperAction.Pause;
			}
			return WallpaperAction.Free;
		}
		if (facts.GameInFront)
		{
			return WallpaperAction.Pause;
		}
		return WallpaperAction.Play;
	}

	public static WallpaperWhy Explain(WallpaperFacts facts)
	{
		if (facts.Wanted)
		{
			if (facts.FileFound)
			{
				if (!facts.OtherWallpaperShowing)
				{
					if (!facts.GameInFront)
					{
						if (!facts.OutOfSight)
						{
							return WallpaperWhy.Playing;
						}
						return WallpaperWhy.OutOfSight;
					}
					return WallpaperWhy.Game;
				}
				return WallpaperWhy.OtherApp;
			}
			return WallpaperWhy.NoVideo;
		}
		return WallpaperWhy.Off;
	}
}
