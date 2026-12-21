using System;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.Windowing;

namespace Glimbar.Platform.Interop;

/// <summary>A hidden top-level window on its own thread for receiving system broadcasts.</summary>
internal sealed class MessageWindow : IDisposable
{
	private const int GwlUserData = -21;
	private const uint WmNcCreate = 0x0081;
	private const uint WmClose = 0x0010;
	private const uint WmDestroy = 0x0002;
	private const uint WmNcDestroy = 0x0082;

	private static readonly WindowProc WndProcDelegate = WindowProcImpl;

	private readonly string _className = "GlimbarNotify_" + Guid.NewGuid().ToString("N");
	private readonly string _threadName;
	private readonly Action<uint, nint, nint> _onMessage;
	private readonly Action<nint>? _onCreated;
	private readonly Action<nint>? _onClosed;
	private readonly ManualResetEventSlim _ready = new(false);
	private readonly object _gate = new();
	private Thread? _thread;
	private nint _hwnd;
	private GCHandle _self;
	private bool _disposed;

	public MessageWindow(string threadName, Action<uint, nint, nint> onMessage,
		Action<nint>? onCreated = null, Action<nint>? onClosed = null)
	{
		_threadName = threadName;
		_onMessage = onMessage;
		_onCreated = onCreated;
		_onClosed = onClosed;
	}

	public nint Start()
	{
		lock (_gate)
		{
			if (_disposed)
				return 0;
			if (_thread is null)
			{
				_thread = new Thread(Run)
				{
					IsBackground = true,
					Name = _threadName,
				};
				_thread.Start();
			}
		}
		_ready.Wait(3000);
		lock (_gate)
		{
			return _hwnd;
		}
	}

	public nint Handle
	{
		get
		{
			lock (_gate)
			{
				return _hwnd;
			}
		}
	}

	private void Run()
	{
		nint hwnd = 0;
		bool classRegistered = false;
		try
		{
			nint instance = Win32NativeApi.GetModuleHandle(null);
			var windowClass = new WindowClassEx
			{
				Size = (uint)Marshal.SizeOf<WindowClassEx>(),
				WindowProc = Marshal.GetFunctionPointerForDelegate(WndProcDelegate),
				Instance = instance,
				ClassName = _className,
			};
			classRegistered = Win32NativeApi.RegisterClassEx(ref windowClass) != 0;
			_self = GCHandle.Alloc(this);
			hwnd = Win32NativeApi.CreateWindowEx(0u, _className, "", 0u, 0, 0, 0, 0, 0, 0, instance,
				GCHandle.ToIntPtr(_self));
			if (hwnd == 0)
			{
				PlatformLog.Log($"{_threadName}: the message window could not be made ({Marshal.GetLastWin32Error()})");
				return;
			}
			lock (_gate)
			{
				if (_disposed)
				{
					Win32NativeApi.DestroyWindow(hwnd);
					return;
				}
				_hwnd = hwnd;
			}
			try
			{
				_onCreated?.Invoke(hwnd);
			}
			catch (Exception exception)
			{
				PlatformLog.Log($"{_threadName}: setup failed: {exception.Message}");
			}
			_ready.Set();
			while (GetMessageW(out NativeMessage message, 0, 0u, 0u) > 0)
			{
				TranslateMessage(ref message);
				DispatchMessageW(ref message);
			}
		}
		catch (Exception exception)
		{
			PlatformLog.Log($"{_threadName}: message loop failed: {exception.Message}");
		}
		finally
		{
			_ready.Set();
			lock (_gate)
			{
				_hwnd = 0;
			}
			if (hwnd != 0)
			{
				try
				{
					_onClosed?.Invoke(hwnd);
				}
				catch (Exception exception)
				{
					PlatformLog.Log($"{_threadName}: teardown failed: {exception.Message}");
				}
			}
			if (classRegistered)
				UnregisterClassW(_className, Win32NativeApi.GetModuleHandle(null));
			if (_self.IsAllocated)
				_self.Free();
			_ready.Dispose();
		}
	}

	private static nint WindowProcImpl(nint hwnd, uint message, nint wParam, nint lParam)
	{
		if (message == WmNcCreate)
		{
			nint createParam = Marshal.ReadIntPtr(lParam);
			Win32NativeApi.SetWindowLongPtr(hwnd, GwlUserData, createParam);
			return 1;
		}
		nint pointer = Win32NativeApi.GetWindowLongPtr(hwnd, GwlUserData);
		MessageWindow? window = pointer != 0 && GCHandle.FromIntPtr(pointer).Target is MessageWindow target
			? target
			: null;
		if (window is null)
			return Win32NativeApi.DefWindowProc(hwnd, message, wParam, lParam);
		if (message == WmClose)
		{
			Win32NativeApi.DestroyWindow(hwnd);
			return 0;
		}
		if (message == WmDestroy)
		{
			PostQuitMessage(0);
			return 0;
		}
		if (message == WmNcDestroy)
		{
			Win32NativeApi.SetWindowLongPtr(hwnd, GwlUserData, 0);
			return 0;
		}
		try
		{
			window._onMessage(message, wParam, lParam);
		}
		catch (Exception exception)
		{
			PlatformLog.Log($"{window._threadName}: message 0x{message:X} failed: {exception.Message}");
		}
		return Win32NativeApi.DefWindowProc(hwnd, message, wParam, lParam);
	}

	public void Dispose()
	{
		nint hwnd;
		Thread? thread;
		lock (_gate)
		{
			if (_disposed)
				return;
			_disposed = true;
			hwnd = _hwnd;
			thread = _thread;
		}
		if (hwnd != 0)
			Win32NativeApi.PostMessage(hwnd, WmClose, 0, 0);
		if (thread is not null && thread != Thread.CurrentThread)
			thread.Join(1000);
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMessageW")]
	private static extern int GetMessageW(out NativeMessage message, nint hwnd, uint filterMin, uint filterMax);

	[DllImport("user32.dll", EntryPoint = "TranslateMessage")]
	private static extern bool TranslateMessage(ref NativeMessage message);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "DispatchMessageW")]
	private static extern nint DispatchMessageW(ref NativeMessage message);

	[DllImport("user32.dll", EntryPoint = "PostQuitMessage")]
	private static extern void PostQuitMessage(int exitCode);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "UnregisterClassW")]
	private static extern bool UnregisterClassW(string className, nint instance);
}
