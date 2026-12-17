using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Shapes;
using Glimbar.App;
using Glimbar.Platform.Interop;
using Glimbar.Scene;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private const double TrayMenuCornerRadius = 12.0;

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
		double availableWidth = Math.Max(140.0, maxContentSize.Width - 2.0);
		double availableHeight = Math.Max(120.0, maxContentSize.Height - 2.0);
		bool selectionMade = false;
		Border border = CreateTrayMenuCard(items, animate, availableWidth, availableHeight, (command, row) =>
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
		});
		Size cardSize = MeasureTrayMenuCard(border);
		trayWindow.Width = cardSize.Width;
		trayWindow.Height = cardSize.Height;
		ConfigureDialogWindow(trayWindow, border, TrayMenuCornerRadius, false, false, false);
		WindowChrome? chrome = WindowChrome.GetWindowChrome(trayWindow);
		if (chrome != null)
		{
			// WindowChrome passes this value as the ellipse diameter to CreateRoundRectRgn.
			double menuScale = Math.Max(1.0, trayWindow.Width / cardSize.Width);
			chrome.CornerRadius = new CornerRadius(TrayMenuCornerRadius * 2.0 * menuScale);
		}
		trayWindow.SourceInitialized += delegate
		{
			SetToolWindowStyles(trayWindow);
			SetWindowDarkMode(trayWindow, false);
			UseCustomTrayMenuFrame(trayWindow);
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
		ShowPopupAt(trayWindow, border, placement, animate, showSystemBorder: false);
	}

	internal static Size MeasureTrayMenuCard(Border card)
	{
		if (card.Child is FrameworkElement content)
		{
			content.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
			double width = content.DesiredSize.Width + card.BorderThickness.Left + card.BorderThickness.Right;
			double height = content.DesiredSize.Height + card.BorderThickness.Top + card.BorderThickness.Bottom;
			return new Size(Math.Max(1.0, Math.Ceiling(width)), Math.Max(1.0, Math.Ceiling(height)));
		}
		card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
		return new Size(Math.Max(1.0, Math.Ceiling(card.DesiredSize.Width)),
			Math.Max(1.0, Math.Ceiling(card.DesiredSize.Height)));
	}

	private static void UseCustomTrayMenuFrame(Window window)
	{
		if (!UseNativeWindowFrame())
		{
			return;
		}
		nint handle = new WindowInteropHelper(window).Handle;
		int borderColor = unchecked((int)0xFFFFFFFE);
		DwmSetWindowAttribute(handle, 34, ref borderColor, 4);
		int cornerPreference = 1;
		DwmSetWindowAttribute(handle, 33, ref cornerPreference, 4);
	}

	private static void ShowSettingsMenu(FrameworkElement opener, IReadOnlyList<TrayMenuItem> items, Action<int> onCommand)
	{
		var bounds = GetElementScreenBounds(opener);
		ShowTrayMenu(_settingsContextSnapshot?.Item1 ?? _pushedSettings ?? new AppSettings(), items, onCommand,
			anchorPoint: new PixelPoint { X = bounds.Left, Y = bounds.Bottom });
	}

	internal static Border CreateTrayMenuCard(IReadOnlyList<TrayMenuItem> items, bool animate, double availableWidth,
		double availableHeight, Action<int, FrameworkElement> onCommand)
	{
		bool light = _lightSurface;
		// The card is a neutral surface lifted one step off the pill behind it. The accent stays on
		// the check mark and the hover bar, so a large tinted plate never fights the taskbar.
		Color surface = GetSurfaceColor();
		(Color Top, Color Bottom) plate = light
			? (Color.FromRgb(252, 252, 253), Color.FromRgb(244, 244, 246))
			: (Lift(surface, 0.08), Lift(surface, 0.04));
		Color ink = light ? Color.FromRgb(28, 28, 30) : Color.FromRgb(239, 237, 232);
		Color accent = (_highlightBrush as SolidColorBrush)?.Color ?? Color.FromRgb(195, 166, 255);
		Color accentInk = light
			? Color.FromArgb(255, (byte)(accent.R * 0.55), (byte)(accent.G * 0.48), (byte)(accent.B * 0.78))
			: accent;
		Color hoverColor = Color.FromArgb(light ? (byte)14 : (byte)18, ink.R, ink.G, ink.B);
		Color idleColor = Color.FromArgb(0, ink.R, ink.G, ink.B);
		var menuBackground = new LinearGradientBrush(plate.Top, plate.Bottom, new Point(0.0, 0.0), new Point(1.0, 1.0));
		menuBackground.Freeze();
		var menuBorder = new SolidColorBrush(Color.FromArgb(light ? (byte)38 : (byte)26, ink.R, ink.G, ink.B));
		menuBorder.Freeze();
		var separatorBrush = new SolidColorBrush(Color.FromArgb(light ? (byte)24 : (byte)20, ink.R, ink.G, ink.B));
		separatorBrush.Freeze();
		StackPanel stackPanel = new StackPanel
		{
			MinWidth = Math.Min(204.0, availableWidth),
			MaxWidth = availableWidth,
			Margin = new Thickness(6.0)
		};
		bool showCheckColumn = items.Any(item => !item.IsSeparator && (item.IsCheckable || item.Checked));
		foreach (TrayMenuItem item in items)
		{
			if (item.IsSeparator)
			{
				stackPanel.Children.Add(new Border
				{
					Height = 1.0,
					Margin = new Thickness(8.0, 5.0, 8.0, 5.0),
					Background = separatorBrush
				});
				continue;
			}
			stackPanel.Children.Add(CreateTrayMenuItem(item, animate, showCheckColumn, hoverColor, idleColor, accentInk, onCommand));
		}
		var menuContent = IslandWindowHost.WrapInWheelScrollViewer(stackPanel);
		menuContent.MaxWidth = availableWidth;
		menuContent.MaxHeight = availableHeight;
		return new Border
		{
			Child = menuContent,
			Background = menuBackground,
			BorderBrush = menuBorder,
			BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(TrayMenuCornerRadius),
			SnapsToDevicePixels = true
		};
	}

	// Blend the surface toward the ink colour so the card sits just above the pill it opens from.
	private static Color Lift(Color surface, double amount)
	{
		Color ink = Color.FromRgb(239, 237, 232);
		return Color.FromRgb(
			(byte)Math.Round(surface.R + (ink.R - surface.R) * amount),
			(byte)Math.Round(surface.G + (ink.G - surface.G) * amount),
			(byte)Math.Round(surface.B + (ink.B - surface.B) * amount));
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

	private static Border CreateTrayMenuItem(TrayMenuItem item, bool animate, bool showCheckColumn, Color hover, Color idle, Color accent,
		Action<int, FrameworkElement> onCommand)
	{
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
			Foreground = (item.Enabled ? _primaryTextBrush : _mutedTextBrush),
			TextTrimming = TextTrimming.CharacterEllipsis,
			RenderTransform = menuButton.TextOffset,
			VerticalAlignment = VerticalAlignment.Center
		};
		TextOptions.SetTextFormattingMode(textBlock, TextFormattingMode.Ideal);
		Rectangle accentBar = new Rectangle
		{
			Width = 2.5,
			Height = 14.0,
			RadiusX = 1.25,
			RadiusY = 1.25,
			Fill = new SolidColorBrush(accent),
			Opacity = 0.0,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Center,
			IsHitTestVisible = false
		};
		var content = new Grid();
		content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3.0) });
		content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6.0) });
		if (showCheckColumn)
		{
			content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16.0) });
			content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5.0) });
			FrameworkElement checkMark = CreateGlimbarIconShape(GlimbarIcon.Check, 12.0, new SolidColorBrush(accent), true);
			checkMark.Opacity = item.Checked ? 1.0 : 0.0;
			Grid.SetColumn(checkMark, 2);
			content.Children.Add(checkMark);
		}
		int textColumn = content.ColumnDefinitions.Count;
		content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
		Grid.SetColumn(accentBar, 0);
		Grid.SetColumn(textBlock, textColumn);
		content.Children.Add(accentBar);
		content.Children.Add(textBlock);
		if (item.HasSubmenu || item.Shortcut.Length > 0)
		{
			content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
			if (item.HasSubmenu)
			{
				GlimbarIcon arrow = GlimbarLocalization.CurrentLanguage.RightToLeft ? GlimbarIcon.ChevronLeft : GlimbarIcon.ChevronRight;
				FrameworkElement chevron = CreateGlimbarIconShape(arrow, 11.0, _mutedTextBrush);
				chevron.Margin = new Thickness(16.0, 0.0, 0.0, 0.0);
				chevron.VerticalAlignment = VerticalAlignment.Center;
				chevron.HorizontalAlignment = HorizontalAlignment.Right;
				Grid.SetColumn(chevron, textColumn + 1);
				content.Children.Add(chevron);
			}
			else
			{
				TextBlock shortcutBlock = new TextBlock
				{
					Text = item.Shortcut,
					FontFamily = _bodyFontFamily,
					FontSize = 11.5,
					Foreground = _mutedTextBrush,
					Margin = new Thickness(16.0, 0.0, 0.0, 0.0),
					VerticalAlignment = VerticalAlignment.Center,
					HorizontalAlignment = HorizontalAlignment.Right
				};
				TextOptions.SetTextFormattingMode(shortcutBlock, TextFormattingMode.Ideal);
				Grid.SetColumn(shortcutBlock, textColumn + 1);
				content.Children.Add(shortcutBlock);
			}
		}
		row = new Border
		{
			CornerRadius = new CornerRadius(8.0),
			Padding = new Thickness(6.0, 6.5, 12.0, 6.5),
			Background = menuButton.BackgroundBrush,
			Child = content,
			Cursor = (item.Enabled ? Cursors.Hand : Cursors.Arrow)
		};
		if (!item.Enabled)
		{
			return row;
		}
		menuButton.CommandId = item.Id;
		void SetAccent(bool hovered)
		{
			double target = hovered ? 1.0 : 0.0;
			if (!animate)
			{
				accentBar.BeginAnimation(UIElement.OpacityProperty, null);
				accentBar.Opacity = target;
				return;
			}
			Duration duration = hovered ? _hoverFadeInDuration : _hoverFadeOutDuration;
			var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
			accentBar.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(target, duration) { EasingFunction = easing });
		}
		row.MouseEnter += (sender, args) => { menuButton.OnMouseEnter(sender, args); SetAccent(true); };
		row.MouseLeave += (sender, args) => { menuButton.OnMouseLeave(sender, args); SetAccent(false); };
		row.MouseLeftButtonUp += menuButton.OnChipClick;
		return row;
	}
}
