using Glimbar.Core.Clipboard;

namespace Glimbar.Platform.Graphics;

internal static class DisplayColorFilter
{
	private static volatile GlassBlurLook _blurLook = VolumeBlurMapper.ComputeGlassBlurLook(50, 2.2f);

	private static int _volumePercent = 50;

	public static GlassBlurLook BlurLook => _blurLook;

	public static void SetGlassBlurPercent(int blurPercent)
	{
		blurPercent = VolumeBlurMapper.ClampGlassBlur(blurPercent);
		if (blurPercent != _volumePercent)
		{
			_volumePercent = blurPercent;
			_blurLook = VolumeBlurMapper.ComputeGlassBlurLook(blurPercent, 2.2f);
			WallpaperGlassService.SetGlassBlurPercent(blurPercent);
		}
	}
}
