using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Platform.Graphics;

internal sealed class GlimbarDrawerWindow : IDisposable
{
	private const string WindowClassName = "GlimbarDrawer";

	private const int ClassAlreadyExists = 1410;

	private readonly nint _moduleHandle;

	private static readonly nint _arrowCursor = Win32NativeApi.LoadCursor((nint)0, (nint)32512);

	private static readonly WindowProc _windowProcedure = RouteWindowMessage;

	private static readonly Dictionary<nint, GlimbarDrawerWindow> _windowsByHandle = new Dictionary<nint, GlimbarDrawerWindow>();

	private static GlimbarDrawerWindow? _windowBeingCreated;

	private static bool _classRegistered;

	public nint Handle { get; private set; }

	public int Width { get; private set; }

	public int Height { get; private set; }

	public uint Dpi { get; private set; } = 96u;

	public bool IsVisible { get; private set; }

	public PixelPoint MousePosition { get; private set; }

	public event Action? PaintRequested;

	public event Action<int, int>? Resized;

	public event Action? Moved;

	private const uint MouseActivateNoActivate = 3u;

	public event Action<PixelPoint, uint>? MouseMoved;

	public event Action<PixelPoint, bool>? LeftButtonChanged;

	public event Action<PixelPoint, int>? MouseWheel;

	public event Action<PixelPoint>? LeftButtonDoubleClicked;

	public event Action? MouseLeft;

	public event Action<int>? KeyDown;

	public event Action<char>? CharacterEntered;

	public event Action? CloseRequested;

	public Func<PixelPoint, nint>? ResolveCursor;

	private bool _noActivate;

	private bool _clickThrough;
	private nint _underlayWindow;

	public PixelPoint MinimumTrackSize = new PixelPoint
	{
		X = 200,
		Y = 120
	};

	private bool _trackingMouseLeave;

	public GlimbarDrawerWindow()
	{
		_moduleHandle = Win32NativeApi.GetModuleHandle(null);
	}

	private static nint RouteWindowMessage(nint hwnd, uint message, nint wParam, nint lParam)
	{
		if (!_windowsByHandle.TryGetValue(hwnd, out GlimbarDrawerWindow? window))
		{
			if (_windowBeingCreated == null)
			{
				return Win32NativeApi.DefWindowProc(hwnd, message, wParam, lParam);
			}
			window = _windowBeingCreated;
			_windowsByHandle[hwnd] = window;
		}
		return window.DispatchWindowMessage(hwnd, message, wParam, lParam);
	}

	public bool IsNoActivateEnabled()
	{
		return _noActivate;
	}

	public void SetNoActivate(bool noActivate)
	{
		if (_noActivate != noActivate)
		{
			_noActivate = noActivate;
			if (Handle != 0)
			{
				long extendedStyle = Win32NativeApi.GetWindowLongPtr(Handle, -20);
				extendedStyle = (noActivate ? (extendedStyle | 0x8000000) : (extendedStyle & -134217729));
				Win32NativeApi.SetWindowLongPtr(Handle, -20, (nint)extendedStyle);
			}
		}
	}

	public void BringToForeground()
	{
		if (Handle != 0)
		{
			Win32NativeApi.SetForegroundWindow(Handle);
			KeepUnderlayBelow();
		}
	}

	public void Create(int x, int y, int width, int height)
	{
		Width = width;
		Height = height;
		if (!_classRegistered)
		{
			WindowClassEx windowClass = new WindowClassEx
			{
				Size = (uint)Marshal.SizeOf<WindowClassEx>(),
				WindowProc = Marshal.GetFunctionPointerForDelegate(_windowProcedure),
				Instance = _moduleHandle,
				ClassName = WindowClassName,
				Style = 8u,
				Cursor = _arrowCursor
			};
			if (Win32NativeApi.RegisterClassEx(ref windowClass) == 0)
			{
				int lastWin32Error = Marshal.GetLastWin32Error();
				if (lastWin32Error != ClassAlreadyExists)
				{
					throw new InvalidOperationException($"RegisterClassEx failed: {lastWin32Error}");
				}
			}
			_classRegistered = true;
		}
		uint extendedStyle = (uint)(0x280088 | (IsNoActivateEnabled() ? 134217728 : 0));
		_windowBeingCreated = this;
		try
		{
			Handle = Win32NativeApi.CreateWindowEx(extendedStyle, WindowClassName, "Glimbar player", 2147745792u, x, y, width, height, 0, 0, _moduleHandle, 0);
		}
		finally
		{
			_windowBeingCreated = null;
		}
		if (Handle == 0)
		{
			throw new InvalidOperationException($"CreateWindowEx failed: {Marshal.GetLastWin32Error()}");
		}
		_windowsByHandle[Handle] = this;
		Win32NativeApi.SetLayeredWindowAttributes(Handle, 0u, byte.MaxValue, 2u);
		int cornerPreference = 1;
		Win32NativeApi.DwmSetWindowAttribute(Handle, 33u, ref cornerPreference, 4);
		Dpi = Win32NativeApi.GetDpiForWindow(Handle);
	}

	public void SetClickThrough(bool clickThrough)
	{
		if (Handle != 0 && _clickThrough != clickThrough)
		{
			_clickThrough = clickThrough;
			nint extendedStyle = Win32NativeApi.GetWindowLongPtr(Handle, -20);
			Win32NativeApi.SetWindowLongPtr(Handle, -20, clickThrough ? (extendedStyle | 0x20) : (extendedStyle & ~(nint)32));
		}
	}

	public void SetBounds(int x, int y, int width, int height)
	{
		Width = width;
		Height = height;
		Win32NativeApi.SetWindowPos(Handle, Win32NativeApi.TopmostWindow, x, y, width, height, 512u);
		KeepUnderlayBelow();
	}

	public void SetVisible(bool visible, bool activate = true)
	{
		IsVisible = visible;
		if (visible)
		{
			CaptureExclusionState.ApplyWindowDisplayAffinity(Handle);
		}
		activate &= !IsNoActivateEnabled();
		Win32NativeApi.ShowWindow(Handle, visible ? (activate ? 5 : 4) : 0);
		if (visible & activate)
		{
			Win32NativeApi.SetForegroundWindow(Handle);
		}
		if (visible)
		{
			KeepUnderlayBelow();
		}
	}

	public void SetUnderlayWindow(nint underlayWindow)
	{
		_underlayWindow = underlayWindow;
		KeepUnderlayBelow();
	}

	private void KeepUnderlayBelow()
	{
		if (_underlayWindow != 0 && Handle != 0)
		{
			Win32NativeApi.SetWindowPos(_underlayWindow, Handle, 0, 0, 0, 0, 0x0001u | 0x0002u | 0x0010u | 0x0200u);
		}
	}

	public void BeginMove()
	{
		Win32NativeApi.ReleaseCapture();
		Win32NativeApi.SendMessage(Handle, 161u, 2, 0);
	}

	public void BeginResize(int hitTestCode)
	{
		Win32NativeApi.ReleaseCapture();
		Win32NativeApi.SendMessage(Handle, 161u, hitTestCode, 0);
	}

	private nint DispatchWindowMessage(nint hwnd, uint message, nint wParam, nint lParam)
	{
		try
		{
			return ProcessWindowMessage(hwnd, message, wParam, lParam);
		}
		catch (Exception exception)
		{
			PlatformLog.Log($"Drawer window message 0x{message:X4}: {exception}");
			if (message == 33 && _noActivate)
			{
				return (nint)MouseActivateNoActivate;
			}
			return Win32NativeApi.DefWindowProc(hwnd, message, wParam, lParam);
		}
	}

	private nint ProcessWindowMessage(nint hwnd, uint message, nint wParam, nint lParam)
	{
		switch (message)
		{
			case 131u:
				if (wParam != 0)
				{
					return 0;
				}
				break;
			case 33u:
				if (IsNoActivateEnabled())
				{
					return (nint)MouseActivateNoActivate;
				}
				break;
			case 36u:
				{
					Glimbar.Windowing.MinMaxInfo minMaxInfo = Marshal.PtrToStructure<Glimbar.Windowing.MinMaxInfo>(lParam);
					minMaxInfo.MinTrackSize = MinimumTrackSize;
					Marshal.StructureToPtr(minMaxInfo, lParam, fDeleteOld: false);
					return 0;
				}
			case 274u:
				if ((wParam & 0xFFF0) == 61488)
				{
					return 0;
				}
				break;
			case 15u:
				PaintRequested?.Invoke();
				Win32NativeApi.ValidateRect(hwnd, (nint)0);
				return 0;
			case 3u:
				Moved?.Invoke();
				return 0;
			case 5u:
				Width = (short)(lParam & 0xFFFF);
				Height = (short)((lParam >> 16) & 0xFFFF);
				if (Width > 0 && Height > 0)
				{
					Resized?.Invoke(Width, Height);
				}
				return 0;
			case 32u:
				{
					nint cursor = ResolveCursor?.Invoke(MousePosition) ?? 0;
					Win32NativeApi.SetCursor((cursor == 0) ? _arrowCursor : cursor);
					return 1;
				}
			case 512u:
				MousePosition = DecodeMousePosition(lParam);
				if (!_trackingMouseLeave)
				{
					_trackingMouseLeave = Win32NativeApi.TrackMouseLeave(hwnd);
				}
				MouseMoved?.Invoke(MousePosition, (uint)wParam);
				return 0;
			case 675u:
				_trackingMouseLeave = false;
				MouseLeft?.Invoke();
				return 0;
			case 515u:
				MousePosition = DecodeMousePosition(lParam);
				LeftButtonDoubleClicked?.Invoke(MousePosition);
				return 0;
			case 513u:
				MousePosition = DecodeMousePosition(lParam);
				LeftButtonChanged?.Invoke(MousePosition, arg2: true);
				return 0;
			case 514u:
				MousePosition = DecodeMousePosition(lParam);
				LeftButtonChanged?.Invoke(MousePosition, arg2: false);
				return 0;
			case 522u:
				{
					PixelPoint wheelPosition = DecodeMousePosition(lParam);
					Win32NativeApi.ScreenToClient(hwnd, ref wheelPosition);
					MouseWheel?.Invoke(wheelPosition, (short)((wParam >> 16) & 0xFFFF));
					return 0;
				}
			case 256u:
			case 260u:
				KeyDown?.Invoke((int)wParam);
				return 0;
			case 258u:
				CharacterEntered?.Invoke((char)wParam);
				return 0;
			case 16u:
				CloseRequested?.Invoke();
				return 0;
			case 736u:
				{
					Dpi = (uint)(wParam & 0xFFFF);
					NativeRect suggestedBounds = Marshal.PtrToStructure<NativeRect>(lParam);
					Win32NativeApi.SetWindowPos(hwnd, 0, suggestedBounds.Left, suggestedBounds.Top, suggestedBounds.Width, suggestedBounds.Height, 20u);
					return 0;
				}
		}
		return Win32NativeApi.DefWindowProc(hwnd, message, wParam, lParam);
	}

	private static PixelPoint DecodeMousePosition(nint lParam)
	{
		return new PixelPoint
		{
			X = (short)(lParam & 0xFFFF),
			Y = (short)((lParam >> 16) & 0xFFFF)
		};
	}

	public void Dispose()
	{
		if (Handle != 0)
		{
			_windowsByHandle.Remove(Handle);
			CaptureExclusionState.UnregisterWindow(Handle);
			Win32NativeApi.DestroyWindow(Handle);
		}
		Handle = (nint)0;
		_underlayWindow = 0;
	}

	public static void RefreshWindowDisplayAffinities()
	{
		foreach ((nint key, GlimbarDrawerWindow window) in _windowsByHandle)
		{
			CaptureExclusionState.ApplyWindowDisplayAffinity(key);
			if (window._underlayWindow != 0 && Win32NativeApi.GetWindowDisplayAffinity(key, out uint affinity))
				Win32NativeApi.SetWindowDisplayAffinity(window._underlayWindow, affinity);
		}
	}
}
