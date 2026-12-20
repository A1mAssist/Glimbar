using System;
using Glimbar.Windowing;

namespace Glimbar.Shell.Taskbar;

// Windows peeks the window behind a hovered taskbar preview without activating it.
// Raising a real window (rather than drawing another thumbnail) lets minimized apps keep
// their own chrome and live updates; the original minimize and Z-order state are restored
// when the pointer leaves the card.
internal sealed class TaskbarWindowPeek : IDisposable
{
	private const uint GwHwndPrev = 3u;
	private const int SwShowNoActivate = 4;
	private const int SwShowMinNoActive = 7;
	private const uint SwpNoSize = 0x0001u;
	private const uint SwpNoMove = 0x0002u;
	private const uint SwpNoActivate = 0x0010u;
	private const uint SwpNoOwnerZOrder = 0x0200u;
	private const int ExtendedStyle = -20;
	private const long TopmostStyle = 0x8L;
	private static readonly nint HwndTopmost = -1;
	private static readonly nint HwndNotTopmost = -2;

	private nint _handle;
	private nint _originalAbove;
	private bool _wasMinimized;
	private bool _wasTopmost;
	private bool _active;

	public bool IsHoldingMinimized(nint handle) => _active && _wasMinimized && handle == _handle;

	public void SetTarget(nint handle, nint behind)
	{
		if (handle == _handle)
			return;
		Restore();
		if (handle == 0 || behind == 0 || handle == behind
			|| !ShellWin32Interop.IsWindow(handle) || !Win32NativeApi.IsWindowVisible(handle)
			|| !ShellWin32Interop.IsWindow(behind))
			return;
		if (Win32NativeApi.GetWindowThreadProcessId(handle, out uint processId) != 0
			&& processId == (uint)Environment.ProcessId)
			return;

		_handle = handle;
		_wasMinimized = Win32NativeApi.IsIconic(handle);
		_wasTopmost = IsTopmostWindow(handle);
		nint above = Win32NativeApi.GetWindow(handle, GwHwndPrev);
		_originalAbove = above != 0 && IsTopmostWindow(above) == _wasTopmost ? above : 0;
		_active = true;
		if (_wasMinimized)
			Win32NativeApi.ShowWindowAsync(handle, SwShowNoActivate);
		uint flags = SwpNoMove | SwpNoSize | SwpNoActivate | SwpNoOwnerZOrder;
		// Inserting behind a topmost window does not promote the target; promote it
		// explicitly, then slot it directly below the preview.
		Win32NativeApi.SetWindowPos(handle, HwndTopmost, 0, 0, 0, 0, flags);
		Win32NativeApi.SetWindowPos(handle, behind, 0, 0, 0, 0, flags);
	}

	public void Restore()
	{
		if (!_active)
		{
			_handle = 0;
			return;
		}

		nint handle = _handle;
		bool wasMinimized = _wasMinimized;
		bool wasTopmost = _wasTopmost;
		nint originalAbove = _originalAbove;
		Commit();
		if (handle == 0 || !ShellWin32Interop.IsWindow(handle))
			return;
		if (TaskbarActivator.IsAncestorOrSelf(handle, Win32NativeApi.GetForegroundWindow()))
			return;
		if (originalAbove != 0 && !ShellWin32Interop.IsWindow(originalAbove))
			originalAbove = 0;
		uint flags = SwpNoMove | SwpNoSize | SwpNoActivate | SwpNoOwnerZOrder;
		if (wasTopmost)
		{
			Win32NativeApi.SetWindowPos(handle, originalAbove != 0 ? originalAbove : HwndTopmost, 0, 0, 0, 0, flags);
		}
		else
		{
			Win32NativeApi.SetWindowPos(handle, HwndNotTopmost, 0, 0, 0, 0, flags);
			if (originalAbove != 0)
				Win32NativeApi.SetWindowPos(handle, originalAbove, 0, 0, 0, 0, flags);
		}
		if (wasMinimized)
			Win32NativeApi.ShowWindowAsync(handle, SwShowMinNoActive);
	}

	public void Commit()
	{
		nint handle = _handle;
		bool wasTopmost = _wasTopmost;
		_active = false;
		_handle = 0;
		_originalAbove = 0;
		_wasMinimized = false;
		_wasTopmost = false;
		if (!wasTopmost && handle != 0 && ShellWin32Interop.IsWindow(handle))
		{
			uint flags = SwpNoMove | SwpNoSize | SwpNoActivate | SwpNoOwnerZOrder;
			Win32NativeApi.SetWindowPos(handle, HwndNotTopmost, 0, 0, 0, 0, flags);
		}
	}

	private static bool IsTopmostWindow(nint handle) =>
		((long)Win32NativeApi.GetWindowLongPtr(handle, ExtendedStyle) & TopmostStyle) != 0;

	public void Dispose() => Restore();
}
