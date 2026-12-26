using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Windowing;

namespace Glimbar.App;

// Keeps slow UIA and window enumeration off the render loop. Callers only read an immutable snapshot.
internal sealed class IslandWindowControlAvoidance : IDisposable
{
	private static readonly string[] _browserProcesses =
		["chrome", "msedge", "brave", "firefox", "opera", "vivaldi", "chromium", "arc"];

	private static readonly string[] _tabCloseNames =
		["Close", "Close tab", "CloseTab", "CloseTabButton", "TabCloseButton", "关闭", "关闭标签", "关闭标签页", "关闭选项卡",
		 "關閉", "關閉標籤", "關閉分頁", "關閉索引標籤"];

	private readonly AutoResetEvent _wake = new(false);
	private readonly ManualResetEvent _stop = new(false);
	private readonly object _lifecycle = new();
	private Thread? _thread;
	private nint _overlay;
	private Action? _wakeLoop;
	private volatile bool _active;
	private volatile bool _disposed;
	private PixelRect[] _snapshot = Array.Empty<PixelRect>();
	private long _revision;
	private PixelRect[] _lastTabs = Array.Empty<PixelRect>();
	private nint _lastTabWindow;

	public PixelRect[] Rects => Volatile.Read(ref _snapshot);
	public long Revision => Volatile.Read(ref _revision);

	public void Attach(nint overlay, Action wakeLoop)
	{
		lock (_lifecycle)
		{
			if (_disposed || _wakeLoop != null)
				return;
			_overlay = overlay;
			_wakeLoop = wakeLoop;
		}
	}

	private void StartWorker()
	{
		lock (_lifecycle)
		{
			if (_disposed || _thread != null) return;
			_thread = new Thread(Run)
			{
				IsBackground = true,
				Name = "Island window controls"
			};
			try
			{
				_thread.SetApartmentState(ApartmentState.MTA);
			}
			catch (PlatformNotSupportedException)
			{
			}
			_thread.Start();
		}
	}

	public void SetActive(bool active)
	{
		if (_disposed || _active == active)
			return;
		_active = active;
		if (active) StartWorker();
		else UpdateSnapshot(Array.Empty<PixelRect>());
		_wake.Set();
	}

	public void RequestScan()
	{
		if (!_active || _disposed)
			return;
		try
		{
			_wake.Set();
		}
		catch (ObjectDisposedException)
		{
		}
	}

	private void Run()
	{
		try
		{
			WaitHandle[] signals = [_wake, _stop];
			while (!_disposed)
			{
				int signaled = WaitHandle.WaitAny(signals, _active ? 1200 : Timeout.Infinite);
				if (_disposed || signaled == 1)
					break;
				if (!_active)
				{
					_lastTabWindow = 0;
					_lastTabs = Array.Empty<PixelRect>();
					UpdateSnapshot(Array.Empty<PixelRect>());
					continue;
				}
				if (signaled == 0 && _stop.WaitOne(160))
					break;
				if (!_active || _disposed)
				{
					UpdateSnapshot(Array.Empty<PixelRect>());
					continue;
				}
				ScanOnce();
			}
		}
		catch (Exception error)
		{
			if (!_disposed)
				AppLogger.Log("Window controls: the background scan stopped: " + error.Message);
		}
	}

	private void ScanOnce()
	{
		nint overlay = _overlay;
		if (overlay == 0)
			return;
		string monitor = Win32NativeApi.GetDeviceName(Win32NativeApi.MonitorFromWindow(overlay, 2u));
		var result = new List<PixelRect>(4);
		var seen = new HashSet<nint>();
		nint foreground = Win32NativeApi.GetForegroundWindow();

		AddCaptionWindow(foreground, overlay, monitor, result, seen);
		int scannedMaximized = 0;
		Win32NativeApi.EnumWindows((nint hwnd, nint _) =>
		{
			if (scannedMaximized >= 10)
				return false;
			if (hwnd == foreground || !Win32NativeApi.IsZoomed(hwnd) || !IsEligibleWindow(hwnd, overlay, monitor))
				return true;
			if (AddCaptionWindow(hwnd, overlay, monitor, result, seen))
				scannedMaximized++;
			return true;
		}, 0);

		if (foreground != 0 && IsEligibleWindow(foreground, overlay, monitor) && IsBrowserWindow(foreground))
		{
			if (TryReadTabCloseButtons(foreground, out PixelRect[] tabs))
			{
				_lastTabWindow = foreground;
				_lastTabs = tabs;
			}
			else if (_lastTabWindow == foreground)
			{
				result.AddRange(_lastTabs);
			}
		}
		else
		{
			_lastTabWindow = 0;
			_lastTabs = Array.Empty<PixelRect>();
		}
		UpdateSnapshot(_active ? result.ToArray() : Array.Empty<PixelRect>());
	}

	private static bool AddCaptionWindow(
		nint hwnd, nint overlay, string monitor, List<PixelRect> result, HashSet<nint> seen)
	{
		if (!IsEligibleWindow(hwnd, overlay, monitor) || !seen.Add(hwnd))
			return false;
		if (!WindowControlBounds.TryGetCaptionButtons(hwnd, out NativeRect bounds))
			return false;
		result.Add(new PixelRect(bounds.Left, bounds.Top, bounds.Width, bounds.Height));
		return true;
	}

	private static bool IsEligibleWindow(nint hwnd, nint overlay, string monitor)
	{
		if (hwnd == 0 || hwnd == overlay || !Win32NativeApi.IsWindowVisible(hwnd) || Win32NativeApi.IsIconic(hwnd)
			|| WindowControlBounds.IsCloaked(hwnd))
			return false;
		if (!string.Equals(Win32NativeApi.GetDeviceName(Win32NativeApi.MonitorFromWindow(hwnd, 2u)), monitor, StringComparison.OrdinalIgnoreCase))
			return false;
		Win32NativeApi.GetWindowThreadProcessId(hwnd, out uint processId);
		if (processId == 0 || processId == (uint)Environment.ProcessId)
			return false;
		long extendedStyle = (long)Win32NativeApi.GetWindowLongPtr(hwnd, -20);
		if ((extendedStyle & 0x80) != 0 || (extendedStyle & 0x20) != 0)
			return false;
		char[] buffer = new char[64];
		int length = Win32NativeApi.GetClassName(hwnd, buffer, buffer.Length);
		if (length <= 0)
			return false;
		string className = new(buffer, 0, length);
		return className is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
			or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow");
	}

	private static bool IsBrowserWindow(nint hwnd)
	{
		Win32NativeApi.GetWindowThreadProcessId(hwnd, out uint processId);
		string path = GameProcessDetector.QueryProcessImagePath((int)processId);
		string name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
		return Array.IndexOf(_browserProcesses, name) >= 0;
	}

	private static bool TryReadTabCloseButtons(nint hwnd, out PixelRect[] result)
	{
		result = Array.Empty<PixelRect>();
		if (IsHung(hwnd) || !Win32NativeApi.GetWindowRect(hwnd, out NativeRect window))
			return true;
		try
		{
			long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 5;
			uint dpi = Math.Max(Win32NativeApi.GetDpiForWindow(hwnd), 96u);
			int bandBottom = window.Top + Math.Min(window.Height, (int)Math.Round(220.0 * dpi / 96.0));
			var cache = new CacheRequest();
			cache.Add(AutomationElement.ControlTypeProperty);
			cache.Add(AutomationElement.NameProperty);
			cache.Add(AutomationElement.AutomationIdProperty);
			cache.Add(AutomationElement.BoundingRectangleProperty);
			cache.Add(AutomationElement.IsOffscreenProperty);
			AutomationElement root = AutomationElement.FromHandle(hwnd);
			TreeWalker walker = TreeWalker.ControlViewWalker;
			var found = new List<PixelRect>(2);
			int budget = 180;
			bool timedOut = false;
			bool confident = true;
			ScanChildren(root, false, 0);
			if ((timedOut || budget <= 0) && found.Count == 0)
				confident = false;
			if (confident)
				result = found.ToArray();
			return confident;

			void ScanChildren(AutomationElement parent, bool insideTab, int depth)
			{
				if (depth >= 9 || budget <= 0 || Stopwatch.GetTimestamp() >= deadline)
				{
					if (Stopwatch.GetTimestamp() >= deadline)
						timedOut = true;
					return;
				}
				AutomationElement? child;
				try
				{
					child = walker.GetFirstChild(parent, cache);
				}
				catch (Exception)
				{
					return;
				}
				while (child != null && budget > 0 && !timedOut)
				{
					if (Stopwatch.GetTimestamp() >= deadline)
					{
						timedOut = true;
						break;
					}
					budget--;
					ControlType? kind = null;
					string name = "";
					string id = "";
					System.Windows.Rect rect = System.Windows.Rect.Empty;
					bool offscreen = false;
					try
					{
						var cached = child.Cached;
						kind = cached.ControlType;
						name = cached.Name ?? "";
						id = cached.AutomationId ?? "";
						rect = cached.BoundingRectangle;
						offscreen = cached.IsOffscreen;
					}
					catch (Exception)
					{
					}

					if (!offscreen && kind != null && IsUsableRect(rect, window.Top-2, bandBottom + 2))
					{
						if (kind == ControlType.Button && IsTabCloseLabel(name, id))
							found.Add(ToPixelRect(rect));
						if (kind == ControlType.TabItem || (kind != ControlType.Button && kind != ControlType.Document && kind != ControlType.Edit))
							ScanChildren(child, insideTab || kind == ControlType.TabItem, depth + 1);
					}
					try
					{
						child = walker.GetNextSibling(child, cache);
					}
					catch (Exception)
					{
						break;
					}
				}
			}
		}
		catch (Exception)
		{
			return false;
		}
	}

	private static bool IsUsableRect(System.Windows.Rect rect, int topLimit, int bottomLimit)
	{
		if (rect.IsEmpty || !double.IsFinite(rect.Width) || !double.IsFinite(rect.Height)
			|| rect.Width < 4 || rect.Height < 4 || rect.Width > 96 || rect.Height > 96
			|| rect.Width > rect.Height * 2 || rect.Height > rect.Width * 2)
			return false;
		return rect.Top >= topLimit && rect.Bottom <= bottomLimit;
	}

	private static PixelRect ToPixelRect(System.Windows.Rect rect) => new(
		(int)Math.Floor(rect.Left), (int)Math.Floor(rect.Top),
		Math.Max(1, (int)Math.Ceiling(rect.Width)), Math.Max(1, (int)Math.Ceiling(rect.Height)));

	private static bool IsTabCloseLabel(string name, string automationId)
	{
		string trimmedName = name.Trim();
		string trimmedId = automationId.Trim();
		foreach (string label in _tabCloseNames)
			if (string.Equals(trimmedName, label, StringComparison.OrdinalIgnoreCase)
				|| string.Equals(trimmedId, label, StringComparison.OrdinalIgnoreCase))
				return true;
		return false;
	}

	private void UpdateSnapshot(PixelRect[] next)
	{
		PixelRect[] previous = _snapshot;
		if (SameRects(previous, next))
			return;
		Volatile.Write(ref _snapshot, next);
		Interlocked.Increment(ref _revision);
		try
		{
			_wakeLoop?.Invoke();
		}
		catch (Exception)
		{
		}
	}

	private static bool SameRects(PixelRect[] first, PixelRect[] second)
	{
		if (first.Length != second.Length)
			return false;
		for (int index = 0; index < first.Length; index++)
			if (first[index] != second[index])
				return false;
		return true;
	}

	private static bool IsHung(nint hwnd)
	{
		try
		{
			return IsHungAppWindow(hwnd);
		}
		catch (Exception)
		{
			return false;
		}
	}

	[DllImport("user32.dll", EntryPoint = "IsHungAppWindow")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool IsHungAppWindow(nint hwnd);

	public void Dispose()
	{
		Thread? thread;
		lock (_lifecycle)
		{
			if (_disposed)
				return;
			_disposed = true;
			thread = _thread;
			_thread = null;
			_stop.Set();
			_wake.Set();
		}
		if (thread != null && !thread.Join(1000))
			return;
		_wake.Dispose();
		_stop.Dispose();
	}
}
