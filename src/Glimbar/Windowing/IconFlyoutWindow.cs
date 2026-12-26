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

internal sealed class IconFlyoutWindow
{
	private readonly IPopupServices _services;
	private readonly PopupService _owner;
	private readonly IconFlyoutKind _kind;
	private readonly double _scale;
	private readonly double _cellSize;
	private readonly bool _animate;
	private readonly (int Left, int Top, int Right, int Bottom) _bar;
	private readonly (int Left, int Top, int Right, int Bottom) _opener;
	private readonly OpenTiming _openTiming;
	private readonly long _startedAt;
	private readonly long _shownAt;
	private readonly int _initialIconCount;
	private readonly StallWatchdog _watchdog;
	private readonly Action<FlyoutPress> _onPress;
	private readonly Action _onClosed;
	private readonly Action<FlyoutHover>? _onHover;
	private readonly Window _window;
	private readonly UniformGrid _grid;
	private readonly Dictionary<string, (Border Cell, FlyoutIcon Icon)> _cells = new();
	private readonly Border _container;
	private IconFlyoutDrag? _drag;
	private TrayMenuGuard? _menuGuard;
	private IReadOnlyList<FlyoutIcon>? _pendingUpdate;
	private bool _positioned;

	internal IconFlyoutKind Kind => _kind;

	internal IconFlyoutWindow(IPopupServices services, PopupService owner, IconFlyoutKind kind, IReadOnlyList<FlyoutIcon> icons,
		double scale, (int Left, int Top, int Right, int Bottom) bar, (int Left, int Top, int Right, int Bottom) opener,
		bool animate, OpenTiming openTiming, long startedAt, StallWatchdog watchdog, Action<FlyoutPress> onPress,
		Action onClosed, Action<FlyoutDragEvent>? onDrag, Action<FlyoutHover>? onHover)
	{
		_services = services;
		_owner = owner;
		_kind = kind;
		_scale = scale;
		_animate = animate;
		_bar = bar;
		_opener = opener;
		_openTiming = openTiming;
		_startedAt = startedAt;
		_watchdog = watchdog;
		_onPress = onPress;
		_onClosed = onClosed;
		_onHover = onHover;
		_initialIconCount = icons.Count;
		_cellSize = ((kind == IconFlyoutKind.Apps) ? 46.0 : 36.0);
		_window = new Window
		{
			Title = "Glimbar",
			ShowInTaskbar = false,
			ShowActivated = false,
			Topmost = true,
			WindowStartupLocation = WindowStartupLocation.Manual,
			Left = -10000.0,
			Top = -10000.0,
			FlowDirection = (GlimbarLocalization.CurrentLanguage.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight),
			FontFamily = services.BodyFontFamily
		};
		_grid = new UniformGrid
		{
			Margin = new Thickness(6.0)
		};
		SyncFlyoutCells(_grid, _cells, icons, MakeButton, _scale);
		if (kind == IconFlyoutKind.TrayIcons && onDrag != null)
		{
			_drag = new IconFlyoutDrag(_services, _window, _grid, _cells, drag =>
			{
				onDrag(drag);
				if (drag.Phase is FlyoutDragPhase.End or FlyoutDragPhase.Cancel)
				{
					_window.Dispatcher.BeginInvoke(new Action(ApplyPendingUpdate));
				}
			}, animate);
			foreach (var cell in _cells.Values)
				if (cell.Cell.Tag is FlyoutIconButton state) state.Drag = _drag;
		}
		_container = new Border
		{
			Child = _grid
		};
		_container.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
		_window.Width = Math.Ceiling(_container.DesiredSize.Width);
		_window.Height = Math.Ceiling(_container.DesiredSize.Height);
		_services.ConfigureDialogWindow(_window, _container, 12.0, false, false, false, false);
		_window.SourceInitialized += delegate
		{
			PopupService.SetToolWindowStyles(_window);
			_owner.SetWindowDarkMode(_window, false);
			_owner.ForceSoftwareRendering(_window);
			WindowBackdrop.Reattach(_window);
		};
		_shownAt = Environment.TickCount64;
		_window.ContentRendered += delegate
		{
			_watchdog.Dispose();
			long tickCount = Environment.TickCount64;
			long clickToRenderMs = tickCount - _openTiming.Asked;
			if (clickToRenderMs > 400 || TaskbarActivator.LoopDebugEnabled)
			{
				AppLogger.Log($"Taskbar: the {_kind} pop-up drawn {clickToRenderMs} ms after the click (to the loop {_openTiming.Loop - _openTiming.Asked} ms, waiting for the window thread {_startedAt - _openTiming.Loop} ms, made in {_shownAt - _startedAt} ms, shown and drawn in {tickCount - _shownAt} ms){OpenTiming.FormatDuration(clickToRenderMs)}");
			}
			_services.ReportSlowHover($"the {_kind} pop-up", tickCount - _shownAt);
		};
		_window.Closed += delegate
		{
			_watchdog.Dispose();
			AppLogger.Log($"Taskbar: the {_kind} pop-up closed after {(double)(Environment.TickCount64 - _shownAt) / 1000.0:0.0} s");
			_menuGuard = null;
			_owner.OnIconFlyoutClosed(this);
			_onClosed();
		};
		_menuGuard = kind == IconFlyoutKind.TrayIcons ? new TrayMenuGuard() : null;
	}

	private Border MakeButton(FlyoutIcon icon)
	{
		Border button = CreateFlyoutIconButton(icon);
		if (_drag != null && button.Tag is FlyoutIconButton state) state.Drag = _drag;
		return button;
	}

	internal void Show(nint ownerHwnd)
	{
		_owner.SetIconFlyoutDrag(this, _drag);
		_window.Show();
		_owner.TrackPopupDismiss(_window, _opener, ownerHwnd, _kind == IconFlyoutKind.TrayIcons,
			keepForForeground: _menuGuard is { } menuGuard ? menuGuard.Poll : null,
			suspendDismiss: () => _drag?.IsActive == true);
		_owner.ShowPopupAt(_window, _container, PopupPlacementLogic.ComputeFlyoutPlacement(_window, _bar, _opener), _animate, () =>
		{
			_positioned = true;
			AppLogger.Log($"Taskbar: the {_kind} pop-up is up, {_cells.Count} icon(s), {_window.ActualWidth:0}x{_window.ActualHeight:0} at {_window.Left:0},{_window.Top:0}");
			if (_cells.Count != _initialIconCount)
			{
				PopupPlacement? placement = PopupPlacementLogic.ComputeFlyoutPlacement(_window, _bar, _opener);
				if (placement.HasValue)
				{
					PopupPlacement valueOrDefault = placement.GetValueOrDefault();
					_owner.SetWindowBounds(_window, valueOrDefault.Rect);
				}
			}
		});
	}

	internal void Update(IReadOnlyList<FlyoutIcon> icons)
	{
		if (_drag?.HasCapturedGesture == true)
		{
			_pendingUpdate = icons;
			return;
		}
		_pendingUpdate = null;
		if (icons.Count == 0)
		{
			_window.Close();
		}
		else
		{
			_container.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
			double width = _container.DesiredSize.Width;
			double height = _container.DesiredSize.Height;
			_drag?.ResetForRebuild();
			if (SyncFlyoutCells(_grid, _cells, icons, MakeButton, _scale))
			{
				_container.InvalidateMeasure();
				_container.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
				_window.Width = Math.Max(1.0, _window.Width + Math.Ceiling(_container.DesiredSize.Width) - Math.Ceiling(width));
				_window.Height = Math.Max(1.0, _window.Height + Math.Ceiling(_container.DesiredSize.Height) - Math.Ceiling(height));
				_container.InvalidateMeasure();
				if (_positioned)
				{
					PopupPlacement? placement = PopupPlacementLogic.ComputeFlyoutPlacement(_window, _bar, _opener);
					if (placement.HasValue)
					{
						PopupPlacement valueOrDefault = placement.GetValueOrDefault();
						_owner.SetWindowBounds(_window, valueOrDefault.Rect);
					}
				}
			}
		}
	}

	private void ApplyPendingUpdate()
	{
		if (_drag?.HasCapturedGesture == true || !_window.IsVisible)
		{
			if (!_window.IsVisible)
			{
				_pendingUpdate = null;
			}
			return;
		}
		IReadOnlyList<FlyoutIcon>? pending = _pendingUpdate;
		_pendingUpdate = null;
		if (pending != null)
		{
			Update(pending);
		}
	}

	internal void Close() => _window.Close();

	internal void ArmTrayIconMenuGuard(int processId) => _menuGuard?.Arm(processId);

	internal void DisarmTrayIconMenuGuard() => _menuGuard?.Reset();

	private bool SyncFlyoutCells(UniformGrid grid, Dictionary<string, (Border Cell, FlyoutIcon Icon)> cells, IReadOnlyList<FlyoutIcon> icons, Func<FlyoutIcon, Border> createCell, double cellSize)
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

	private Border CreateFlyoutIconButton(FlyoutIcon icon)
	{
		var hover = _services.RowHoverBackgroundBrush is SolidColorBrush brush ? brush.Color : Colors.Transparent;
		var idle = Color.FromArgb(0, hover.R, hover.G, hover.B);
		var background = new SolidColorBrush(idle);
		var iconButton = new FlyoutIconButton
		{
			AnimateHover = _animate,
			OnPress = _onPress,
			OnHover = _onHover,
			Icon = icon,
			HoverColor = hover,
			IdleColor = idle,
			BackgroundBrush = background,
			ButtonBorder = new Border
			{
				Width = _cellSize,
				Height = _cellSize,
				CornerRadius = new CornerRadius(6.0),
				Background = background,
				Child = CreateFlyoutIconCell(icon, _scale),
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

	private Grid CreateFlyoutIconCell(FlyoutIcon icon, double size)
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
				Background = _services.SecondaryTextBrush,
				VerticalAlignment = VerticalAlignment.Bottom,
				HorizontalAlignment = HorizontalAlignment.Center,
				Margin = new Thickness(0.0, 0.0, 0.0, 3.0)
			});
		}
		return grid;
	}

	private FrameworkElement CreateFlyoutIconGlyph(FlyoutIcon icon, double size)
	{
		byte[]? array = icon.Pixels;
		if (array == null || icon.Size <= 0)
		{
			return new Ellipse
			{
				Width = 6.0,
				Height = 6.0,
				Fill = _services.SecondaryTextBrush,
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center
			};
		}
		double dpi = 96.0 * (double)icon.Size / size;
		BitmapSource bitmapSource = BitmapSource.Create(icon.Size, icon.Size, dpi, dpi, PixelFormats.Pbgra32, null, array, icon.Size * 4);
		bitmapSource.Freeze();
		bool darkText = _services.PrimaryTextBrush is SolidColorBrush { Color: var textColor } && textColor.R + textColor.G + textColor.B < 384;
		if (icon.Pale & darkText)
		{
			return new Rectangle
			{
				Width = size,
				Height = size,
				Fill = _services.PrimaryTextBrush,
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
