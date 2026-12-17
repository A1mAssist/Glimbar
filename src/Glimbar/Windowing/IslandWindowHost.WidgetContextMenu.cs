using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Interop;
using Glimbar.Rendering;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed class WidgetContextMenu
	{
		private sealed class DragSession
		{
			public PixelPoint StartCursor;
			public NativeRect StartBounds;
			public bool Exceeded;
			public bool HasPosition;
			public WidgetRect CurrentBounds;
			public WidgetSnapState SnapState = WidgetSnapState.None;
			public nint Monitor;
		}

		private sealed class ResizeSession
		{
			public PixelPoint StartCursor;
			public NativeRect StartBounds;
			public NativeRect WorkArea;
			public int StartSize;
			public double MonitorScale = 1.0;
			public (int X, int Y) LastDelta = (int.MinValue, int.MinValue);
		}

		public bool IsScrollableWidget;

		public int PendingWheelDelta;

		public required Action<string, int> OnResizeBySteps;

		public required string TileId;

		public required string Kind;

		public required Action<string, int> OnWheelSteps;

		public required Window WidgetWindow;

		public bool IsStandaloneWidget;

		public SKRect? ScrollBounds;

		public IslandHit ScrollHit;

		public int LastScrollPermille;

		public required Action<string, Hit> OnHit;

		public required Action<string, ResizeDrag> OnResizeDrag;

		public required Action<DesktopWidget> OnMove;

		public required Action<string> OnRemoveFromDesktop;

		public required Action<bool> OnLockChanged;

		public required Action<string> OnPickColor;

		public required Action<string> OnRestyle;

		public required Action<string> OnResetSize;

		public required Action<string> OnArrange;

		public DesktopWidget? CurrentWidget;

		public Border? GripVisual;

		public bool IsHovering;

		public bool IsResizing;

		public bool IsDragging;

		private bool _overGrip;

		public double GripScale = 1.0;

		private Hit? _pressedHit;
		private DragSession? _drag;
		private ResizeSession? _resize;
		private WidgetDragOverlay? _overlay;
		private DispatcherTimer? _gestureTimer;
		private bool _releasingCapture;

		internal void UpdateWidgetState(DesktopWidget widget)
		{
			CurrentWidget = widget;
		}

		internal void AttachGripVisual(Border grip)
		{
			GripVisual = grip;
			ApplyChrome();
		}

		internal void SetRenderDpiScale(double scale)
		{
			if (scale > 0.1)
				GripScale = scale;
		}

		internal WidgetSurfaceChrome GetSurfaceChrome() =>
			new(!IslandWindowHost.WidgetsLocked, IsResizing, GripScale);

		internal void ApplyChrome()
		{
			if (GripVisual != null)
			{
				bool visible = !IslandWindowHost.WidgetsLocked;
				GripVisual.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
				if (visible)
				{
					bool active = IsResizing;
					GripVisual.Opacity = active ? 1.0 : (_overGrip ? 1.0 : (IsHovering ? 0.86 : 0.72));
					GripVisual.Background = active
						? CreateArgbBrush(8, 29, 54, 236)
						: CreateArgbBrush(22, 24, 29, 192);
					GripVisual.BorderBrush = active ? _accentBrush : CreateArgbBrush(255, 255, 255, 84);
					if (GripVisual.Child is Canvas canvas)
					{
						foreach (UIElement child in canvas.Children)
						{
							if (child is Line line)
								line.Stroke = active ? _accentBrush : Brushes.White;
						}
					}
				}
			}
			if (IsStandaloneWidget)
			{
				nint handle = new WindowInteropHelper(WidgetWindow).Handle;
				if (handle != 0 && _widgetSurfaces.TryGetValue(WidgetWindow, out LayeredWidgetSurface? surface))
					surface.SetChrome(handle, GetSurfaceChrome());
			}
		}

		internal void CommitMovedPosition(double x, double y)
		{
			if (CurrentWidget is { } widget)
			{
				if (Math.Abs(widget.X - x) <= 0.5 && Math.Abs(widget.Y - y) <= 0.5)
					return;
				CurrentWidget = widget with { X = x, Y = y };
				OnMove(CurrentWidget);
				return;
			}
			OnMove(new DesktopWidget(TileId, x, y));
		}

		internal void OnSourceInitialized(object? _, EventArgs e)
		{
			IslandWindowHost.SetClickThrough(WidgetWindow, false);
			IslandWindowHost.EnableSoftwareRendering(WidgetWindow, IsStandaloneWidget);
			ApplyChrome();
		}

		internal void OnWindowClosed(object? _, EventArgs e)
		{
			StopGestureTimer();
			_overlay?.Dispose();
			_overlay = null;
			_drag = null;
			_resize = null;
			_pressedHit = null;
			if (_widgetSurfaces.Remove(WidgetWindow, out LayeredWidgetSurface? value))
				value.Dispose();
			_widgetContexts.Remove(TileId);
			if (ReferenceEquals(_draggingWidgetWindow, WidgetWindow))
				_draggingWidgetWindow = null;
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

		internal void OnMouseWheel(object sender, MouseWheelEventArgs e)
		{
			bool canResize = !IsScrollableWidget || Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
			if (!WidgetPressGesture.CanClick(IslandWindowHost.WidgetsLocked, canResize))
			{
				PendingWheelDelta = 0;
				return;
			}
			PendingWheelDelta += e.Delta;
			int wheelSteps = PendingWheelDelta / 120;
			if (wheelSteps != 0)
			{
				PendingWheelDelta -= wheelSteps * 120;
				if (canResize & IsScrollableWidget)
					OnResizeBySteps(TileId, wheelSteps);
				else
					OnWheelSteps(TileId, wheelSteps);
			}
		}

		internal void UpdateWidgetScroll(Point pointerPosition)
		{
			if (!ScrollBounds.HasValue)
				return;
			SKRect valueOrDefault = ScrollBounds.GetValueOrDefault();
			if (valueOrDefault.Height <= 0f)
				return;
			int scrollPermille = (int)Math.Round(Math.Clamp(
				(pointerPosition.Y - valueOrDefault.Top) / valueOrDefault.Height, 0.0, 1.0) * 1000.0);
			if (scrollPermille != LastScrollPermille)
			{
				LastScrollPermille = scrollPermille;
				OnHit(TileId, new Hit(ScrollHit, scrollPermille));
			}
		}

		private int ResolveCurrentSize()
		{
			WidgetTiles display = ResolveDisplayTile();
			return WidgetSizeRules.ResolveSize(display, CurrentWidget?.Size, GetWidgetMenuSettings().DayClockSize);
		}

		private WidgetTiles ResolveDisplayTile()
		{
			if (!Enum.TryParse<WidgetTiles>(Kind, out WidgetTiles tile))
				return WidgetTiles.None;
			return WidgetTypeRules.ForDisplay(tile, IslandWindowHost.ClockStyle);
		}

		private void BeginResize()
		{
			nint handle = new WindowInteropHelper(WidgetWindow).Handle;
			if (handle == 0 || !Win32NativeApi.GetWindowRect(handle, out NativeRect windowBounds) ||
				!Win32NativeApi.GetCursorPos(out PixelPoint cursorPosition))
				return;
			nint monitor = Win32NativeApi.MonitorFromWindow(handle, Win32NativeApi.MonitorDefaultToNearest);
			if (!TryGetMonitorWorkAreaDip(monitor, out _, out NativeRect workArea))
				workArea = windowBounds;
			_resize = new ResizeSession
			{
				StartCursor = cursorPosition,
				StartBounds = windowBounds,
				WorkArea = workArea,
				StartSize = ResolveCurrentSize(),
				MonitorScale = GetMonitorDpiScale(monitor)
			};
			GripScale = _resize.MonitorScale;
			IsResizing = true;
			_overlay = new WidgetDragOverlay();
			WidgetWindow.Cursor = Cursors.SizeNWSE;
			WidgetWindow.CaptureMouse();
			StartGestureTimer();
			OnResizeDrag(TileId, new ResizeDrag(windowBounds.Width, windowBounds.Height, 0.0, 0.0, true));
			ApplyChrome();
		}

		private void UpdateResize()
		{
			if (_resize is not { } resize || !Win32NativeApi.GetCursorPos(out PixelPoint cursorPosition))
				return;
			var resizeDelta = (X: cursorPosition.X - resize.StartCursor.X, Y: cursorPosition.Y - resize.StartCursor.Y);
			if (resizeDelta == resize.LastDelta)
				return;
			resize.LastDelta = resizeDelta;
			bool snap = !IsAltDown();
			OnResizeDrag(TileId, new ResizeDrag(resize.StartBounds.Width, resize.StartBounds.Height,
				resizeDelta.X, resizeDelta.Y, false, snap));
			WidgetTiles display = ResolveDisplayTile();
			int size = WidgetSizeRules.ScaleSizeByDelta(display, resize.StartSize, resize.StartBounds.Width,
				resize.StartBounds.Height, resizeDelta.X, resizeDelta.Y, snap);
			double ratio = Math.Max(0.05, size / (double)Math.Max(1, resize.StartSize));
			int estimatedWidth = Math.Max(1, (int)Math.Round(resize.StartBounds.Width * ratio));
			int estimatedHeight = Math.Max(1, (int)Math.Round(resize.StartBounds.Height * ratio));
			var badgeBounds = new NativeRect
			{
				Left = resize.StartBounds.Left,
				Top = resize.StartBounds.Top,
				Right = resize.StartBounds.Left + estimatedWidth,
				Bottom = resize.StartBounds.Top + estimatedHeight
			};
			_overlay ??= new WidgetDragOverlay();
			_overlay.ShowSizeBadge(resize.WorkArea, badgeBounds, size, resize.MonitorScale);
		}

		private void EndResize(bool cancel)
		{
			if (_resize is not { } resize)
				return;
			if (cancel)
			{
				OnResizeDrag(TileId, new ResizeDrag(resize.StartBounds.Width, resize.StartBounds.Height,
					0.0, 0.0, false, false));
			}
			else
			{
				UpdateResize();
			}
			_resize = null;
			IsResizing = false;
			_overlay?.Dispose();
			_overlay = null;
			ReleaseWidgetCapture();
			StopGestureTimerIfIdle();
			IslandWindowHost.KeepWindowTopmost(WidgetWindow);
			ApplyChrome();
			if (!cancel)
			{
				GetUiDispatcher().BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
				{
					if (WidgetWindow.IsLoaded)
						ConstrainWidgetWindow(TileId, WidgetWindow, commit: true);
				}));
			}
		}

		private void BeginDragSession()
		{
			nint handle = new WindowInteropHelper(WidgetWindow).Handle;
			if (handle == 0 || !Win32NativeApi.GetWindowRect(handle, out NativeRect bounds) ||
				!Win32NativeApi.GetCursorPos(out PixelPoint cursor))
				return;
			_drag = new DragSession { StartCursor = cursor, StartBounds = bounds };
			WidgetWindow.CaptureMouse();
			StartGestureTimer();
		}

		private void UpdateDragPointer()
		{
			if (_drag is not { } drag || !Win32NativeApi.GetCursorPos(out PixelPoint cursor))
				return;
			int dx = cursor.X - drag.StartCursor.X;
			int dy = cursor.Y - drag.StartCursor.Y;
			double systemScale = GetSystemDpiScaleValue();
			if (!drag.Exceeded)
			{
				double thresholdX = SystemParameters.MinimumHorizontalDragDistance * systemScale;
				double thresholdY = SystemParameters.MinimumVerticalDragDistance * systemScale;
				if (Math.Abs(dx) <= thresholdX && Math.Abs(dy) <= thresholdY)
					return;
				drag.Exceeded = true;
				_pressedHit = null;
				IsDragging = true;
				_draggingWidgetWindow = WidgetWindow;
				_overlay = new WidgetDragOverlay();
				WidgetWindow.Cursor = Cursors.SizeAll;
				ApplyChrome();
			}

			nint handle = new WindowInteropHelper(WidgetWindow).Handle;
			if (handle == 0 || !Win32NativeApi.GetWindowRect(handle, out NativeRect currentBounds))
				return;
			nint monitor = Win32NativeApi.MonitorFromPoint(cursor, Win32NativeApi.MonitorDefaultToNearest);
			if (!TryGetMonitorWorkAreaDip(monitor, out WidgetRect workAreaDip, out NativeRect workAreaPx))
				return;
			if (drag.Monitor != monitor)
			{
				drag.Monitor = monitor;
				drag.SnapState = WidgetSnapState.None;
			}

			double widthDip = currentBounds.Width / systemScale;
			double heightDip = currentBounds.Height / systemScale;
			double rawLeft = drag.StartBounds.Left / systemScale + dx / systemScale;
			double rawTop = drag.StartBounds.Top / systemScale + dy / systemScale;
			var others = new List<WidgetRect>();
			foreach (var (tile, window) in _widgetWindows)
			{
				if (tile == TileId || ReferenceEquals(window, WidgetWindow))
					continue;
				nint otherHandle = new WindowInteropHelper(window).Handle;
				if (otherHandle == 0 || !Win32NativeApi.GetWindowRect(otherHandle, out NativeRect bounds))
					continue;
				if (Win32NativeApi.MonitorFromWindow(otherHandle, Win32NativeApi.MonitorDefaultToNearest) != monitor)
					continue;
				others.Add(new WidgetRect(bounds.Left / systemScale, bounds.Top / systemScale,
					bounds.Width / systemScale, bounds.Height / systemScale));
			}

			double monitorScale = GetMonitorDpiScale(monitor);
			double uiScale = monitorScale / systemScale;
			bool snap = !IsAltDown();
			WidgetSnapResult result = WidgetSnapEngine.SnapMove(
				new WidgetRect(rawLeft, rawTop, widthDip, heightDip), workAreaDip, others, snap,
				threshold: WidgetSnapEngine.DefaultThreshold * uiScale,
				releaseThreshold: WidgetSnapEngine.DefaultReleaseThreshold * uiScale,
				gap: WidgetSnapEngine.DefaultGap * uiScale,
				previous: drag.SnapState);
			MoveWindowToPixels(WidgetWindow, result.Bounds.Left, result.Bounds.Top);
			drag.SnapState = result.State;
			drag.CurrentBounds = result.Bounds;
			drag.HasPosition = true;
			_overlay?.ShowGuides(workAreaPx,
				result.GuideX is double guideX ? guideX * systemScale : null,
				result.GuideY is double guideY ? guideY * systemScale : null,
				monitorScale);
		}

		private void CancelDrag()
		{
			if (_drag is not { } drag)
				return;
			if (drag.Exceeded)
			{
				nint handle = new WindowInteropHelper(WidgetWindow).Handle;
				if (handle != 0)
				{
					Win32NativeApi.SetWindowPos(handle, 0, drag.StartBounds.Left, drag.StartBounds.Top,
						drag.StartBounds.Width, drag.StartBounds.Height, 0x0004 | 0x0010);
				}
			}
			EndDrag(commit: false, null);
		}

		private void EndDrag(bool commit, Point? releasePoint)
		{
			if (_drag is not { } drag)
				return;
			if (drag.Exceeded && commit)
				UpdateDragPointer();
			bool moved = drag.Exceeded && drag.HasPosition;
			Hit? pressedHit = _pressedHit;
			var movedTo = drag.CurrentBounds;
			_drag = null;
			_pressedHit = null;
			_draggingWidgetWindow = null;
			IsDragging = false;
			_overlay?.Dispose();
			_overlay = null;
			WidgetWindow.Cursor = Cursors.Arrow;
			ReleaseWidgetCapture();
			StopGestureTimerIfIdle();
			IslandWindowHost.KeepWindowTopmost(WidgetWindow);
			if (moved && commit)
				CommitMovedPosition(movedTo.Left, movedTo.Top);
			else if (!drag.Exceeded && commit && releasePoint is Point point && pressedHit is { } hit &&
				hit.Kind != IslandHit.None && IslandWindowHost.HitTestTile(TileId, point) == hit)
				OnHit(TileId, hit);
			ApplyChrome();
		}

		private void EndWidgetScroll()
		{
			if (!ScrollBounds.HasValue)
				return;
			ScrollBounds = null;
			ScrollHit = IslandHit.None;
			LastScrollPermille = -1;
			ReleaseWidgetCapture();
			StopGestureTimerIfIdle();
		}

		private void ReleaseWidgetCapture()
		{
			if (!WidgetWindow.IsMouseCaptured)
				return;
			_releasingCapture = true;
			try
			{
				WidgetWindow.ReleaseMouseCapture();
			}
			finally
			{
				_releasingCapture = false;
			}
		}

		private void StartGestureTimer()
		{
			_gestureTimer ??= new DispatcherTimer(DispatcherPriority.Input, WidgetWindow.Dispatcher)
			{
				Interval = TimeSpan.FromMilliseconds(16)
			};
			if (_gestureTimer.Tag == null)
			{
				_gestureTimer.Tick += OnGestureTimerTick;
				_gestureTimer.Tag = true;
			}
			_gestureTimer.Start();
		}

		private void StopGestureTimerIfIdle()
		{
			if (_drag == null && _resize == null && !ScrollBounds.HasValue)
				StopGestureTimer();
		}

		private void StopGestureTimer()
		{
			_gestureTimer?.Stop();
		}

		private void OnGestureTimerTick(object? sender, EventArgs e)
		{
			bool primaryDown = (Win32NativeApi.GetAsyncKeyState(GetPrimaryMouseButtonKey()) & 0x8000) != 0;
			bool escapeDown = (Win32NativeApi.GetAsyncKeyState(0x1B) & 0x8000) != 0;
			if (escapeDown && (_drag != null || _resize != null))
			{
				if (_resize != null)
					EndResize(cancel: true);
				else
					CancelDrag();
				return;
			}
			if (_resize != null)
			{
				if (!primaryDown)
					EndResize(cancel: false);
				else
					UpdateResize();
				return;
			}
			if (_drag != null)
			{
				if (!primaryDown)
					EndDrag(commit: true, null);
				else
					UpdateDragPointer();
				return;
			}
			if (ScrollBounds.HasValue)
			{
				if (!primaryDown)
					EndWidgetScroll();
				return;
			}
			StopGestureTimer();
		}

		private static bool IsAltDown() => (Win32NativeApi.GetAsyncKeyState(0x12) & 0x8000) != 0;

		internal void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
		{
			if (IslandWindowHost.HitTestWidgetScroll(TileId, e.GetPosition(WidgetWindow),
				out IslandHit scrollHit, out SKRect scrollBounds))
			{
				ScrollHit = scrollHit;
				ScrollBounds = scrollBounds;
				WidgetWindow.CaptureMouse();
				StartGestureTimer();
				UpdateWidgetScroll(e.GetPosition(WidgetWindow));
				e.Handled = true;
				return;
			}
			if (!IslandWindowHost.WidgetsLocked && IslandWindowHost.IsNearWidgetResizeCorner(WidgetWindow, e.GetPosition(WidgetWindow)))
			{
				BeginResize();
				e.Handled = true;
				return;
			}
			Hit pressedHit = IslandWindowHost.HitTestTile(TileId, e.GetPosition(WidgetWindow));
			_pressedHit = pressedHit;
			if (IslandWindowHost.WidgetsLocked)
			{
				if (pressedHit.Kind != IslandHit.None)
					WidgetWindow.CaptureMouse();
				e.Handled = true;
				return;
			}
			BeginDragSession();
			e.Handled = true;
		}

		internal void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
		{
			if (_resize != null)
			{
				EndResize(cancel: false);
				e.Handled = true;
				return;
			}
			if (ScrollBounds.HasValue)
			{
				EndWidgetScroll();
				e.Handled = true;
				return;
			}
			if (_drag != null)
			{
				EndDrag(commit: true, e.GetPosition(WidgetWindow));
				e.Handled = true;
				return;
			}
			if (_pressedHit is { } hit)
			{
				_pressedHit = null;
				ReleaseWidgetCapture();
				if (hit.Kind != IslandHit.None && IslandWindowHost.HitTestTile(TileId, e.GetPosition(WidgetWindow)) == hit &&
					WidgetPressGesture.ResolveGesture(true, true, false, false) == WidgetPress.Click)
					OnHit(TileId, hit);
			}
		}

		internal void OnLostMouseCapture(object sender, MouseEventArgs e)
		{
			if (_releasingCapture)
				return;
			if (_resize != null)
			{
				EndResize(cancel: false);
				return;
			}
			if (_drag != null)
			{
				EndDrag(commit: true, null);
				return;
			}
			ScrollBounds = null;
			ScrollHit = IslandHit.None;
			LastScrollPermille = -1;
			_pressedHit = null;
			StopGestureTimerIfIdle();
		}

		internal void OnMouseMove(object sender, MouseEventArgs e)
		{
			Point position = e.GetPosition(WidgetWindow);
			if (_resize != null)
			{
				if (e.LeftButton == MouseButtonState.Pressed)
					UpdateResize();
				else
					EndResize(cancel: false);
				return;
			}
			if (ScrollBounds.HasValue)
			{
				if (e.LeftButton == MouseButtonState.Pressed)
					UpdateWidgetScroll(position);
				else
					EndWidgetScroll();
				return;
			}
			if (_drag != null)
			{
				if (e.LeftButton == MouseButtonState.Pressed)
					UpdateDragPointer();
				else
					EndDrag(commit: true, null);
				return;
			}
			bool overGrip = !IslandWindowHost.WidgetsLocked &&
				IslandWindowHost.IsNearWidgetResizeCorner(WidgetWindow, position);
			if (overGrip != _overGrip)
			{
				_overGrip = overGrip;
				ApplyChrome();
			}
			Cursor cursor = overGrip ? Cursors.SizeNWSE
				: (IslandWindowHost.HitTestTile(TileId, position).Kind != IslandHit.None ? Cursors.Hand : Cursors.Arrow);
			WidgetWindow.Cursor = cursor;
			if (e.LeftButton == MouseButtonState.Released)
				WidgetPositionChanged?.Invoke(TileId, (position.X, position.Y));
		}

		internal void OnMouseEnter(object sender, MouseEventArgs e)
		{
			IsHovering = true;
			ApplyChrome();
		}

		internal void OnMouseLeave(object sender, MouseEventArgs e)
		{
			IsHovering = false;
			_overGrip = false;
			ApplyChrome();
			WidgetPositionChanged?.Invoke(TileId, null);
		}

		internal void OnRemoveClick()
		{
			OnRemoveFromDesktop(TileId);
		}

		internal void OnMouseRightButtonUp(object sender, MouseButtonEventArgs e)
		{
			if (e.ChangedButton != MouseButton.Right)
				return;
			e.Handled = true;
			ShowMenu();
		}

		internal void ResizeBySteps(int resizeSteps)
		{
			if (!IslandWindowHost.WidgetsLocked)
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
			List<TrayMenuItem> items = IslandWindowHost.BuildWidgetMenuItems(Kind, IsScrollableWidget,
				IslandWindowHost.WidgetsLocked, style);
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
				case IslandWindowHost.WidgetMenuResetSize:
					if (!IslandWindowHost.WidgetsLocked)
						OnResetSize(TileId);
					break;
				case IslandWindowHost.WidgetMenuColour:
					IslandWindowHost.ShowColorPickerFlyout(OnPickColor);
					break;
				case IslandWindowHost.WidgetMenuStyle:
					if (row is { } opener)
						ShowStyleSubmenu(opener);
					break;
				case IslandWindowHost.WidgetMenuArrange:
					if (!IslandWindowHost.WidgetsLocked)
						OnArrange(TileId);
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
					OnRestyle(DatePartFormatter.StylePresets[command - 1].Key);
			}, submenuOf: opener);
		}

		private static AppSettings GetWidgetMenuSettings() =>
			_settingsContextSnapshot?.Item1 ?? _pushedSettings ?? new AppSettings();
	}
}
