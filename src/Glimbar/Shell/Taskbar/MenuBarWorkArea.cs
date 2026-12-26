using System;
using System.Windows;
using System.Windows.Interop;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

// Own this reservation for the HWND's lifetime, not its visibility during fullscreen playback.
internal sealed class MenuBarWorkArea : IDisposable
{
	private readonly Window _window;
	private readonly Action _layout;
	private TaskbarAppBar? _bar;
	private (SKRectI Screen, int Height) _request;
	private SKRectI _granted;
	private bool _pending;
	private bool _released;

	internal MenuBarWorkArea(Window window, Action layout)
	{
		_window = window;
		_layout = layout;
		window.Closing += (_, _) => Dispose();
	}

	internal SKRectI Reserve(SKRectI screen, int heightPx)
	{
		if (_request == (screen, heightPx)) return _granted;
		if (_bar == null)
		{
			if (_released || PresentationSource.FromVisual(_window) is not HwndSource source)
				return SKRectI.Create(screen.Left, screen.Top, screen.Width, heightPx);
			_bar = new TaskbarAppBar(source.Handle);
			source.AddHook(OnMessage);
		}
		var monitor = new NativeRect { Left = screen.Left, Top = screen.Top, Right = screen.Right, Bottom = screen.Bottom };
		var strip = _bar.ReserveWorkArea(monitor, heightPx, IslandSide.Top);
		_request = (screen, heightPx);
		return _granted = new SKRectI(strip.Left, strip.Top, strip.Right, strip.Bottom);
	}

	private nint OnMessage(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
	{
		if (msg != _bar?.CallbackMessageId || wParam != TaskbarAppBar.AppBarPositionChanged || _pending) return 0;
		// Explorer may still be waiting for this callback. Negotiate after returning to the dispatcher.
		_pending = true;
		_window.Dispatcher.BeginInvoke(() =>
		{
			_pending = false;
			if (_released) return;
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
	}
}
