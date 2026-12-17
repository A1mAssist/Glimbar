using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static readonly Dictionary<string, WidgetContextMenu> _widgetContexts = new(StringComparer.Ordinal);

	internal static Action? WidgetVisibilityChanged { get; set; }

	internal static bool WidgetsLocked
	{
		get => _widgetsLocked;
		set
		{
			if (_widgetsLocked == value)
				return;
			_widgetsLocked = value;
			void RefreshChrome()
			{
				foreach (WidgetContextMenu context in _widgetContexts.Values)
					context.ApplyChrome();
			}
			Dispatcher dispatcher = GetUiDispatcher();
			if (dispatcher.CheckAccess())
				RefreshChrome();
			else
				dispatcher.BeginInvoke(new Action(RefreshChrome));
		}
	}

	public static void SyncDesktopWidgets(IReadOnlyList<DesktopWidget> widgets,
		Action<DesktopWidget> onMenuAction, Action<string> onMenuOpen, Action<string, Hit> onHit,
		Action<string, int> onScroll, Action<string, int> onCtrlScroll, Action<string, ResizeDrag> onResize,
		Action<string> onRemove, Action<string> onSettings, Action<bool> onLockChanged,
		Action<string> onResetSize, Action<string> onArrange)
	{
		GetUiDispatcher().BeginInvoke(() =>
		{
			if (widgets.Count > 0)
				StartupProfiler.RecordMilestoneOnce("the desktop widgets are being made");

			// Instances share a base type, but their tagged tile IDs own distinct windows.
			var active = widgets.Select(widget => widget.Tile).ToHashSet(StringComparer.Ordinal);
			foreach (string tile in _widgetWindows.Keys.Where(tile => !active.Contains(tile)).ToArray())
				CloseWidgetWindow(tile);

			foreach (var widget in widgets)
			{
				if (!Enum.TryParse<WidgetTiles>(NameTagStripper.StripTag(widget.Tile), out var kind)
					|| !WidgetListNormalizer.AllTiles.Contains(kind))
					continue;
				bool standalone = WidgetTypeRules.IsStandalone(WidgetTypeRules.ForDisplay(kind, ClockStyle));
				if (_widgetWindows.TryGetValue(widget.Tile, out var existing) &&
					_widgetContexts.TryGetValue(widget.Tile, out WidgetContextMenu? context) &&
					context.IsStandaloneWidget == standalone)
				{
					context.UpdateWidgetState(widget);
					UpdateWidgetWindow(existing, widget);
					continue;
				}
				if (existing != null)
					CloseWidgetWindow(widget.Tile);

				var window = CreateDesktopWidgetWindow(widget, onMenuAction, onMenuOpen, onHit,
					onScroll, onCtrlScroll, onResize, onRemove, onSettings, onLockChanged, onResetSize, onArrange);
				ShowWidgetWindow(window, widget);
			}
			UpdateTopmostWindows();
			UpdateShellWatcher();
			if (widgets.Count > 0)
				StartupProfiler.RecordMilestoneOnce("the desktop widgets' windows are made");
		});
	}

	private static void CloseWidgetWindow(string tile)
	{
		_widgetWindows[tile].Close();
		_widgetWindows.Remove(tile);
		_widgetContexts.Remove(tile);
		_tilePictures.Remove(tile);
		_tileOrigins.TryRemove(tile, out _);
		_tileHandles.TryRemove(tile, out _);
	}

	private static void ShowWidgetWindow(Window window, DesktopWidget widget)
	{
		string tile = widget.Tile;
		double left = SystemParameters.VirtualScreenLeft;
		double top = SystemParameters.VirtualScreenTop;
		window.Left = Math.Clamp(widget.X, left, left + SystemParameters.VirtualScreenWidth - 120);
		window.Top = Math.Clamp(widget.Y, top, top + SystemParameters.VirtualScreenHeight - 60);
		_widgetWindows[tile] = window;
		window.LocationChanged += (_, _) => RegisterTileWindow(tile, window);
		window.IsVisibleChanged += (_, _) => WidgetVisibilityChanged?.Invoke();
		window.StateChanged += (_, _) => WidgetVisibilityChanged?.Invoke();
		window.Show();
		MoveWindowToPixels(window, widget.X, widget.Y);
		ConstrainWidgetWindow(tile, window, commit: true);
		KeepWindowTopmost(window);
		RegisterTileWindow(tile, window);
	}

	private static void UpdateWidgetWindow(Window window, DesktopWidget widget)
	{
		if (window == _draggingWidgetWindow)
			return;

		var (x, y) = GetWindowPosition(window);
		bool moved = Math.Abs(x - widget.X) > 0.5 || Math.Abs(y - widget.Y) > 0.5;
		nint handle = new WindowInteropHelper(window).Handle;
		bool needsRestore = handle != 0 && (!Win32NativeApi.IsWindowVisible(handle) || Win32NativeApi.IsIconic(handle));
		if (moved)
			MoveWindowToPixels(window, widget.X, widget.Y);
		if (needsRestore)
			Win32NativeApi.ShowWindow(handle, 4);
		ConstrainWidgetWindow(widget.Tile, window, commit: true);
		if (moved || needsRestore)
		{
			KeepWindowTopmost(window);
			RegisterTileWindow(widget.Tile, window);
		}
	}

	private static void ConstrainWidgetWindow(string tile, Window window, bool commit)
	{
		nint handle = new WindowInteropHelper(window).Handle;
		if (handle == 0 || !Win32NativeApi.GetWindowRect(handle, out var bounds))
			return;

		var center = new PixelPoint { X = bounds.Left + bounds.Width / 2, Y = bounds.Top + bounds.Height / 2 };
		nint nearest = Win32NativeApi.MonitorFromPoint(center, Win32NativeApi.MonitorDefaultToNearest);
		var monitor = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
		if (nearest == 0 || !Win32NativeApi.GetMonitorInfo(nearest, ref monitor))
			return;

		var area = monitor.WorkArea;
		int x = Math.Clamp(bounds.Left, area.Left, Math.Max(area.Left, area.Right - bounds.Width));
		int y = Math.Clamp(bounds.Top, area.Top, Math.Max(area.Top, area.Bottom - bounds.Height));
		bool moved = x != bounds.Left || y != bounds.Top;
		if (moved)
		{
			Win32NativeApi.SetWindowPos(handle, 0, x, y, 0, 0, 21u);
			RegisterTileWindow(tile, window);
		}
		if (!commit || !_widgetContexts.TryGetValue(tile, out WidgetContextMenu? context) ||
			context.IsResizing || context.IsDragging)
			return;
		double scale = GetSystemDpiScale();
		context.CommitMovedPosition(x / scale, y / scale);
	}

	private static void RegisterTileWindow(string tile, Window window)
	{
		nint handle = new WindowInteropHelper(window).Handle;
		if (handle == 0)
			return;
		_tileHandles[tile] = handle;
		if (Win32NativeApi.GetWindowRect(handle, out var bounds) &&
			(!_tileOrigins.TryGetValue(tile, out var previous) || previous != (bounds.Left, bounds.Top)))
		{
			_tileOrigins[tile] = (bounds.Left, bounds.Top);
			WidgetVisibilityChanged?.Invoke();
		}
	}

	public static bool TryGetTileOrigin(string tile, out (int X, int Y) origin) =>
		_tileOrigins.TryGetValue(tile, out origin);

	internal static bool IsTileVisible(string tile, ReadOnlySpan<NativeRect> fullscreenScreens)
	{
		if (!_tileHandles.TryGetValue(tile, out var handle) || !Win32NativeApi.IsWindowVisible(handle) ||
			Win32NativeApi.IsIconic(handle) || !Win32NativeApi.GetWindowRect(handle, out var bounds) ||
			Win32NativeApi.MonitorFromWindow(handle, 0u) == 0 || IsCoveredByFullscreen(bounds, fullscreenScreens))
			return false;

		// The stack probe returns true only when every sample belongs to a window above us.
		return !IsWindowHitTestable(handle, bounds);
	}

	internal static bool IsCoveredByFullscreen(NativeRect tile, ReadOnlySpan<NativeRect> fullscreenScreens)
	{
		// A straddling widget can still be seen on the adjacent screen. Let the stack probe decide.
		foreach (var screen in fullscreenScreens)
			if (tile.Left >= screen.Left && tile.Top >= screen.Top && tile.Right <= screen.Right && tile.Bottom <= screen.Bottom)
				return true;
		return false;
	}

	public static bool TryGetTileBounds(string tile, out NativeRect bounds)
	{
		bounds = default;
		return _tileHandles.TryGetValue(tile, out var handle) && Win32NativeApi.GetWindowRect(handle, out bounds);
	}

	public static bool IsOwnedTileWindow(nint hWnd) => _tileHandles.Values.Contains(hWnd);

	public static List<(string Tile, nint Window, NativeRect Rect)> GetVisibleTileWindows()
	{
		var windows = new List<(string, nint, NativeRect)>();
		foreach (var (tile, handle) in _tileHandles)
		{
			if (Win32NativeApi.IsWindowVisible(handle) && !Win32NativeApi.IsIconic(handle)
				&& Win32NativeApi.GetWindowRect(handle, out var bounds))
				windows.Add((tile, handle, bounds));
		}
		return windows;
	}
}
