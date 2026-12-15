using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using Glimbar.Core.Common;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Platform.Graphics;

internal sealed class WindowBackdropCapture : IDisposable
{
	private const int MinimumWindowSize = 400;
	private const uint PrintFullContent = 2;
	private const int PlayerSampleStep = 4;
	private static readonly bool _testLiveUnreadable = Environment.GetEnvironmentVariable("GLIMBAR_TEST_LIVE_UNREADABLE") == "1";
	private readonly Dictionary<nint, GdiCaptureBuffer> _buffers = new();
	private readonly HashSet<nint> _activeBufferKeys = new();
	private readonly List<nint> _staleBufferKeys = new();

	public static IReadOnlyList<(nint Hwnd, NativeRect Rect)> FindWallpaperWindows(bool excludeCurrentProcess = false)
	{
		var windows = new List<(nint Hwnd, NativeRect Rect)>();
		nint desktop = Win32NativeApi.FindWindowEx(0, 0, "Progman", null);
		if (desktop != 0)
		{
			CollectChildren(desktop);
		}
		Win32NativeApi.EnumWindows((hwnd, _) =>
		{
			if (GetWindowClassName(hwnd) == "WorkerW" && Win32NativeApi.FindWindowEx(hwnd, 0, "SHELLDLL_DefView", null) == 0)
			{
				CollectChildren(hwnd);
			}
			return true;
		}, 0);
		return windows;

		void CollectChildren(nint parent)
		{
			EnumChildWindows(parent, (hwnd, _) =>
			{
				if (GetParent(hwnd) != parent || !Win32NativeApi.IsWindowVisible(hwnd) ||
					GetWindowClassName(hwnd) is "SHELLDLL_DefView" or "WorkerW")
				{
					return true;
				}
				if (excludeCurrentProcess)
				{
					Win32NativeApi.GetWindowThreadProcessId(hwnd, out uint processId);
					if (processId == Environment.ProcessId)
					{
						return true;
					}
				}
				if (Win32NativeApi.GetWindowRect(hwnd, out var rect) && rect.Width >= MinimumWindowSize && rect.Height >= MinimumWindowSize)
				{
					windows.Add((hwnd, rect));
				}
				return true;
			}, 0);
		}
	}

	public static string GetWindowSignature(IReadOnlyList<(nint Hwnd, NativeRect Rect)> windows) =>
		string.Join(";", windows.Select(window =>
			$"{window.Hwnd}:{window.Rect.Left},{window.Rect.Top},{window.Rect.Right},{window.Rect.Bottom}:{GetWindowTitle(window.Hwnd)}"));

	public static string GetProcessNames(IReadOnlyList<(nint Hwnd, NativeRect Rect)> windows) =>
		string.Join(", ", windows.Select(window => GetProcessName(window.Hwnd)).Distinct(StringComparer.OrdinalIgnoreCase));

	private static string GetProcessName(nint hwnd)
	{
		Win32NativeApi.GetWindowThreadProcessId(hwnd, out uint processId);
		try
		{
			using var process = Process.GetProcessById((int)processId);
			return process.ProcessName;
		}
		catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
		{
			return $"process {processId}";
		}
	}

	private static string GetWindowClassName(nint hwnd)
	{
		var buffer = new char[64];
		return new string(buffer, 0, Win32NativeApi.GetClassName(hwnd, buffer, buffer.Length));
	}

	private static string GetWindowTitle(nint hwnd)
	{
		var buffer = new char[256];
		return new string(buffer, 0, WindowTitleReader.Read(hwnd, buffer));
	}

	public GlassBackdrop? CaptureDesktop(IReadOnlyList<(nint Hwnd, NativeRect Rect)> windows,
		GlassBackdrop? still, float blurSigma, float scale = 1f) =>
		_testLiveUnreadable ? null : WallpaperCompositor.ComposeDesktop(ReadWindows(windows), still, blurSigma, scale);

	public Dictionary<string, GlassBackdrop>? CaptureWindowRegions(IReadOnlyList<(nint Hwnd, NativeRect Rect)> windows,
		GlassBackdrop? still, IReadOnlyDictionary<string, NativeRect> regions, float blurSigma, float scale, ref ulong previousFingerprint) =>
		WallpaperCompositor.ComposeChangedRegions(ReadWindows(windows), still, regions, blurSigma, scale, ref previousFingerprint);

	public Dictionary<string, GlassBackdrop>? CapturePlayerRegions(WallpaperHostWindows player,
		GlassBackdrop? still, IReadOnlyDictionary<string, NativeRect> regions, float blurSigma, float scale, ref ulong previousFingerprint) =>
		WallpaperCompositor.ComposeChangedRegions(ReadPlayer(player), still, regions, blurSigma, scale, ref previousFingerprint);

	// A rejected screen capture always needs a replacement, even if the player hasn't advanced.
	public GlassBackdrop? CapturePlayerRegion(WallpaperHostWindows player, GlassBackdrop? still,
		NativeRect bounds, float blurSigma, float scale) =>
		WallpaperCompositor.ComposeRegion(ReadPlayer(player), still, bounds, blurSigma, scale);

	private List<WallpaperLayer> ReadPlayer(WallpaperHostWindows player)
	{
		var layers = new List<WallpaperLayer>(player.Screens.Count);
		_activeBufferKeys.Clear();
		for (int index = 0; index < player.Screens.Count; index++)
		{
			_activeBufferKeys.Add(-(index + 1));
		}
		ReleaseInactiveBuffers();

		for (int index = 0; index < player.Screens.Count; index++)
		{
			ScreenRect screen = player.Screens[index];
			int width = Math.Max(1, screen.Width / PlayerSampleStep);
			int height = Math.Max(1, screen.Height / PlayerSampleStep);
			// Player screens have no HWND. Negative slots keep their buffers separate from real windows.
			var buffer = GetBuffer(-(index + 1), width, height);
			if (buffer != null && player.Copy(screen, width, height, buffer.Frame.Pixels, buffer.Frame.RowBytes))
			{
				var bounds = new NativeRect { Left = screen.Left, Top = screen.Top, Right = screen.Right, Bottom = screen.Bottom };
				layers.Add(new WallpaperLayer(buffer.Frame, bounds));
			}
		}
		return layers;
	}

	private List<WallpaperLayer> ReadWindows(IReadOnlyList<(nint Hwnd, NativeRect Rect)> windows)
	{
		var layers = new List<WallpaperLayer>(windows.Count);
		_activeBufferKeys.Clear();
		foreach (var (hwnd, _) in windows)
		{
			_activeBufferKeys.Add(hwnd);
		}
		ReleaseInactiveBuffers();

		foreach (var (hwnd, rect) in windows)
		{
			var buffer = GetBuffer(hwnd, rect.Width, rect.Height);
			if (buffer != null && buffer.TryDraw(dc => PrintWindow(hwnd, dc, PrintFullContent)))
			{
				layers.Add(new WallpaperLayer(buffer.Frame, rect));
			}
		}
		return layers;
	}

	private void ReleaseInactiveBuffers()
	{
		_staleBufferKeys.Clear();
		foreach (nint key in _buffers.Keys)
		{
			if (!_activeBufferKeys.Contains(key))
			{
				_staleBufferKeys.Add(key);
			}
		}
		foreach (nint key in _staleBufferKeys)
		{
			_buffers.Remove(key, out var buffer);
			buffer?.Dispose();
		}
	}

	private GdiCaptureBuffer? GetBuffer(nint key, int width, int height)
	{
		if (_buffers.TryGetValue(key, out var buffer))
		{
			if (buffer.Frame.Width == width && buffer.Frame.Height == height)
			{
				return buffer;
			}
			_buffers.Remove(key);
			buffer.Dispose();
		}
		buffer = GdiCaptureBuffer.Create(width, height);
		if (buffer != null)
		{
			_buffers.Add(key, buffer);
		}
		return buffer;
	}

	public void ReleaseBuffers()
	{
		foreach (var buffer in _buffers.Values)
		{
			buffer.Dispose();
		}
		_buffers.Clear();
		_activeBufferKeys.Clear();
		_staleBufferKeys.Clear();
	}

	public void Dispose() => ReleaseBuffers();

	[DllImport("user32.dll")]
	private static extern bool EnumChildWindows(nint parent, Win32NativeApi.EnumWindowsProc callback, nint lParam);

	[DllImport("user32.dll")]
	private static extern nint GetParent(nint hwnd);

	[DllImport("user32.dll")]
	private static extern bool PrintWindow(nint hwnd, nint hdc, uint flags);
}
