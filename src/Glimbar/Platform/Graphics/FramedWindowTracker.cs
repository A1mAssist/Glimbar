using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Glimbar.Core.Deck.Protocol;
using Glimbar.Platform.Interop;

namespace Glimbar.Platform.Graphics;

internal static class FramedWindowTracker
{
	public sealed record FramedWindow
	{
		public long Style { get; set; }

		public NativeRect Rect { get; set; }

		public bool Maximized { get; set; }

		public FramedWindow(long style, NativeRect rect, bool maximized)
		{
			this.Style = style;
			this.Rect = rect;
			this.Maximized = maximized;
		}

		public void Deconstruct(out long style, out NativeRect rect, out bool maximized)
		{
			style = Style;
			rect = Rect;
			maximized = Maximized;
		}
	}

	public struct NativeRect(int left, int top, int right, int bottom) : IEquatable<NativeRect>
	{
		public int Left { get; set; } = left;

		public int Top { get; set; } = top;

		public int Right { get; set; } = right;

		public int Bottom { get; set; } = bottom;

		public override readonly string ToString()
		{
			StringBuilder builder = new StringBuilder();
			builder.Append("RECT");
			builder.Append(" { ");
			if (AppendCoordinates(builder))
			{
				builder.Append(' ');
			}
			builder.Append('}');
			return builder.ToString();
		}

		private readonly bool AppendCoordinates(StringBuilder builder)
		{
			builder.Append("Left = ");
			builder.Append(Left.ToString());
			builder.Append(", Top = ");
			builder.Append(Top.ToString());
			builder.Append(", Right = ");
			builder.Append(Right.ToString());
			builder.Append(", Bottom = ");
			builder.Append(Bottom.ToString());
			return true;
		}

		public static bool operator !=(NativeRect left, NativeRect right)
		{
			return !(left == right);
		}

		public static bool operator ==(NativeRect left, NativeRect right)
		{
			return left.Equals(right);
		}

		public override readonly int GetHashCode()
		{
			return ((EqualityComparer<int>.Default.GetHashCode(Left) * -1521134295 + EqualityComparer<int>.Default.GetHashCode(Top)) * -1521134295 + EqualityComparer<int>.Default.GetHashCode(Right)) * -1521134295 + EqualityComparer<int>.Default.GetHashCode(Bottom);
		}

		public override readonly bool Equals(object? obj)
		{
			if (obj is NativeRect)
			{
				return Equals((NativeRect)obj);
			}
			return false;
		}

		public readonly bool Equals(NativeRect other)
		{
			if (EqualityComparer<int>.Default.Equals(Left, other.Left) && EqualityComparer<int>.Default.Equals(Top, other.Top) && EqualityComparer<int>.Default.Equals(Right, other.Right))
			{
				return EqualityComparer<int>.Default.Equals(Bottom, other.Bottom);
			}
			return false;
		}

		public readonly void Deconstruct(out int left, out int top, out int right, out int bottom)
		{
			left = Left;
			top = Top;
			right = Right;
			bottom = Bottom;
		}
	}

	private struct NativePoint
	{
		public int X;

		public int Y;
	}

	private struct MonitorInfo
	{
		public int Size;

		public NativeRect Bounds;

		public NativeRect WorkArea;

		public uint Flags;
	}

	private const int WindowChangeTimeoutMs = 700;

	private const int WindowChangePollIntervalMs = 50;

	private const int WindowStyleIndex = -16;

	private const int RestoreWindow = 9;

	private const int MaximizeWindow = 3;

	private const long CaptionStyle = 12582912L;

	private const long ThickFrameStyle = 262144L;

	private const uint NoZOrder = 4u;

	private const uint FrameChanged = 32u;

	private const uint ShowWindowFlag = 64u;

	private const uint MonitorDefaultToNearest = 2u;

	private const ushort EscapeKey = 27;

	private static readonly HashSet<string> _ignoredWindowClasses = new HashSet<string>(StringComparer.Ordinal)
	{
		"Progman",
		"WorkerW",
		"Shell_TrayWnd",
		"Shell_SecondaryTrayWnd"
	};

	private static readonly object _gate = new object();

	private static readonly Dictionary<nint, FramedWindow> _framedWindows = new Dictionary<nint, FramedWindow>();

	public static string GetForegroundProcessName()
	{
		nint hwnd = GetForegroundWindow();
		if (hwnd == 0)
		{
			return "";
		}
		GetWindowThreadProcessId(hwnd, out uint processId);
		try
		{
			using Process process = Process.GetProcessById((int)processId);
			return process.ProcessName;
		}
		catch (ArgumentException)
		{
			return "";
		}
	}

	public static void ToggleForegroundFullscreen()
	{
		SystemActionService.ThrowIfForegroundWindowRequiresElevation();
		nint hwnd = GetForegroundWindow();
		if (!IsTrackableWindow(hwnd))
		{
			return;
		}
		lock (_gate)
		{
			if (_framedWindows.Remove(hwnd, out FramedWindow? originalFrame))
			{
				RestoreFrame(hwnd, originalFrame);
				return;
			}
			foreach (ushort[] chord in DeckActionAppKeys.GetLaunchKeys(GetForegroundProcessName()))
			{
				GetWindowRect(hwnd, out var beforeChord);
				KeyboardInputSender.TrySendChord(chord);
				if (WaitForWindowChange(hwnd, beforeChord))
				{
					return;
				}
			}
			if (IsWindowInsideMonitor(hwnd))
			{
				KeyboardInputSender.TrySendChord(27);
			}
			else
			{
				ApplyFrame(hwnd);
			}
		}
	}

	private static bool IsTrackableWindow(nint hwnd)
	{
		if (hwnd == 0)
		{
			return false;
		}
		GetWindowThreadProcessId(hwnd, out uint processId);
		if (processId == Environment.ProcessId)
		{
			return false;
		}
		char[] className = new char[64];
		int length = GetClassName(hwnd, className, className.Length);
		return !_ignoredWindowClasses.Contains(new string(className, 0, Math.Max(length, 0)));
	}

	private static bool WaitForWindowChange(nint hwnd, NativeRect originalBounds)
	{
		for (int elapsedMs = 0; elapsedMs < WindowChangeTimeoutMs; elapsedMs += WindowChangePollIntervalMs)
		{
			Thread.Sleep(WindowChangePollIntervalMs);
			if (GetForegroundWindow() != hwnd || !GetWindowRect(hwnd, out var currentBounds) || !currentBounds.Equals(originalBounds))
			{
				return true;
			}
		}
		return false;
	}

	private static bool IsWindowInsideMonitor(nint hwnd)
	{
		if (IsZoomed(hwnd) || !GetWindowRect(hwnd, out var windowBounds) || !TryGetMonitorBounds(hwnd, out NativeRect monitorBounds))
		{
			return false;
		}
		if (windowBounds.Left <= monitorBounds.Left && windowBounds.Top <= monitorBounds.Top && windowBounds.Right >= monitorBounds.Right)
		{
			return windowBounds.Bottom >= monitorBounds.Bottom;
		}
		return false;
	}

	private static bool TryGetMonitorBounds(nint windowHandle, out NativeRect monitorBounds)
	{
		monitorBounds = default;
		MonitorInfo info = new MonitorInfo
		{
			Size = Marshal.SizeOf<MonitorInfo>()
		};
		if (!GetMonitorInfo(MonitorFromWindow(windowHandle, 2u), ref info))
		{
			return false;
		}
		monitorBounds = info.Bounds;
		return true;
	}

	private static void ApplyFrame(nint hwnd)
	{
		if (TryGetMonitorBounds(hwnd, out NativeRect monitorBounds) && GetWindowRect(hwnd, out var restoreBounds))
		{
			bool wasMaximized = IsZoomed(hwnd);
			if (wasMaximized)
			{
				ShowWindow(hwnd, 9);
				GetWindowRect(hwnd, out restoreBounds);
			}
			long originalStyle = GetWindowLongPtrW(hwnd, -16);
			_framedWindows[hwnd] = new FramedWindow(originalStyle, restoreBounds, wasMaximized);
			SetWindowLongPtrW(hwnd, -16, originalStyle & -12845057);
			SetWindowPos(hwnd, 0, monitorBounds.Left, monitorBounds.Top, monitorBounds.Right - monitorBounds.Left, monitorBounds.Bottom - monitorBounds.Top, 100u);
			ExpandClientAreaToMonitor(hwnd, monitorBounds);
		}
	}

	private static void ExpandClientAreaToMonitor(nint hwnd, NativeRect monitorBounds)
	{
		if (!GetClientRect(hwnd, out var clientBounds))
		{
			return;
		}
		NativePoint clientOrigin = default;
		if (ClientToScreen(hwnd, ref clientOrigin))
		{
			int inset = Math.Max(
				Math.Max(clientOrigin.X - monitorBounds.Left, clientOrigin.Y - monitorBounds.Top),
				Math.Max(monitorBounds.Right - (clientOrigin.X + clientBounds.Right),
					monitorBounds.Bottom - (clientOrigin.Y + clientBounds.Bottom)));
			if (inset > 0)
			{
				SetWindowPos(hwnd, 0, monitorBounds.Left - inset, monitorBounds.Top - inset, monitorBounds.Right - monitorBounds.Left + inset * 2, monitorBounds.Bottom - monitorBounds.Top + inset * 2, 100u);
			}
		}
	}

	private static void RestoreFrame(nint hwnd, FramedWindow window)
	{
		SetWindowLongPtrW(hwnd, -16, window.Style);
		NativeRect restoreBounds = window.Rect;
		SetWindowPos(hwnd, 0, restoreBounds.Left, restoreBounds.Top, restoreBounds.Right - restoreBounds.Left, restoreBounds.Bottom - restoreBounds.Top, 100u);
		if (window.Maximized)
		{
			ShowWindow(hwnd, 3);
		}
	}

	[DllImport("user32.dll", EntryPoint = "GetForegroundWindow")]
	private static extern nint GetForegroundWindow();

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassName")]
	private static extern int GetClassName(nint hwnd, [Out] char[] buffer, int bufferLength);

	[DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")]
	private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

	[DllImport("user32.dll", EntryPoint = "GetWindowRect")]
	private static extern bool GetWindowRect(nint windowHandle, out NativeRect windowBounds);

	[DllImport("user32.dll", EntryPoint = "GetClientRect")]
	private static extern bool GetClientRect(nint hwnd, out NativeRect rect);

	[DllImport("user32.dll", EntryPoint = "ClientToScreen")]
	private static extern bool ClientToScreen(nint hwnd, ref NativePoint point);

	[DllImport("user32.dll", EntryPoint = "IsZoomed")]
	private static extern bool IsZoomed(nint hwnd);

	[DllImport("user32.dll", EntryPoint = "ShowWindow")]
	private static extern bool ShowWindow(nint hwnd, int command);

	[DllImport("user32.dll", EntryPoint = "MonitorFromWindow")]
	private static extern nint MonitorFromWindow(nint windowHandle, uint flags);

	[DllImport("user32.dll", EntryPoint = "GetMonitorInfo")]
	private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo monitorInfo);

	[DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
	private static extern long GetWindowLongPtrW(nint hwnd, int index);

	[DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
	private static extern long SetWindowLongPtrW(nint hwnd, int index, long value);

	[DllImport("user32.dll", EntryPoint = "SetWindowPos")]
	private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);
}
