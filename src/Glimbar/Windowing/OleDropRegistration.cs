using System;
using Glimbar.App;

namespace Glimbar.Windowing;

/// <summary>Owns a window's OLE registration on the window thread.</summary>
internal sealed class OleDropRegistration : IDisposable
{
	private readonly nint _windowHandle;
	private bool _oleInitialized;

	public bool IsRegistered { get; private set; }

	public OleDropRegistration(nint windowHandle, IDropTarget target)
	{
		_windowHandle = windowHandle;
		int result = Win32NativeApi.OleInitialize(0);
		if (result < 0)
		{
			AppLogger.Log($"{target.GetType().Name}: OleInitialize failed (0x{result:X8})");
			return;
		}

		// Both S_OK and S_FALSE add a reference, even if registration then fails.
		_oleInitialized = true;
		result = Win32NativeApi.RegisterDragDrop(windowHandle, target);
		IsRegistered = result == 0;
		if (!IsRegistered)
		{
			AppLogger.Log($"{target.GetType().Name}: RegisterDragDrop failed (0x{result:X8})");
		}
	}

	public void Dispose()
	{
		if (IsRegistered)
		{
			Win32NativeApi.RevokeDragDrop(_windowHandle);
			IsRegistered = false;
		}
		if (_oleInitialized)
		{
			Win32NativeApi.OleUninitialize();
			_oleInitialized = false;
		}
	}
}
