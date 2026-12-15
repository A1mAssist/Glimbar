using System;

namespace Glimbar.Core.Clipboard;

public record struct LiveWallpaperRead(int SettleLeft, int Failed)
{
	public const int InitialSettleCount = 2;

	public const int MaxFailedCount = 4;

	public static LiveWallpaperRead CreateInitialState()
	{
		return new LiveWallpaperRead(2, 0);
	}

	public bool Kept => SettleLeft == 0;

	public bool Unreadable
	{
		get
		{
			if (!Kept)
			{
				return Failed >= 4;
			}
			return false;
		}
	}

	public bool ReadAgainSoon
	{
		get
		{
			if (!Kept)
			{
				return !Unreadable;
			}
			return false;
		}
	}

	public LiveWallpaperRead RecordReadResult(bool succeeded)
	{
		if (!succeeded)
		{
			return new LiveWallpaperRead(SettleLeft, Failed + 1);
		}
		return new LiveWallpaperRead(Math.Max(0, SettleLeft - 1), 0);
	}
}
