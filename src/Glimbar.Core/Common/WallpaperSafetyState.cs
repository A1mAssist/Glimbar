using System;

namespace Glimbar.Core.Common;

public sealed record WallpaperSafetyState
{
	public DateTimeOffset? PlayingSince { get; set; }

	public bool PlayedBgra { get; set; }

	public bool KeepBgra { get; set; }

	public WallpaperSafetyState()
	{
	}
}
