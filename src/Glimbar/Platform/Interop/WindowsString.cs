using System.Runtime.InteropServices;

namespace Glimbar.Platform.Interop;

internal readonly ref struct WindowsString
{
	public nint Handle { get; }

	public WindowsString(string value)
	{
		Marshal.ThrowExceptionForHR(WindowsCreateString(value, value.Length, out var handle));
		Handle = handle;
	}

	public void Dispose()
	{
		WindowsDeleteString(Handle);
	}

	[DllImport("combase.dll", CharSet = CharSet.Unicode, EntryPoint = "WindowsCreateString")]
	private static extern int WindowsCreateString(string source, int length, out nint hstring);

	[DllImport("combase.dll", EntryPoint = "WindowsDeleteString")]
	private static extern int WindowsDeleteString(nint hstring);
}
