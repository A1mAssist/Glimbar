using System;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Platform.Windows;

// Raw input is delivered on its own message-only window so a high-polling mouse can never spin
// the render loop. Only moves inside the current island wake regions, coalesced to ~125 Hz,
// are forwarded to the overlay; when the pointer is elsewhere this thread silently drops them.
internal sealed class MouseMoveWake : IDisposable
{
	private const int GwlUserData = -21;
	private const uint WmNcCreate = 0x0081;
	private const uint WmDestroy = 0x0002;
	private const uint WmClose = 0x0010;
	private const uint WmInput = 0x00FF;
	private const uint WmWake = 0x8001;
	private const uint RawInputSink = 0x00000100;
	private const uint RawInputRemove = 0x00000001;
	private const ushort MouseUsagePage = 0x01;
	private const ushort MouseUsage = 0x02;
	private const long WakeIntervalMs = 8;

	private static readonly WindowProc WndProcDelegate = WindowProcImpl;

	private readonly nint _target;
	private readonly string _className = "GlimbarPointerWake_" + Guid.NewGuid().ToString("N");
	private readonly string _threadName = "Glimbar pointer wake";
	private readonly ManualResetEventSlim _ready = new(false);
	private readonly object _gate = new();
	private Thread? _thread;
	private nint _hwnd;
	private GCHandle _self;
	private PixelRect[] _regions = Array.Empty<PixelRect>();
	private long _lastWakeAtMs;
	private bool _disposed;

	private volatile bool _listening;
	public bool IsListening => _listening && Volatile.Read(ref _regions).Length > 0;

	public MouseMoveWake(nint target)
	{
		_target = target;
	}

	public bool Start()
	{
		lock (_gate)
		{
			if (_disposed)
				return false;
			_thread = new Thread(Run)
			{
				IsBackground = true,
				Name = _threadName
			};
			_thread.Start();
		}
		_ready.Wait(2000);
		lock (_gate)
		{
			return _hwnd != 0;
		}
	}

	public void SetRegions(PixelRect[] regions) => Volatile.Write(ref _regions, regions);

	private void Run()
	{
		nint hwnd = 0;
		bool registered = false;
		nint instance = 0;
		try
		{
			instance = Win32NativeApi.GetModuleHandle(null);
			var windowClass = new WindowClassEx
			{
				Size = (uint)Marshal.SizeOf<WindowClassEx>(),
				WindowProc = Marshal.GetFunctionPointerForDelegate(WndProcDelegate),
				Instance = instance,
				ClassName = _className
			};
			Win32NativeApi.RegisterClassEx(ref windowClass);
			_self = GCHandle.Alloc(this);
			hwnd = Win32NativeApi.CreateWindowEx(0u, _className, "", 0u, 0, 0, 0, 0, 0, 0, instance, GCHandle.ToIntPtr(_self));
			if (hwnd == 0)
			{
				PlatformLog.Log($"{_threadName}: window could not be made ({Marshal.GetLastWin32Error()})");
				return;
			}
			lock (_gate)
			{
				if (_disposed)
					return;
				_hwnd = hwnd;
			}
			var device = new RawInputDevice
			{
				UsagePage = MouseUsagePage,
				Usage = MouseUsage,
				Flags = RawInputSink,
				Target = hwnd
			};
			registered = RegisterRawInputDevices(ref device, 1u, (uint)Marshal.SizeOf<RawInputDevice>());
			if (!registered)
				PlatformLog.Log($"{_threadName}: raw mouse input unavailable ({Marshal.GetLastWin32Error()}); pointer polling remains.");
			_listening = registered;
			_ready.Set();
			while (GetMessageW(out NativeMessage message, 0, 0u, 0u) > 0)
			{
				TranslateMessage(ref message);
				DispatchMessageW(ref message);
			}
		}
		catch (Exception exception)
		{
			PlatformLog.Log($"{_threadName}: {exception.Message}");
		}
		finally
		{
			_listening = false;
			if (registered)
			{
				var remove = new RawInputDevice { Flags = RawInputRemove };
				RegisterRawInputDevices(ref remove, 1u, (uint)Marshal.SizeOf<RawInputDevice>());
			}
			if (hwnd != 0)
				Win32NativeApi.DestroyWindow(hwnd);
			if (instance != 0)
				UnregisterClassW(_className, instance);
			if (_self.IsAllocated)
				_self.Free();
			_ready.Set();
			lock (_gate)
			{
				_hwnd = 0;
				_thread = null;
			}
		}
	}

	private void OnRawInput()
	{
		PixelRect[] regions = Volatile.Read(ref _regions);
		if (regions.Length == 0 || !Win32NativeApi.GetCursorPos(out PixelPoint cursor))
			return;
		bool inside = false;
		foreach (PixelRect region in regions)
		{
			if (cursor.X >= region.Left && cursor.X < region.Right && cursor.Y >= region.Top && cursor.Y < region.Bottom)
			{
				inside = true;
				break;
			}
		}
		if (!inside)
			return;
		long now = Environment.TickCount64;
		if (now - _lastWakeAtMs < WakeIntervalMs)
			return;
		_lastWakeAtMs = now;
		Win32NativeApi.PostMessage(_target, WmWake, 0, 0);
	}

	private static nint WindowProcImpl(nint hwnd, uint message, nint wParam, nint lParam)
	{
		if (message == WmNcCreate)
		{
			Win32NativeApi.SetWindowLongPtr(hwnd, GwlUserData, Marshal.ReadIntPtr(lParam));
			return 1;
		}
		nint pointer = Win32NativeApi.GetWindowLongPtr(hwnd, GwlUserData);
		MouseMoveWake? wake = pointer != 0 && GCHandle.FromIntPtr(pointer).Target is MouseMoveWake target ? target : null;
		if (wake is null)
			return Win32NativeApi.DefWindowProc(hwnd, message, wParam, lParam);
		if (message == WmInput)
		{
			wake.OnRawInput();
			return 0;
		}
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
			_thread = null;
		}
		if (hwnd != 0)
			Win32NativeApi.PostMessage(hwnd, WmClose, 0, 0);
		if (thread is not null && thread != Thread.CurrentThread)
			thread.Join(1000);
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct RawInputDevice
	{
		public ushort UsagePage;
		public ushort Usage;
		public uint Flags;
		public nint Target;
	}

	[DllImport("user32.dll", EntryPoint = "RegisterRawInputDevices", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool RegisterRawInputDevices(ref RawInputDevice devices, uint count, uint size);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMessageW")]
	private static extern int GetMessageW(out NativeMessage message, nint hwnd, uint filterMin, uint filterMax);

	[DllImport("user32.dll", EntryPoint = "TranslateMessage")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool TranslateMessage(ref NativeMessage message);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "DispatchMessageW")]
	private static extern nint DispatchMessageW(ref NativeMessage message);

	[DllImport("user32.dll", EntryPoint = "PostQuitMessage")]
	private static extern void PostQuitMessage(int exitCode);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "UnregisterClassW")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool UnregisterClassW(string className, nint instance);
}
