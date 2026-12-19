using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Glimbar.App;

namespace Glimbar.Shell.Taskbar;

// Windows asks every SHELLHOOK-registered window for the button rectangle, and later
// answers replace earlier ones. Always re-register last so Explorer's hidden taskbar
// cannot overwrite Glimbar's button position.
internal sealed class TaskbarMinimizeAnimationHook : IDisposable
{
	private const int ShellGetMinRect = 5;
	private const int WsPopup = unchecked((int)0x80000000);
	private const int WsExToolWindow = 0x00000080;
	private static readonly int ShellHookMessage = (int)RegisterWindowMessage("SHELLHOOK");

	private readonly BarPlacementCalculator _placements;
	private readonly HwndSource _window;
	private bool _registered;
	private bool _reRegisterQueued;
	private bool _disposed;
	private int _answersLogged;

	internal TaskbarMinimizeAnimationHook(BarPlacementCalculator placements)
	{
		_placements = placements;
		_window = new HwndSource(new HwndSourceParameters("Glimbar window button position")
		{
			WindowStyle = WsPopup,
			ExtendedWindowStyle = WsExToolWindow,
			PositionX = 0,
			PositionY = 0,
			Width = 0,
			Height = 0
		});
		_window.AddHook(WndProc);
		AnswerLast();
	}

	internal void AnswerLast()
	{
		if (_disposed || _window.Handle == 0)
		{
			return;
		}
		if (_registered)
		{
			DeregisterShellHookWindow(_window.Handle);
		}
		_registered = RegisterShellHookWindow(_window.Handle);
		if (!_registered)
		{
			AppLogger.Log($"Taskbar: Windows refused Glimbar's window-animation hook (error {Marshal.GetLastWin32Error()})");
		}
	}

	private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
	{
		if (_disposed || msg != ShellHookMessage || (long)wParam != ShellGetMinRect || lParam == 0)
		{
			return 0;
		}
		nint targetWindow = Marshal.ReadIntPtr(lParam);
		if (_placements.FindPlaceForWindow(targetWindow) is not { Width: > 0, Height: > 0 } bounds
			|| bounds.Left < short.MinValue || bounds.Top < short.MinValue
			|| bounds.Right > short.MaxValue || bounds.Bottom > short.MaxValue)
		{
			return 0;
		}

		int rectOffset = IntPtr.Size;
		if (_answersLogged < 3)
		{
			_answersLogged++;
			short oldLeft = Marshal.ReadInt16(lParam, rectOffset);
			short oldTop = Marshal.ReadInt16(lParam, rectOffset + 2);
			short oldRight = Marshal.ReadInt16(lParam, rectOffset + 4);
			short oldBottom = Marshal.ReadInt16(lParam, rectOffset + 6);
			AppLogger.Log($"Taskbar: window 0x{targetWindow:X} animates to {bounds.Left},{bounds.Top},{bounds.Right},{bounds.Bottom} (Windows had {oldLeft},{oldTop},{oldRight},{oldBottom})");
		}
		Marshal.WriteInt16(lParam, rectOffset, (short)bounds.Left);
		Marshal.WriteInt16(lParam, rectOffset + 2, (short)bounds.Top);
		Marshal.WriteInt16(lParam, rectOffset + 4, (short)bounds.Right);
		Marshal.WriteInt16(lParam, rectOffset + 6, (short)bounds.Bottom);
		handled = true;
		QueueReRegister();
		return 1;
	}

	private void QueueReRegister()
	{
		if (_reRegisterQueued)
		{
			return;
		}
		_reRegisterQueued = true;
		_window.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
		{
			_reRegisterQueued = false;
			AnswerLast();
		}));
	}

	public void Dispose()
	{
		if (_disposed)
		{
			return;
		}
		_disposed = true;
		if (_registered)
		{
			DeregisterShellHookWindow(_window.Handle);
			_registered = false;
		}
		_window.RemoveHook(WndProc);
		_window.Dispose();
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegisterWindowMessageW")]
	private static extern uint RegisterWindowMessage(string message);

	[DllImport("user32.dll")]
	private static extern bool RegisterShellHookWindow(nint hwnd);

	[DllImport("user32.dll")]
	private static extern bool DeregisterShellHookWindow(nint hwnd);
}
