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
	private const uint SwpAsyncWindowPos = 0x4000u;

	private nint _handle;
	private nint _originalAbove;
	private bool _wasMinimized;
	private bool _active;

	public bool IsHoldingMinimized(nint handle) => _active && _wasMinimized && handle == _handle;

	public void SetTarget(nint handle)
	{
		if (handle == _handle)
			return;
		Restore();
		if (handle == 0 || !ShellWin32Interop.IsWindow(handle) || !Win32NativeApi.IsWindowVisible(handle))
			return;
		if (Win32NativeApi.GetWindowThreadProcessId(handle, out uint processId) != 0
			&& processId == (uint)Environment.ProcessId)
			return;

		_handle = handle;
		_wasMinimized = Win32NativeApi.IsIconic(handle);
		_originalAbove = Win32NativeApi.GetWindow(handle, GwHwndPrev);
		_active = true;
		if (_wasMinimized)
			Win32NativeApi.ShowWindowAsync(handle, SwShowNoActivate);
		Win32NativeApi.SetWindowPos(handle, 0, 0, 0, 0, 0,
			SwpNoMove | SwpNoSize | SwpNoActivate | SwpNoOwnerZOrder | SwpAsyncWindowPos);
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
		nint originalAbove = _originalAbove;
		Commit();
		if (handle == 0 || !ShellWin32Interop.IsWindow(handle))
			return;
		if (TaskbarActivator.IsAncestorOrSelf(handle, Win32NativeApi.GetForegroundWindow()))
			return;
		if (originalAbove != 0 && !ShellWin32Interop.IsWindow(originalAbove))
			originalAbove = 0;
		Win32NativeApi.SetWindowPos(handle, originalAbove, 0, 0, 0, 0,
			SwpNoMove | SwpNoSize | SwpNoActivate | SwpNoOwnerZOrder | SwpAsyncWindowPos);
		if (wasMinimized)
			Win32NativeApi.ShowWindowAsync(handle, SwShowMinNoActive);
	}

	public void Commit()
	{
		_active = false;
		_handle = 0;
		_originalAbove = 0;
		_wasMinimized = false;
	}

	public void Dispose() => Restore();
}
