using Glimbar.Core.Wallpaper;

namespace Glimbar.Core.Common;

public sealed class WallpaperMomentGate
{
	private bool _sawWakeBeforeDecoder;

	private bool _sawWakeFirstFrame;

	public bool ShouldEmit(WallpaperMoment moment)
	{
		switch (moment)
		{
			case WallpaperMoment.WakeBeforeDecoder:
				_sawWakeBeforeDecoder = true;
				if (_sawWakeFirstFrame)
				{
					return false;
				}
				_sawWakeFirstFrame = true;
				return true;
			case WallpaperMoment.WakeFirstFrame:
				if (!_sawWakeBeforeDecoder)
				{
					return false;
				}
				_sawWakeBeforeDecoder = false;
				_sawWakeFirstFrame = false;
				return true;
			case WallpaperMoment.Rest:
				_sawWakeBeforeDecoder = false;
				_sawWakeFirstFrame = false;
				return false;
			default:
				return false;
		}
	}
}
