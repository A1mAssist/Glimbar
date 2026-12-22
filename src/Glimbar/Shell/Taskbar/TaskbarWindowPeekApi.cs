using System;
using Glimbar.Windowing;

namespace Glimbar.Shell.Taskbar;

internal interface ITaskbarWindowPeekApi
{
	bool IsWindow(nint handle);
	bool IsWindowVisible(nint handle);
	bool IsMinimized(nint handle);
	bool IsTopmost(nint handle);
	bool IsForegroundOrOwned(nint handle);
	bool TryGetProcessId(nint handle, out uint processId);
	nint GetWindowAbove(nint handle);
	bool SetWindowPos(nint handle, nint insertAfter, uint flags);
	bool ShowWindowAsync(nint handle, int command);
}

internal sealed class Win32TaskbarWindowPeekApi : ITaskbarWindowPeekApi
{
	private const long TopmostStyle = 0x8L;
	private const int ExtendedStyle = -20;

	public bool IsWindow(nint handle) => ShellWin32Interop.IsWindow(handle);

	public bool IsWindowVisible(nint handle) => Win32NativeApi.IsWindowVisible(handle);

	public bool IsMinimized(nint handle) => Win32NativeApi.IsIconic(handle);

	public bool IsTopmost(nint handle) =>
		((long)Win32NativeApi.GetWindowLongPtr(handle, ExtendedStyle) & TopmostStyle) != 0;

	public bool IsForegroundOrOwned(nint handle) =>
		TaskbarActivator.IsAncestorOrSelf(handle, Win32NativeApi.GetForegroundWindow());

	public bool TryGetProcessId(nint handle, out uint processId) =>
		Win32NativeApi.GetWindowThreadProcessId(handle, out processId) != 0;

	public nint GetWindowAbove(nint handle) => Win32NativeApi.GetWindow(handle, TaskbarWindowPeek.GwHwndPrev);

	public bool SetWindowPos(nint handle, nint insertAfter, uint flags) =>
		Win32NativeApi.SetWindowPos(handle, insertAfter, 0, 0, 0, 0, flags);

	public bool ShowWindowAsync(nint handle, int command) => Win32NativeApi.ShowWindowAsync(handle, command);
}
