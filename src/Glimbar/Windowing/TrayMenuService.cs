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

internal sealed class TrayMenuService
{
	private const double TrayMenuCornerRadius = 12.0;
	private static readonly Duration HoverFadeInDuration = TimeSpan.FromMilliseconds(110L);
	private static readonly Duration HoverFadeOutDuration = TimeSpan.FromMilliseconds(170L);
	private readonly ThemeService _theme;
	private readonly WindowChromeService _chrome;
	private readonly PopupService _popup;
	private readonly WindowControlFactory _controls;

	internal TrayMenuService(ThemeService theme, WindowChromeService chrome, PopupService popup, WindowControlFactory controls)
	{
		_theme = theme;
		_chrome = chrome;
		_popup = popup;
		_controls = controls;
	}

	internal void ShowTrayMenu(AppSettings settings, IReadOnlyList<TrayMenuItem> items, Action<int> onCommand,
		Action? closed = null, (int Left, int Top, int Right, int Bottom)? clearOf = null, PixelPoint? anchorPoint = null,
		Action<int, Glimbar.Core.Clipboard.PixelRect>? onCommandAtItem = null, Action? dismissed = null,
		Glimbar.Core.Clipboard.PixelRect? submenuOf = null)
	{
		_theme.ApplyThemeSettings(settings);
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
			FontFamily = _theme.BodyFontFamily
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
		var maxContentSize = PopupPlacementLogic.GetPopupMaxContentSize(cursor, _theme.UiScale);
		double availableWidth = Math.Max(140.0, maxContentSize.Width - 2.0);
		double availableHeight = Math.Max(120.0, maxContentSize.Height - 2.0);
		bool selectionMade = false;
		Border border = CreateTrayMenuCard(items, animate, availableWidth, availableHeight, (command, row) =>
		{
			if (!selectionMade)
			{
				selectionMade = true;
				var bounds = PopupPlacementLogic.GetElementScreenBounds(row);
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
		_chrome.ConfigureDialogWindow(trayWindow, border, TrayMenuCornerRadius, false, false, false);
		WindowChrome? chrome = WindowChrome.GetWindowChrome(trayWindow);
		if (chrome != null)
		{
			// WindowChrome passes this value as the ellipse diameter to CreateRoundRectRgn.
			double menuScale = Math.Max(1.0, trayWindow.Width / cardSize.Width);
			chrome.CornerRadius = new CornerRadius(TrayMenuCornerRadius * 2.0 * menuScale);
		}
		trayWindow.SourceInitialized += delegate
		{
			_popup.SetToolWindowStyles(trayWindow);
			_popup.SetWindowDarkMode(trayWindow, false);
			UseCustomTrayMenuFrame(trayWindow);
			_popup.ForceSoftwareRendering(trayWindow);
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
		_popup.TrackPopupDismiss(trayWindow);
		var placement = submenuOf is { } parentRow
			? PopupPlacementLogic.ComputePopupPlacementForSubmenu(trayWindow, parentRow)
			: PopupPlacementLogic.ComputePopupPlacementForPoint(trayWindow, cursor, clearOf);
		_popup.ShowPopupAt(trayWindow, border, placement, animate, showSystemBorder: false);
	}

	internal Size MeasureTrayMenuCard(Border card)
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

	private void UseCustomTrayMenuFrame(Window window)
	{
		if (!_chrome.UseNativeWindowFrame())
		{
			return;
		}
		nint handle = new WindowInteropHelper(window).Handle;
		int borderColor = unchecked((int)0xFFFFFFFE);
		WindowChromeService.SetDwmAttribute(handle, 34, ref borderColor, 4);
		int cornerPreference = 1;
		WindowChromeService.SetDwmAttribute(handle, 33, ref cornerPreference, 4);
	}

	internal void ShowSettingsMenu(AppSettings settings, FrameworkElement opener, IReadOnlyList<TrayMenuItem> items, Action<int> onCommand)
	{
		var bounds = PopupPlacementLogic.GetElementScreenBounds(opener);
		ShowTrayMenu(settings, items, onCommand,
			anchorPoint: new PixelPoint { X = bounds.Left, Y = bounds.Bottom });
	}

	internal Border CreateTrayMenuCard(IReadOnlyList<TrayMenuItem> items, bool animate, double availableWidth,
		double availableHeight, Action<int, FrameworkElement> onCommand)
	{
		bool light = _theme.LightSurface;
		// The card is a neutral surface lifted one step off the pill behind it. The accent stays on
		// the check mark and the hover bar, so a large tinted plate never fights the taskbar.
		Color surface = _theme.GetSurfaceColor();
		(Color Top, Color Bottom) plate = light
			? (Color.FromRgb(252, 252, 253), Color.FromRgb(244, 244, 246))
			: (Lift(surface, 0.08), Lift(surface, 0.04));
		Color ink = light ? Color.FromRgb(28, 28, 30) : Color.FromRgb(239, 237, 232);
		Color accent = (_theme.HighlightBrush as SolidColorBrush)?.Color ?? Color.FromRgb(195, 166, 255);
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
		var menuContent = _controls.WrapInWheelScrollViewer(stackPanel);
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

	private Border CreateTrayMenuItem(TrayMenuItem item, bool animate, bool showCheckColumn, Color hover, Color idle, Color accent,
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
			FontFamily = _theme.BodyFontFamily,
			FontSize = 13.0,
			Foreground = (item.Enabled ? _theme.PrimaryTextBrush : _theme.MutedTextBrush),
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
			FrameworkElement checkMark = _controls.CreateGlimbarIconShape(GlimbarIcon.Check, 12.0, new SolidColorBrush(accent), true);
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
				FrameworkElement chevron = _controls.CreateGlimbarIconShape(arrow, 11.0, _theme.MutedTextBrush);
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
					FontFamily = _theme.BodyFontFamily,
					FontSize = 11.5,
					Foreground = _theme.MutedTextBrush,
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
			Duration duration = hovered ? HoverFadeInDuration : HoverFadeOutDuration;
			var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
			accentBar.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(target, duration) { EasingFunction = easing });
		}
		row.MouseEnter += (sender, args) => { menuButton.OnMouseEnter(sender, args); SetAccent(true); };
		row.MouseLeave += (sender, args) => { menuButton.OnMouseLeave(sender, args); SetAccent(false); };
		row.MouseLeftButtonUp += menuButton.OnChipClick;
		return row;
	}

	private sealed class HoverTextChip
	{
		public Color HoverColor;
		public Color IdleColor;
		public bool AnimateHover;
		public required SolidColorBrush BackgroundBrush;
		public required TranslateTransform TextOffset;
		public required Action<int> OnCommand;
		public int CommandId;

		internal void SetHovered(bool hovered)
		{
			Color color = (hovered ? HoverColor : IdleColor);
			double toValue = (hovered ? 1.5 : 0.0);
			if (!AnimateHover)
			{
				BackgroundBrush.Color = color;
				return;
			}
			Duration duration = (hovered ? HoverFadeInDuration : HoverFadeOutDuration);
			CubicEase easingFunction = new CubicEase
			{
				EasingMode = EasingMode.EaseOut
			};
			BackgroundBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(color, duration)
			{
				EasingFunction = easingFunction
			});
			TextOffset.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(toValue, duration)
			{
				EasingFunction = easingFunction
			});
		}

		internal void OnMouseEnter(object sender, MouseEventArgs e)
		{
			SetHovered(true);
		}

		internal void OnMouseLeave(object sender, MouseEventArgs e)
		{
			SetHovered(false);
		}

		internal void OnChipClick(object sender, MouseButtonEventArgs e)
		{
			e.Handled = true;
			OnCommand(CommandId);
		}
	}
}
