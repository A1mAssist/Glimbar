using System;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.App;

namespace Glimbar.Platform.Interop;

internal sealed class RegistryWatch : IDisposable
{
	private const uint CurrentUser = 0x80000001;
	private const uint KeyRead = 0x20019;
	private const uint NotifyName = 0x1;
	private const uint NotifyLastSet = 0x4;
	private const uint NotifyThreadAgnostic = 0x10000000;

	private readonly nint _key;
	private readonly nint _changedEvent;
	private readonly nint _stopEvent;
	private readonly Thread? _watchThread;
	private volatile bool _disposed;

	public event Action? Changed;

	public bool IsOpen() => _key != 0;

	public RegistryWatch(string subKeyPath)
	{
		if (RegOpenKeyExW(CurrentUser, subKeyPath, 0, KeyRead, out _key) != 0)
		{
			_key = 0;
			return;
		}
		_changedEvent = CreateEventW(0, false, false, null);
		_stopEvent = CreateEventW(0, true, false, null);
		_watchThread = new Thread(WatchChanges)
		{
			IsBackground = true,
			Name = "Glimbar registry watch"
		};
		_watchThread.Start();
	}

	private void WatchChanges()
	{
		const uint filter = NotifyName | NotifyLastSet | NotifyThreadAgnostic;
		nint[] handles = [_changedEvent, _stopEvent];
		while (!_disposed && RegNotifyChangeKeyValue(_key, true, filter, _changedEvent, true) == 0)
		{
			uint signaled = WaitForMultipleObjects((uint)handles.Length, handles, false, uint.MaxValue);
			if (_disposed || signaled != 0)
				break;
			try
			{
				Changed?.Invoke();
			}
			catch (Exception exception)
			{
				AppLogger.Log("Registry watch: " + exception);
			}
		}
	}

	public void Dispose()
	{
		if (_disposed)
			return;
		_disposed = true;
		if (_stopEvent != 0)
			SetEvent(_stopEvent);
		_watchThread?.Join(1000);
		if (_key != 0)
			RegCloseKey(_key);
		if (_changedEvent != 0)
			CloseHandle(_changedEvent);
		if (_stopEvent != 0)
			CloseHandle(_stopEvent);
	}

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern int RegOpenKeyExW(uint root, string subKey, uint options, uint access, out nint key);

	[DllImport("advapi32.dll", ExactSpelling = true)]
	private static extern int RegNotifyChangeKeyValue(nint key, [MarshalAs(UnmanagedType.Bool)] bool watchSubtree,
		uint filter, nint changedEvent, [MarshalAs(UnmanagedType.Bool)] bool asynchronous);

	[DllImport("advapi32.dll", ExactSpelling = true)]
	private static extern int RegCloseKey(nint key);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern nint CreateEventW(nint attributes, [MarshalAs(UnmanagedType.Bool)] bool manualReset,
		[MarshalAs(UnmanagedType.Bool)] bool initialState, string? name);

	[DllImport("kernel32.dll", ExactSpelling = true)]
	private static extern int SetEvent(nint handle);

	[DllImport("kernel32.dll", ExactSpelling = true)]
	private static extern int CloseHandle(nint handle);

	[DllImport("kernel32.dll", ExactSpelling = true)]
	private static extern uint WaitForMultipleObjects(uint count, [In] nint[] handles,
		[MarshalAs(UnmanagedType.Bool)] bool waitAll, uint timeoutMs);
}
