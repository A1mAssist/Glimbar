using System.Runtime.InteropServices;

namespace Glimbar.Windowing;

[ComImport]
[Guid("00000121-0000-0000-C000-000000000046")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDropSource
{
	[PreserveSig]
	int QueryContinueDrag([MarshalAs(UnmanagedType.Bool)] bool escapePressed, uint keyState);

	[PreserveSig]
	int GiveFeedback(uint effect);
}
