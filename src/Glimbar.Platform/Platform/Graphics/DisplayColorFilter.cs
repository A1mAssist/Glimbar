using Glimbar.Core.Clipboard;

namespace Glimbar.Platform.Graphics;

internal static class DisplayColorFilter
{
	private static volatile GlassBlurLook _blurLook = VolumeBlurMapper.ComputeGlassBlurLook(VolumeBlurMapper.NeutralGlassBlur, 2.2f);

	private static volatile int _glassBlurPercent = VolumeBlurMapper.NeutralGlassBlur;

	public static GlassBlurLook BlurLook => _blurLook;

	public static int GlassBlurPercent => _glassBlurPercent;

	public static void SetGlassBlurPercent(int blurPercent)
	{
		blurPercent = VolumeBlurMapper.ClampGlassBlur(blurPercent);
		if (blurPercent != _glassBlurPercent)
		{
			_glassBlurPercent = blurPercent;
			_blurLook = VolumeBlurMapper.ComputeGlassBlurLook(blurPercent, 2.2f);
			WallpaperGlassService.SetGlassBlurPercent(blurPercent);
		}
	}
}
