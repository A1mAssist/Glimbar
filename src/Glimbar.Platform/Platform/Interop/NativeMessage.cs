using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal struct NativeMessage
{
	public nint Window;

	public uint Message;

	public nint WParam;

	public nint LParam;

	public uint Time;

	public PixelPoint Position;
}
