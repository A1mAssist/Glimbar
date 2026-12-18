using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal struct MinMaxInfo
{
	public MinMaxInfo() { }
	public PixelPoint Reserved = default;
	public PixelPoint MaxSize = default;
	public PixelPoint MaxPosition = default;
	public PixelPoint MinTrackSize;
	public PixelPoint MaxTrackSize = default;
}
