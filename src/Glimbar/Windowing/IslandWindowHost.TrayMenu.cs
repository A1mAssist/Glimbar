using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Glimbar.App;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	internal static void ShowTrayMenu(AppSettings settings, IReadOnlyList<TrayMenuItem> items, Action<int> onCommand,
		Action? closed = null, (int Left, int Top, int Right, int Bottom)? clearOf = null, PixelPoint? anchorPoint = null,
		Action<int, Glimbar.Core.Clipboard.PixelRect>? onCommandAtItem = null, Action? dismissed = null,
		Glimbar.Core.Clipboard.PixelRect? submenuOf = null)
	{
		ApplyThemeSettings(settings);
		bool animate = !SettingValueCoercion.CoerceBool(settings.ReduceMotion, AccessibilitySettings.AreAnimationsDisabled());
		Window trayWindow = new Window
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
		PixelPoint cursor;
		if (anchorPoint is { } requestedAnchor)
		{
			cursor = requestedAnchor;
		}
		else if (!Win32NativeApi.GetCursorPos(out cursor))
		{
			cursor = default;
		}
		var maxContentSize = GetPopupMaxContentSize(cursor, _uiScale);
		StackPanel stackPanel = new StackPanel
		{
			MinWidth = Math.Min(196.0, maxContentSize.Width),
			MaxWidth = maxContentSize.Width,
			Margin = new Thickness(5.0)
		};
		var menuContent = new ScrollViewer
		{
			Content = stackPanel,
			MaxWidth = maxContentSize.Width,
			MaxHeight = maxContentSize.Height,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
			CanContentScroll = true
		};
		bool selectionMade = false;
		foreach (TrayMenuItem item in items)
		{
			if (item.IsSeparator)
			{
				stackPanel.Children.Add(new Border
				{
					Height = 1.0,
					Margin = new Thickness(10.0, 5.0, 10.0, 5.0),
					Background = _rowSelectedBackgroundBrush
				});
				continue;
			}
			stackPanel.Children.Add(CreateTrayMenuItem(item, animate, (command, row) =>
			{
				if (!selectionMade)
				{
					selectionMade = true;
					var bounds = GetElementScreenBounds(row);
					var rowRect = new Glimbar.Core.Clipboard.PixelRect(bounds.Left, bounds.Top,
						bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
					trayWindow.Close();
					if (onCommandAtItem is not null)
						onCommandAtItem(command, rowRect);
					else
						onCommand(command);
				}
			}));
		}
		Border border = new Border
		{
			Child = menuContent
		};
		border.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
		trayWindow.Width = Math.Ceiling(border.DesiredSize.Width);
		trayWindow.Height = Math.Ceiling(border.DesiredSize.Height);
		ConfigureDialogWindow(trayWindow, border, 12.0, false, false, false);
		trayWindow.SourceInitialized += delegate
		{
			SetToolWindowStyles(trayWindow);
			SetWindowDarkMode(trayWindow, false);
			ForceSoftwareRendering(trayWindow);
			WindowBackdrop.Reattach(trayWindow);
		};
		trayWindow.Closed += delegate
		{
			bool wasSelected = selectionMade;
			selectionMade = true;
			closed?.Invoke();
			if (!wasSelected)
				dismissed?.Invoke();
		};
		trayWindow.Show();
		TrackPopupDismiss(trayWindow);
		var placement = submenuOf is { } parentRow
			? ComputePopupPlacementForSubmenu(trayWindow, parentRow)
			: ComputePopupPlacementForPoint(trayWindow, cursor, clearOf);
		ShowPopupAt(trayWindow, border, placement, animate);
	}

	private static void SetToolWindowStyles(Window window)
	{
		nint handle = new WindowInteropHelper(window).Handle;
		long extendedStyle = Win32NativeApi.GetWindowLongPtr(handle, -20);
		Win32NativeApi.SetWindowLongPtr(handle, -20, (nint)(extendedStyle | 0x80 | 0x8000000));
		HwndSource.FromHwnd(handle)?.AddHook(delegate (nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
		{
			if (message != 33)
			{
				return 0;
			}
			handled = true;
			return 3;
		});
	}

	private static Border CreateTrayMenuItem(TrayMenuItem item, bool animate, Action<int, FrameworkElement> onCommand)
	{
		var hover = _rowHoverBackgroundBrush is SolidColorBrush brush ? brush.Color : Colors.Transparent;
		var idle = Color.FromArgb(0, hover.R, hover.G, hover.B);
		Border? row = null;
		var menuButton = new HoverTextChip
		{
			AnimateHover = animate,
			OnCommand = command => onCommand(command, row!),
			TextOffset = new TranslateTransform(),
			HoverColor = hover,
			IdleColor = idle,
			BackgroundBrush = new SolidColorBrush(idle)
		};
		TextBlock textBlock = new TextBlock
		{
			Text = item.Text,
			FontFamily = _bodyFontFamily,
			FontSize = 13.0,
			Foreground = (item.Enabled ? _primaryTextBrush : _secondaryTextBrush),
			TextTrimming = TextTrimming.CharacterEllipsis,
			RenderTransform = menuButton.TextOffset
		};
		TextOptions.SetTextFormattingMode(textBlock, TextFormattingMode.Ideal);
		row = new Border
		{
			CornerRadius = new CornerRadius(7.0),
			Padding = new Thickness(12.0, 7.0, 12.0, 7.0),
			Background = menuButton.BackgroundBrush,
			Child = textBlock,
			Cursor = (item.Enabled ? Cursors.Hand : Cursors.Arrow)
		};
		if (!item.Enabled)
		{
			return row;
		}
		menuButton.CommandId = item.Id;
		row.MouseEnter += menuButton.OnMouseEnter;
		row.MouseLeave += menuButton.OnMouseLeave;
		row.MouseLeftButtonUp += menuButton.OnChipClick;
		return row;
	}
}
