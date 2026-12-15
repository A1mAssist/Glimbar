using System.Runtime.InteropServices;
using System.Text;

namespace Glimbar.Platform.Interop;

internal static class WindowTitleReader
{
	// Read the caption stored by Windows. GetWindowText can wait on another
	// Glimbar thread's window procedure while it is waiting on this one.
	public static int Read(nint window, StringBuilder buffer) => InternalGetWindowText(window, buffer, buffer.Capacity);

	public static int Read(nint window, char[] buffer) => InternalGetWindowText(window, buffer, buffer.Length);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern int InternalGetWindowText(nint window, StringBuilder buffer, int bufferLength);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern int InternalGetWindowText(nint window, [Out] char[] buffer, int bufferLength);
}
