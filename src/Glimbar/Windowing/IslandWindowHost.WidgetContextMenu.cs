using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Scene;
using Glimbar.Rendering;
using SkiaSharp;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed class WidgetContextMenu
	{
		public bool IsTodoWidget;

		public int PendingWheelDelta;

		public required Action<string, int> OnResizeBySteps;

		public required string TileId;

		public required string Kind;

		public required Action<string, int> OnWheelSteps;

		public required Window WidgetWindow;

		public bool IsStandaloneWidget;

		public SKRect? TodoScrollBounds;

		public int LastTodoScrollPermille;

		public required Action<string, Hit> OnHit;

		public (int X, int Y, int Width, int Height)? ResizeStart;

		public (int, int) LastResizeDelta;

		public required Action<string, ResizeDrag> OnResizeDrag;

		public Hit? PressedHit;

		public required Action<DesktopWidget> OnMove;

		public required Action<string> OnRemoveFromDesktop;

		public required Action<bool> OnLockChanged;

		public required Action<string> OnPickColor;

		public required Action<string> OnRestyle;

		internal void OnMouseWheel(object sender, MouseWheelEventArgs e)
		{
			bool canResize = !IsTodoWidget || Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
			if (!global::Glimbar.Core.Widgets.Data.WidgetPressGesture.CanClick(IslandWindowHost.WidgetsLocked, canResize))
			{
				PendingWheelDelta = 0;
				return;
			}
			PendingWheelDelta += e.Delta;
			int wheelSteps = PendingWheelDelta / 120;
			if (wheelSteps != 0)
			{
				PendingWheelDelta -= wheelSteps * 120;
				if (canResize & IsTodoWidget)
				{
					OnResizeBySteps(TileId, wheelSteps);
				}
				else
				{
					OnWheelSteps(TileId, wheelSteps);
				}
			}
		}

		internal void OnSourceInitialized(object? _, EventArgs e)
		{
			IslandWindowHost.SetClickThrough(WidgetWindow, false);
			IslandWindowHost.EnableSoftwareRendering(WidgetWindow, IsStandaloneWidget);
		}

		internal void OnWindowClosed(object? _, EventArgs e)
		{
			if (_widgetSurfaces.Remove(WidgetWindow, out LayeredWidgetSurface? value))
			{
				value.Dispose();
			}
		}

		internal void OnWindowActivated(object? _, EventArgs e)
		{
			IslandWindowHost.KeepWindowTopmost(WidgetWindow);
		}

		internal void OnWindowStateChanged(object? _, EventArgs e)
		{
			if (WidgetWindow.WindowState == WindowState.Minimized)
			{
				WidgetWindow.WindowState = WindowState.Normal;
				IslandWindowHost.KeepWindowTopmost(WidgetWindow);
			}
		}

		internal void UpdateTodoScroll(System.Windows.Point pointerPosition)
		{
			if (!TodoScrollBounds.HasValue)
			{
				return;
			}
			SKRect valueOrDefault = TodoScrollBounds.GetValueOrDefault();
			if (!(valueOrDefault.Height <= 0f))
			{
				int scrollPermille = (int)Math.Round(Math.Clamp((pointerPosition.Y - (double)valueOrDefault.Top) / (double)valueOrDefault.Height, 0.0, 1.0) * 1000.0);
				if (scrollPermille != LastTodoScrollPermille)
				{
					LastTodoScrollPermille = scrollPermille;
					OnHit(TileId, new Hit(IslandHit.TodoScroll, scrollPermille));
				}
			}
		}

		internal void BeginResize()
		{
			nint handle = new WindowInteropHelper(WidgetWindow).Handle;
			if (handle != 0 && Win32NativeApi.GetWindowRect(handle, out NativeRect windowBounds) && Win32NativeApi.GetCursorPos(out PixelPoint cursorPosition))
			{
				ResizeStart = (cursorPosition.X, cursorPosition.Y, windowBounds.Right - windowBounds.Left, windowBounds.Bottom - windowBounds.Top);
				LastResizeDelta = (0, 0);
				WidgetWindow.Cursor = Cursors.SizeNWSE;
				WidgetWindow.CaptureMouse();
				OnResizeDrag(TileId, new ResizeDrag(windowBounds.Right - windowBounds.Left, windowBounds.Bottom - windowBounds.Top, 0.0, 0.0, true));
			}
		}

		internal void UpdateResize()
		{
			if (!ResizeStart.HasValue)
			{
				return;
			}
			var (startX, startY, startWidth, startHeight) = ResizeStart.GetValueOrDefault();
			if (Win32NativeApi.GetCursorPos(out PixelPoint cursorPosition))
			{
				var resizeDelta = (X: cursorPosition.X - startX, Y: cursorPosition.Y - startY);
				if (resizeDelta != LastResizeDelta)
				{
					LastResizeDelta = resizeDelta;
					OnResizeDrag(TileId, new ResizeDrag(startWidth, startHeight, resizeDelta.X, resizeDelta.Y, false));
				}
			}
		}

		internal void EndResize()
		{
			if (ResizeStart.HasValue)
			{
				UpdateResize();
				ResizeStart = null;
				if (WidgetWindow.IsMouseCaptured)
				{
					WidgetWindow.ReleaseMouseCapture();
				}
				IslandWindowHost.KeepWindowTopmost(WidgetWindow);
			}
		}

		internal void EndTodoScroll()
		{
			if (TodoScrollBounds.HasValue)
			{
				TodoScrollBounds = null;
				LastTodoScrollPermille = -1;
				if (WidgetWindow.IsMouseCaptured)
				{
					WidgetWindow.ReleaseMouseCapture();
				}
			}
		}

		internal void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
		{
			EndResize();
			EndTodoScroll();
			if (PressedHit.HasValue)
			{
				Hit valueOrDefault = PressedHit.GetValueOrDefault();
				PressedHit = null;
				if (WidgetWindow.IsMouseCaptured)
				{
					WidgetWindow.ReleaseMouseCapture();
				}
				bool releasedOnSameTarget = valueOrDefault.Kind != IslandHit.None && IslandWindowHost.HitTestTile(TileId, e.GetPosition(WidgetWindow)) == valueOrDefault;
				if (global::Glimbar.Core.Widgets.Data.WidgetPressGesture.ResolveGesture(true, releasedOnSameTarget, false, false) == WidgetPress.Click)
				{
					OnHit(TileId, valueOrDefault);
				}
			}
		}

		internal void OnLostMouseCapture(object sender, MouseEventArgs e)
		{
			ResizeStart = null;
			EndTodoScroll();
			PressedHit = null;
		}

		internal void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
		{
			if (global::Glimbar.Core.Widgets.Data.WidgetPressGesture.Invert(IslandWindowHost.WidgetsLocked) && IslandWindowHost.IsNearWidgetResizeCorner(WidgetWindow, e.GetPosition(WidgetWindow)))
			{
				BeginResize();
				e.Handled = true;
				return;
			}
			SKRect? sKRect = IslandWindowHost.HitTestTodoScroll(TileId, e.GetPosition(WidgetWindow));
			if (sKRect.HasValue)
			{
				SKRect valueOrDefault = sKRect.GetValueOrDefault();
				TodoScrollBounds = valueOrDefault;
				WidgetWindow.CaptureMouse();
				UpdateTodoScroll(e.GetPosition(WidgetWindow));
				e.Handled = true;
				return;
			}
			Hit pressedHit = IslandWindowHost.HitTestTile(TileId, e.GetPosition(WidgetWindow));
			if (!global::Glimbar.Core.Widgets.Data.WidgetPressGesture.Invert(IslandWindowHost.WidgetsLocked))
			{
				PressedHit = pressedHit;
				if (pressedHit.Kind != IslandHit.None)
				{
					WidgetWindow.CaptureMouse();
				}
				e.Handled = true;
				return;
			}
			var (startX, startY) = IslandWindowHost.GetWindowPosition(WidgetWindow);
			_draggingWidgetWindow = WidgetWindow;
			WidgetWindow.Cursor = Cursors.SizeAll;
			try
			{
				TryDragWindow(WidgetWindow);
			}
			finally
			{
				_draggingWidgetWindow = null;
			}
			IslandWindowHost.KeepWindowTopmost(WidgetWindow);
			var (endX, endY) = IslandWindowHost.GetWindowPosition(WidgetWindow);
			bool exceededDragThreshold = Math.Abs(endX - startX) > SystemParameters.MinimumHorizontalDragDistance || Math.Abs(endY - startY) > SystemParameters.MinimumVerticalDragDistance;
			switch (global::Glimbar.Core.Widgets.Data.WidgetPressGesture.ResolveGesture(false, pressedHit.Kind != IslandHit.None, exceededDragThreshold, endX != startX || endY != startY))
			{
				case WidgetPress.Click:
					IslandWindowHost.MoveWindowToPixels(WidgetWindow, startX, startY);
					OnHit(TileId, pressedHit);
					break;
				case WidgetPress.Move:
					OnMove(new DesktopWidget(TileId, endX, endY));
					break;
			}
		}

		internal void OnMouseMove(object sender, MouseEventArgs e)
		{
			System.Windows.Point position = e.GetPosition(WidgetWindow);
			if (ResizeStart.HasValue)
			{
				if (e.LeftButton == MouseButtonState.Pressed)
				{
					UpdateResize();
				}
				else
				{
					EndResize();
				}
				return;
			}
			if (TodoScrollBounds.HasValue)
			{
				if (e.LeftButton == MouseButtonState.Pressed)
				{
					UpdateTodoScroll(position);
				}
				else
				{
					EndTodoScroll();
				}
				return;
			}
			Window window = WidgetWindow;
			Cursor cursor;
			if (global::Glimbar.Core.Widgets.Data.WidgetPressGesture.Invert(IslandWindowHost.WidgetsLocked) && IslandWindowHost.IsNearWidgetResizeCorner(WidgetWindow, position))
			{
				cursor = Cursors.SizeNWSE;
			}
			else
			{
				cursor = ((IslandWindowHost.HitTestTile(TileId, position).Kind != IslandHit.None) ? Cursors.Hand : Cursors.Arrow);
			}
			window.Cursor = cursor;
			if (e.LeftButton == MouseButtonState.Released)
			{
				WidgetPositionChanged?.Invoke(TileId, (position.X, position.Y));
			}
		}

		internal void OnMouseLeave(object sender, MouseEventArgs e)
		{
			WidgetPositionChanged?.Invoke(TileId, null);
		}

		internal void OnRemoveClick()
		{
			OnRemoveFromDesktop(TileId);
		}

		internal void OnMouseRightButtonUp(object sender, MouseButtonEventArgs e)
		{
			if (e.ChangedButton != MouseButton.Right)
			{
				return;
			}
			e.Handled = true;
			ShowMenu();
		}

		internal void ResizeBySteps(int resizeSteps)
		{
			OnResizeBySteps(TileId, resizeSteps);
		}

		internal void EditWidgetText()
		{
			OnHit(TileId, new Hit(IslandHit.TextWidgetEdit));
		}

		private void ShowMenu()
		{
			AppSettings settings = GetWidgetMenuSettings();
			string? style = Kind == "Clock" ? IslandWindowHost.ClockStyle : null;
			List<TrayMenuItem> items = IslandWindowHost.BuildWidgetMenuItems(Kind, IsTodoWidget, IslandWindowHost.WidgetsLocked, style);
			IslandWindowHost.ShowTrayMenu(settings, items, command => RunCommand(command, null),
				onCommandAtItem: (command, row) => RunCommand(command, row));
		}

		private void RunCommand(int command, PixelRect? row)
		{
			switch (command)
			{
				case IslandWindowHost.WidgetMenuEditText:
					EditWidgetText();
					break;
				case IslandWindowHost.WidgetMenuBigger:
					ResizeBySteps(1);
					break;
				case IslandWindowHost.WidgetMenuSmaller:
					ResizeBySteps(-1);
					break;
				case IslandWindowHost.WidgetMenuColour:
					IslandWindowHost.ShowColorPickerFlyout(OnPickColor);
					break;
				case IslandWindowHost.WidgetMenuStyle:
					if (row is { } opener)
					{
						ShowStyleSubmenu(opener);
					}
					break;
				case IslandWindowHost.WidgetMenuLock:
					OnLockChanged(!IslandWindowHost.WidgetsLocked);
					break;
				case IslandWindowHost.WidgetMenuSettings:
					OnHit(TileId, new Hit(IslandHit.WidgetSettings));
					break;
				case IslandWindowHost.WidgetMenuRemove:
					OnRemoveClick();
					break;
			}
		}

		private void ShowStyleSubmenu(PixelRect opener)
		{
			List<TrayMenuItem> items = IslandWindowHost.BuildWidgetStyleMenuItems(IslandWindowHost.DayClockStyle);
			IslandWindowHost.ShowTrayMenu(GetWidgetMenuSettings(), items, command =>
			{
				if (command >= 1 && command <= DatePartFormatter.StylePresets.Count)
				{
					OnRestyle(DatePartFormatter.StylePresets[command - 1].Key);
				}
			}, submenuOf: opener);
		}

		private static AppSettings GetWidgetMenuSettings()
		{
			return _settingsContextSnapshot?.Item1 ?? _pushedSettings ?? new AppSettings();
		}
	}
}
