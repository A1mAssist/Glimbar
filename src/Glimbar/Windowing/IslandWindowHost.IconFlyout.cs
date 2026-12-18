using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Glimbar.App;
using Glimbar.Configuration;
using Glimbar.Platform.Interop;
using Glimbar.Shell.Taskbar;
using Image = System.Windows.Controls.Image;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	internal static void ShowIconFlyout(AppSettings settings, IconFlyoutKind kind, IReadOnlyList<FlyoutIcon> icons, double scale, (int Left, int Top, int Right, int Bottom) bar, (int Left, int Top, int Right, int Bottom) opener, nint ownerHwnd, OpenTiming openTiming, Action<FlyoutPress> onPress, Action onClosed, Action<FlyoutDragEvent>? onDrag = null, Action<FlyoutHover>? onHover = null)
	{
		long startedAt = Environment.TickCount64;
		StallWatchdog watchdog = StallWatchdog.WatchOperation($"the {kind} pop-up");
		StallWatchdog.ApplyTestDelayOnce();
		Window? existingFlyout = _iconFlyoutWindow;
		if (existingFlyout != null)
		{
			bool sameKind = _iconFlyoutKind == kind;
			existingFlyout.Close();
			if (sameKind)
			{
				watchdog.Dispose();
				onClosed();
				return;
			}
		}
		if (icons.Count == 0)
		{
			watchdog.Dispose();
			onClosed();
			return;
		}
		ApplyThemeSettings(settings);
		bool animate = !SettingValueCoercion.CoerceBool(settings.ReduceMotion, AccessibilitySettings.AreAnimationsDisabled());
		Window flyout = new Window
		{
			Title = "Glimbar",
			ShowInTaskbar = false,
			ShowActivated = false,
			Topmost = true,
			WindowStartupLocation = WindowStartupLocation.Manual,
			Left = -10000.0,
			Top = -10000.0,
			FlowDirection = (GlimbarLocalization.CurrentLanguage.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight),
			FontFamily = _bodyFontFamily
		};
		double cellSize = ((kind == IconFlyoutKind.Apps) ? 46.0 : 36.0);
		UniformGrid iconGrid = new UniformGrid
		{
			Margin = new Thickness(6.0)
		};
		Dictionary<string, (Border Cell, FlyoutIcon Icon)> cells = new Dictionary<string, (Border, FlyoutIcon)>();
		IconFlyoutDrag? iconDrag = null;
		Border MakeButton(FlyoutIcon icon)
		{
			Border button = CreateFlyoutIconButton(icon, cellSize, scale, animate, onPress, onHover);
			if (iconDrag != null && button.Tag is FlyoutIconButton state) state.Drag = iconDrag;
			return button;
		}
		SyncFlyoutCells(iconGrid, cells, icons, MakeButton, scale);
		if (kind == IconFlyoutKind.TrayIcons && onDrag != null)
		{
			iconDrag = new IconFlyoutDrag(flyout, iconGrid, cells, onDrag, animate);
			foreach (var cell in cells.Values)
				if (cell.Cell.Tag is FlyoutIconButton state) state.Drag = iconDrag;
			_iconFlyoutDrag = iconDrag;
		}
		Border container = new Border
		{
			Child = iconGrid
		};
		container.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
		flyout.Width = Math.Ceiling(container.DesiredSize.Width);
		flyout.Height = Math.Ceiling(container.DesiredSize.Height);
		ConfigureDialogWindow(flyout, container, 12.0, false, false, false);
		flyout.SourceInitialized += delegate
		{
			SetToolWindowStyles(flyout);
			SetWindowDarkMode(flyout, false);
			ForceSoftwareRendering(flyout);
			WindowBackdrop.Reattach(flyout);
		};
		bool positioned = false;
		_iconFlyoutUpdated = (IReadOnlyList<FlyoutIcon> readOnlyList) =>
		{
			if (readOnlyList.Count == 0)
			{
				flyout.Close();
			}
			else
			{
				container.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
				double width = container.DesiredSize.Width;
				double height = container.DesiredSize.Height;
				iconDrag?.ResetForRebuild();
				if (iconDrag?.HasCapturedGesture == true)
					return;
				if (SyncFlyoutCells(iconGrid, cells, readOnlyList, MakeButton, scale))
				{
					container.InvalidateMeasure();
					container.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
					flyout.Width = Math.Max(1.0, flyout.Width + Math.Ceiling(container.DesiredSize.Width) - Math.Ceiling(width));
					flyout.Height = Math.Max(1.0, flyout.Height + Math.Ceiling(container.DesiredSize.Height) - Math.Ceiling(height));
					container.InvalidateMeasure();
					if (positioned)
					{
						PopupPlacement? placement = ComputeFlyoutPlacement(flyout, bar, opener);
						if (placement.HasValue)
						{
							PopupPlacement valueOrDefault = placement.GetValueOrDefault();
							SetWindowBounds(flyout, valueOrDefault.Rect);
						}
					}
				}
			}
		};
		long shownAt = Environment.TickCount64;
		flyout.ContentRendered += delegate
		{
			watchdog.Dispose();
			long tickCount = Environment.TickCount64;
			long clickToRenderMs = tickCount - openTiming.Asked;
			if (clickToRenderMs > 400 || TaskbarActivator.LoopDebugEnabled)
			{
				AppLogger.Log($"Taskbar: the {kind} pop-up drawn {clickToRenderMs} ms after the click (to the loop {openTiming.Loop - openTiming.Asked} ms, waiting for the window thread {startedAt - openTiming.Loop} ms, made in {shownAt - startedAt} ms, shown and drawn in {tickCount - shownAt} ms){OpenTiming.FormatDuration(clickToRenderMs)}");
			}
			ReportSlowHover($"the {kind} pop-up", tickCount - shownAt);
		};
		flyout.Closed += delegate
		{
			watchdog.Dispose();
			AppLogger.Log($"Taskbar: the {kind} pop-up closed after {(double)(Environment.TickCount64 - shownAt) / 1000.0:0.0} s");
			if (_iconFlyoutWindow == flyout)
			{
				_iconFlyoutWindow = null;
				_iconFlyoutUpdated = null;
				_iconFlyoutMenuGuard = null;
				iconDrag?.Close();
				if (ReferenceEquals(_iconFlyoutDrag, iconDrag)) _iconFlyoutDrag = null;
			}
			onClosed();
		};
		_iconFlyoutWindow = flyout;
		_iconFlyoutKind = kind;
		_iconFlyoutMenuGuard = kind == IconFlyoutKind.TrayIcons ? new TrayMenuGuard() : null;
		flyout.Show();
		TrackPopupDismiss(flyout, opener, ownerHwnd, kind == IconFlyoutKind.TrayIcons,
			keepForForeground: _iconFlyoutMenuGuard is { } menuGuard ? menuGuard.Poll : null,
			suspendDismiss: () => _iconFlyoutDrag?.IsActive == true);
		ShowPopupAt(flyout, container, ComputeFlyoutPlacement(flyout, bar, opener), animate, () =>
		{
			positioned = true;
			AppLogger.Log($"Taskbar: the {kind} pop-up is up, {cells.Count} icon(s), {flyout.ActualWidth:0}x{flyout.ActualHeight:0} at {flyout.Left:0},{flyout.Top:0}");
			if (cells.Count != icons.Count)
			{
				PopupPlacement? placement = ComputeFlyoutPlacement(flyout, bar, opener);
				if (placement.HasValue)
				{
					PopupPlacement valueOrDefault = placement.GetValueOrDefault();
					SetWindowBounds(flyout, valueOrDefault.Rect);
				}
			}
		});
	}

	internal static void UpdateIconFlyout(IconFlyoutKind kind, IReadOnlyList<FlyoutIcon> icons)
	{
		if (_iconFlyoutWindow != null && _iconFlyoutKind == kind)
		{
			_iconFlyoutUpdated?.Invoke(icons);
		}
	}

	// Runs before a tray icon inside the overflow panel receives its click. The icon
	// identifies its owner at click time because one overflow panel holds icons from
	// several processes and architectures.
	internal static void ArmTrayIconMenuGuard(int processId)
	{
		_iconFlyoutMenuGuard?.Arm(processId);
	}

	internal static void DisarmTrayIconMenuGuard()
	{
		_iconFlyoutMenuGuard?.Reset();
	}

	private static bool SyncFlyoutCells(UniformGrid grid, Dictionary<string, (Border Cell, FlyoutIcon Icon)> cells, IReadOnlyList<FlyoutIcon> icons, Func<FlyoutIcon, Border> createCell, double cellSize)
	{
		List<(string, Border, FlyoutIcon)> orderedCells = new List<(string, Border, FlyoutIcon)>(icons.Count);
		foreach (FlyoutIcon icon in icons)
		{
			if (orderedCells.Any(((string Key, Border Cell, FlyoutIcon Icon) tuple) => tuple.Key == icon.Key))
			{
				continue;
			}
			if (!cells.TryGetValue(icon.Key, out (Border, FlyoutIcon) value))
			{
				orderedCells.Add((icon.Key, createCell(icon), icon));
				continue;
			}
			if (!value.Item2.MatchesVisuals(icon))
			{
				value.Item1.Child = CreateFlyoutIconCell(icon, cellSize);
				value.Item1.ToolTip = ((icon.Name.Length > 0) ? icon.Name : null);
			}
			orderedCells.Add((icon.Key, value.Item1, icon));
		}
		cells.Clear();
		foreach (var (key, cell, flyoutIcon) in orderedCells)
		{
			cells[key] = (cell, flyoutIcon);
		}
		if (grid.Children.Count == orderedCells.Count && orderedCells.Select(((string Key, Border Cell, FlyoutIcon Icon) tuple, int index) => grid.Children[index] == tuple.Cell).All((bool result) => result))
		{
			return false;
		}
		grid.Children.Clear();
		grid.Columns = Math.Min(5, orderedCells.Count);
		foreach (var (_, cell, _) in orderedCells)
		{
			grid.Children.Add(cell);
		}
		return true;
	}

	internal static void CloseIconFlyout()
	{
		_iconFlyoutWindow?.Close();
	}

	private static Grid CreateFlyoutIconCell(FlyoutIcon icon, double size)
	{
		Grid grid = new Grid();
		grid.Children.Add(CreateFlyoutIconGlyph(icon, size));
		if (icon.Running)
		{
			grid.Children.Add(new Border
			{
				Width = 6.0,
				Height = 3.0,
				CornerRadius = new CornerRadius(1.5),
				Background = _secondaryTextBrush,
				VerticalAlignment = VerticalAlignment.Bottom,
				HorizontalAlignment = HorizontalAlignment.Center,
				Margin = new Thickness(0.0, 0.0, 0.0, 3.0)
			});
		}
		return grid;
	}

	private static Border CreateFlyoutIconButton(FlyoutIcon icon, double size, double glyphSize, bool isActive, Action<FlyoutPress> onPress, Action<FlyoutHover>? onHover)
	{
		var hover = _rowHoverBackgroundBrush is SolidColorBrush brush ? brush.Color : Colors.Transparent;
		var idle = Color.FromArgb(0, hover.R, hover.G, hover.B);
		var background = new SolidColorBrush(idle);
		var iconButton = new FlyoutIconButton
		{
			AnimateHover = isActive,
			OnPress = onPress,
			OnHover = onHover,
			Icon = icon,
			HoverColor = hover,
			IdleColor = idle,
			BackgroundBrush = background,
			ButtonBorder = new Border
			{
				Width = size,
				Height = size,
				CornerRadius = new CornerRadius(6.0),
				Background = background,
				Child = CreateFlyoutIconCell(icon, glyphSize),
				ToolTip = icon.Name.Length > 0 ? icon.Name : null
			}
		};
		iconButton.ButtonBorder.MouseEnter += iconButton.OnMouseEnter;
		iconButton.ButtonBorder.MouseLeave += iconButton.OnMouseLeave;
		iconButton.ButtonBorder.MouseDown += iconButton.OnMouseDown;
		iconButton.ButtonBorder.MouseUp += iconButton.OnMouseUp;
		iconButton.ButtonBorder.MouseMove += iconButton.OnMouseMove;
		iconButton.ButtonBorder.LostMouseCapture += iconButton.OnLostMouseCapture;
		iconButton.ButtonBorder.Tag = iconButton;
		return iconButton.ButtonBorder;
	}

	private static FrameworkElement CreateFlyoutIconGlyph(FlyoutIcon icon, double size)
	{
		byte[]? array = icon.Pixels;
		if (array == null || icon.Size <= 0)
		{
			return new Ellipse
			{
				Width = 6.0,
				Height = 6.0,
				Fill = _secondaryTextBrush,
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center
			};
		}
		double dpi = 96.0 * (double)icon.Size / size;
		BitmapSource bitmapSource = BitmapSource.Create(icon.Size, icon.Size, dpi, dpi, PixelFormats.Pbgra32, null, array, icon.Size * 4);
		bitmapSource.Freeze();
		bool darkText = _primaryTextBrush is SolidColorBrush { Color: var textColor } && textColor.R + textColor.G + textColor.B < 384;
		if (icon.Pale & darkText)
		{
			return new Rectangle
			{
				Width = size,
				Height = size,
				Fill = _primaryTextBrush,
				OpacityMask = new ImageBrush(bitmapSource)
				{
					Stretch = Stretch.Fill
				},
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center
			};
		}
		Image image = new Image
		{
			Source = bitmapSource,
			Width = size,
			Height = size,
			Stretch = Stretch.Fill,
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center
		};
		RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
		return image;
	}
}
