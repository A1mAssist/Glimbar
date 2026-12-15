using Glimbar.Core.Wallpaper;

namespace Glimbar.Core.Common;

public static class VideoLightResolver
{
	private const int _hdr10TransferCode = 15;

	private const int _hlgTransferCode = 16;

	private const int _wideColourPrimariesCode = 9;

	public static VideoLight ResolveFromFormat(int? transferFunction, int? colourPrimaries)
	{
		return transferFunction switch
		{
			_hdr10TransferCode => VideoLight.Hdr10,
			_hlgTransferCode => VideoLight.Hlg,
			_ => (colourPrimaries == _wideColourPrimariesCode) ? VideoLight.Wide : VideoLight.Screen,
		};
	}
}
