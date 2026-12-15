using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed class ContextMenuSession
	{
		public required DispatcherTimer DismissalTimer;

		public required ContextMenu Menu;

		public int PreviousButtonMask;

		public bool WasEscapeDown;

		public nint InitialForegroundWindow;

		internal void OnMenuClosed(object? sender, RoutedEventArgs e)
		{
			StopMonitoring();
		}

		internal void StopMonitoring()
		{
			DismissalTimer.Stop();
			Menu.Closed -= delegate
			{
				StopMonitoring();
			};
		}

		internal void OnDismissalTimerTick(object? _, EventArgs e)
		{
			if (!Menu.IsOpen)
			{
				StopMonitoring();
				return;
			}
			int buttonMask = ReadMouseButtonMask();
			int pressedButtons = buttonMask & ~PreviousButtonMask;
			PreviousButtonMask = buttonMask;
			bool escapeDown = Win32NativeApi.GetAsyncKeyState(27) < 0;
			bool escapePressed = escapeDown && !WasEscapeDown;
			WasEscapeDown = escapeDown;
			nint foregroundWindow = Win32NativeApi.GetForegroundWindow();
			if (InitialForegroundWindow == 0)
			{
				InitialForegroundWindow = foregroundWindow;
			}
			bool foregroundChanged = foregroundWindow != InitialForegroundWindow;
			if ((pressedButtons != 0 && !IsPointerOverContextMenu(Menu)) | escapePressed | foregroundChanged)
			{
				Menu.IsOpen = false;
			}
		}
	}
}
