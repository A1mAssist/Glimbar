using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Glimbar.App;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

// Own this reservation for the HWND's lifetime, not its visibility during fullscreen playback.
internal sealed class MenuBarWorkArea : IDisposable
{
	private static readonly uint TaskbarCreated = Win32NativeApi.RegisterWindowMessage("TaskbarCreated");
	private readonly Window _window;
	private readonly Action _layout;
	private TaskbarAppBar? _bar;
	private (SKRectI Screen, int Height) _request;
	private SKRectI _granted;
	private bool _pending;
	private bool _released;
	private bool _restart;
	private long _lastCheck;
	private int _recoveryCount;

	internal MenuBarWorkArea(Window window, Action layout)
	{
		_window = window;
		_layout = layout;
		window.Closing += (_, _) => Dispose();
	}

	internal SKRectI Reserve(SKRectI screen, int heightPx)
	{
		if (_released) return default;
		if (_request == (screen, heightPx)) return _granted;
		if (_bar == null)
		{
			if (PresentationSource.FromVisual(_window) is not HwndSource source)
				return SKRectI.Create(screen.Left, screen.Top, screen.Width, heightPx);
			_bar = new TaskbarAppBar(source.Handle);
			source.AddHook(OnMessage);
		}
		var monitor = new NativeRect { Left = screen.Left, Top = screen.Top, Right = screen.Right, Bottom = screen.Bottom };
		if (!_bar.TryReserveWorkArea(monitor, heightPx, IslandSide.Top, out var strip))
		{
			_request = default;
			return _granted = default;
		}
		_request = (screen, heightPx);
		return _granted = new SKRectI(strip.Left, strip.Top, strip.Right, strip.Bottom);
	}

	internal static bool NeedsRecovery(SKRectI strip, SKRectI workArea) =>
		!strip.IsEmpty && !workArea.IsEmpty && strip.IntersectsWith(workArea);

	internal void Refresh(long now)
	{
		if (_released || _pending || now - _lastCheck < 2000) return;
		_lastCheck = now;
		if (_request.Screen.IsEmpty)
		{
			_layout();
			return;
		}
		var screen = _request.Screen;
		var monitor = Win32NativeApi.MonitorFromPoint(new PixelPoint { X = screen.MidX, Y = screen.MidY }, 2u);
		var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
		if (monitor == 0 || !Win32NativeApi.GetMonitorInfo(monitor, ref info)) return;
		var work = info.WorkArea;
		if (!NeedsRecovery(_granted, new(work.Left, work.Top, work.Right, work.Bottom))) return;
		if (++_recoveryCount <= 12)
			AppLogger.Log($"Menu bar: Windows lost the reserved strip ({_granted}); registering again (work area {work.Left},{work.Top},{work.Right},{work.Bottom})");
		_bar?.Dispose();
		_request = default;
		_layout();
	}

	private nint OnMessage(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
	{
		bool position = msg == _bar?.CallbackMessageId && wParam == TaskbarAppBar.AppBarPositionChanged;
		bool workArea = msg == 0x001A && wParam == 47;
		bool restarted = msg == TaskbarCreated;
		if (_released || !position && !workArea && !restarted && msg != 0x007E) return 0;
		_restart |= restarted;
		if (_pending) return 0;
		// Explorer may still be waiting for this callback. Negotiate after returning to the dispatcher.
		_pending = true;
		_window.Dispatcher.BeginInvoke(() =>
		{
			_pending = false;
			if (_released) return;
			if (_restart) _bar?.Dispose();
			_restart = false;
			_request = default;
			_layout();
		});
		return 0;
	}

	public void Dispose()
	{
		if (_released) return;
		_released = true;
		(PresentationSource.FromVisual(_window) as HwndSource)?.RemoveHook(OnMessage);
		_bar?.Dispose();
		_bar = null;
		_granted = default;
	}
}
