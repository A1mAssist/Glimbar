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

	internal static Window CreateDesktopWidgetWindow(string tile, Action<DesktopWidget> onMove,
		Action<string> onRemoveFromDesktop, Action<string, Hit> onHit, Action<string, int> onScroll,
		Action<string, int> onCtrlScroll, Action<string, ResizeDrag> onResize, Action<string> onPickColor,
		Action<string> onRestyle, Action<bool> onLockChanged)
	{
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
			IsTodoWidget = kind == "Todo",
			IsStandaloneWidget = WidgetTypeRules.IsStandalone(kind, ClockStyle),
			LastTodoScrollPermille = -1,
			OnResizeBySteps = onCtrlScroll,
			OnWheelSteps = onScroll,
			OnHit = onHit,
			OnResizeDrag = onResize,
			OnMove = onMove,
			OnRemoveFromDesktop = onRemoveFromDesktop,
			OnLockChanged = onLockChanged,
			LockWidgetsItem = new MenuItem
			{
				IsCheckable = true,
				IsChecked = _widgetsLocked
			},
			Menu = new ContextMenu
			{
				FlowDirection = GlimbarLocalization.CurrentLanguage.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight
			}
		};
		window.MouseWheel += interaction.OnMouseWheel;
		window.SourceInitialized += interaction.OnSourceInitialized;
		window.Closed += interaction.OnWindowClosed;
		window.Activated += interaction.OnWindowActivated;
		window.StateChanged += interaction.OnWindowStateChanged;
		window.MouseLeftButtonUp += interaction.OnMouseLeftButtonUp;
		window.LostMouseCapture += interaction.OnLostMouseCapture;
		window.MouseLeftButtonDown += interaction.OnMouseLeftButtonDown;
		window.MouseMove += interaction.OnMouseMove;
		window.MouseLeave += interaction.OnMouseLeave;
		window.ContextMenu = CreateWidgetMenu(interaction, kind, onPickColor, onRestyle);
		return window;
	}

	private static ContextMenu CreateWidgetMenu(WidgetContextMenu interaction, string kind,
		Action<string> onPickColor, Action<string> onRestyle)
	{
		var settings = new MenuItem();
		settings.Click += interaction.OnSettingsClick;
		var remove = new MenuItem();
		remove.Click += interaction.OnRemoveClick;
		var lockWidgets = interaction.LockWidgetsItem;
		lockWidgets.Click += interaction.OnLockClick;
		var menu = interaction.Menu;
		string? language = null;
		string? lastStyle = null;
		void RefreshMenu()
		{
			string? style = kind == "Clock" ? ClockStyle : null;
			if (language == GlimbarLocalization.CurrentLanguage.Code && style == lastStyle) return;
			lastStyle = style;
			language = GlimbarLocalization.CurrentLanguage.Code;
			menu.Items.Clear();
			if (kind == "Text")
			{
				var edit = new MenuItem { Header = GlimbarLocalization.Translate("Change text...") };
				edit.Click += (_, _) => interaction.EditWidgetText();
				menu.Items.Add(edit);
			}
			AddWidgetSizeMenuItems(menu, interaction.ResizeBySteps, interaction.IsTodoWidget);
			if (WidgetTypeRules.IsStandalone(kind, style) && kind != "Text")
				AddWidgetStyleMenuItems(menu, onPickColor, style == "date" ? onRestyle : null);

			lockWidgets.Header = GlimbarLocalization.Translate("Lock widgets");
			settings.Header = GlimbarLocalization.Translate("Widget settings");
			remove.Header = GlimbarLocalization.Translate("Remove from desktop");
			menu.Items.Add(new Separator());
			menu.Items.Add(lockWidgets);
			menu.Items.Add(settings);
			menu.Items.Add(remove);
		}

		RefreshMenu();
		menu.Opened += (_, _) => RefreshMenu();
		menu.Opened += interaction.OnMenuOpened;
		return menu;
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

	private static SKRect? HitTestTodoScroll(string tile, Point point)
	{
		if (!_tilePictures.TryGetValue(tile, out TilePicture? value))
		{
			return null;
		}
		foreach (TileHit item in value.Hits ?? Array.Empty<TileHit>())
		{
			if (item.Hit.Kind == IslandHit.TodoScroll && item.Rect.Contains((float)point.X, (float)point.Y))
			{
				return item.Rect;
			}
		}
		return null;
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
