using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Glimbar.App;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets.Data;
using Glimbar.Rendering;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	internal static string ClockStyle { get; set; } = "world";

	internal static Window CreateDesktopWidgetWindow(DesktopWidget widget, Action<DesktopWidget> onMove,
		Action<string> onRemoveFromDesktop, Action<string, Hit> onHit, Action<string, int> onScroll,
		Action<string, int> onCtrlScroll, Action<string, ResizeDrag> onResize, Action<string> onPickColor,
		Action<string> onRestyle, Action<bool> onLockChanged, Action<string> onResetSize, Action<string> onArrange)
	{
		string tile = widget.Tile;
		var window = new Window
		{
			Title = GlimbarLocalization.Translate("Glimbar widget"),
			WindowStyle = WindowStyle.None,
			AllowsTransparency = false,
			Background = Brushes.Transparent,
			ShowInTaskbar = false,
			ShowActivated = false,
			ResizeMode = ResizeMode.NoResize,
			SizeToContent = SizeToContent.Manual,
			Width = 230,
			Height = 92,
			WindowStartupLocation = WindowStartupLocation.Manual,
			Cursor = Cursors.SizeAll
		};
		string kind = NameTagStripper.StripTag(tile);
		var interaction = new WidgetContextMenu
		{
			WidgetWindow = window,
			TileId = tile,
			Kind = kind,
			IsScrollableWidget = kind is "Todo" or "Proxy",
			IsStandaloneWidget = WidgetTypeRules.IsStandalone(kind, ClockStyle),
			LastScrollPermille = -1,
			OnResizeBySteps = onCtrlScroll,
			OnWheelSteps = onScroll,
			OnHit = onHit,
			OnResizeDrag = onResize,
			OnMove = onMove,
			OnRemoveFromDesktop = onRemoveFromDesktop,
			OnLockChanged = onLockChanged,
			OnPickColor = onPickColor,
			OnRestyle = onRestyle,
			OnResetSize = onResetSize,
			OnArrange = onArrange,
			CurrentWidget = widget
		};
		_widgetContexts[tile] = interaction;
		window.MouseWheel += interaction.OnMouseWheel;
		window.SourceInitialized += interaction.OnSourceInitialized;
		window.Closed += interaction.OnWindowClosed;
		window.Activated += interaction.OnWindowActivated;
		window.StateChanged += interaction.OnWindowStateChanged;
		window.MouseLeftButtonUp += interaction.OnMouseLeftButtonUp;
		window.LostMouseCapture += interaction.OnLostMouseCapture;
		window.MouseLeftButtonDown += interaction.OnMouseLeftButtonDown;
		window.MouseMove += interaction.OnMouseMove;
		window.MouseEnter += interaction.OnMouseEnter;
		window.MouseLeave += interaction.OnMouseLeave;
		window.MouseRightButtonUp += interaction.OnMouseRightButtonUp;
		return window;
	}

	private static bool IsNearWidgetResizeCorner(Window window, Point point)
	{
		return WidgetSizeRules.IsNearCorner(point.X, point.Y, window.ActualWidth, window.ActualHeight);
	}

	private static Hit HitTestTile(string tile, Point point)
	{
		if (!_tilePictures.TryGetValue(tile, out TilePicture? value))
		{
			return Hit.None;
		}
		return value.HitTest(point.X, point.Y);
	}

	private static bool HitTestWidgetScroll(string tile, Point point, out IslandHit kind, out SKRect bounds)
	{
		kind = IslandHit.None;
		bounds = default;
		if (!_tilePictures.TryGetValue(tile, out TilePicture? value))
		{
			return false;
		}
		foreach (TileHit item in value.Hits ?? Array.Empty<TileHit>())
		{
			if (item.Hit.Kind is IslandHit.TodoScroll or IslandHit.ProxyScroll &&
				item.Rect.Contains((float)point.X, (float)point.Y))
			{
				kind = item.Hit.Kind;
				bounds = item.Rect;
				return true;
			}
		}
		return false;
	}

	private static int GetPrimaryMouseButtonKey() => Win32NativeApi.GetSystemMetrics(23) == 0 ? 1 : 2;

	public static void BeginWidgetDrag(string tile, TilePicture picture, NativeRect startBounds, Action<double, double> onDrop)
	{
		QueueWidgetUpdate(() => GetUiDispatcher().BeginInvoke(new Action(() =>
		{
			using (picture)
				ShowWidgetDragPreview(picture, startBounds, onDrop);
		})), picture.Dispose);
	}
}
