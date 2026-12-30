using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glimbar.App;
using Glimbar.Scene;
using Glimbar.Widgets;

namespace Glimbar.Windowing;

internal sealed class WindowControlFactory
{
	private readonly ThemeService _theme;
	private readonly WindowIconService _icons;

	internal WindowControlFactory(ThemeService theme, WindowIconService icons)
	{
		_theme = theme;
		_icons = icons;
	}

	internal ThemeService Theme => _theme;

	internal Button CreateTextButton(string text, Action onClick)
	{
		Button button = CreateTextButton(text);
		button.Click += (_, _) => onClick();
		return button;
	}

	internal Button CreateTextButton(string text)
	{
		Button button = new Button
		{
			Content = GlimbarLocalization.Translate(text),
			Padding = new Thickness(14.0, 5.0, 14.0, 5.0),
			Background = Brushes.Transparent,
			Foreground = _theme.PrimaryTextBrush,
			BorderBrush = _theme.ControlBorderBrush,
			BorderThickness = new Thickness(1.0),
			FontFamily = _theme.BodyFontFamily,
			FontSize = 12.5,
			FontWeight = FontWeights.SemiBold,
			Template = _theme.CreateCardButtonTemplate(),
			VerticalAlignment = VerticalAlignment.Center
		};
		return button;
	}

	internal Border CreateCloseButton(string toolTip, Action onClick, bool visible = false)
	{
		Button button = new Button
		{
			Content = _icons.CreateGlimbarIconMask(GlimbarIcon.X, 11.0),
			Width = 18.0,
			Height = 18.0,
			Padding = new Thickness(0.0),
			Margin = new Thickness(4.0, 0.0, -4.0, 0.0),
			Background = Brushes.Transparent,
			BorderThickness = new Thickness(0.0),
			FocusVisualStyle = null,
			Cursor = Cursors.Hand,
			ToolTip = GlimbarLocalization.TranslateFormat("Remove {0}", toolTip),
			Focusable = true
		};
		Style style = new Style(typeof(Button));
		style.Setters.Add(new Setter(Control.ForegroundProperty, _theme.SecondaryTextBrush));
		style.Triggers.Add(new Trigger
		{
			Property = UIElement.IsMouseOverProperty,
			Value = true,
			Setters = { new Setter(Control.ForegroundProperty, _theme.PrimaryTextBrush) }
		});
		style.Triggers.Add(new Trigger
		{
			Property = UIElement.IsKeyboardFocusedProperty,
			Value = true,
			Setters = { new Setter(Control.ForegroundProperty, _theme.PrimaryTextBrush) }
		});
		button.Style = style;
		button.Template = _theme.CreateCloseButtonTemplate();
		button.Click += delegate
		{
			onClick();
		};
		StackPanel stackPanel = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			VerticalAlignment = VerticalAlignment.Center
		};
		TextBlock textBlock = CreateTextBlock(toolTip, _theme.PrimaryTextBrush, 12.0, FontWeights.SemiBold);
		textBlock.VerticalAlignment = VerticalAlignment.Center;
		stackPanel.Children.Add(textBlock);
		stackPanel.Children.Add(button);
		return new Border
		{
			Background = _theme.RowHoverBackgroundBrush,
			BorderBrush = (visible ? _theme.AccentTextBrush : _theme.ControlBorderBrush),
			BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(13.0),
			ToolTip = (visible ? GlimbarLocalization.Translate("Not saved yet") : null),
			Padding = new Thickness(10.0, 3.0, 8.0, 3.0),
			Margin = new Thickness(0.0, 3.0, 6.0, 3.0),
			Child = stackPanel
		};
	}

	internal Button CreateTagButton(string text, Action onClick)
	{
		Button button = CreateTextButton("+ " + text, onClick);
		button.Margin = new Thickness(0.0, 2.0, 6.0, 2.0);
		return button;
	}

	internal TextBlock CreateTextBlock(string text, Brush brush, double fontSize, FontWeight? fontWeight = null)
	{
		return ColorEmojiText.Apply(new TextBlock
		{
			Text = GlimbarLocalization.Translate(text),
			Foreground = brush,
			FontSize = fontSize,
			FontWeight = (fontWeight ?? FontWeights.Normal),
			FontFamily = _theme.BodyFontFamily,
			TextWrapping = TextWrapping.Wrap
		});
	}

	internal TextBox CreateTextBox(string text, double width = 200.0)
	{
		var textBox = new TextBox
		{
			Text = text,
			Width = width,
			Background = _theme.RowSubtleBackgroundBrush,
			Foreground = _theme.PrimaryTextBrush,
			BorderBrush = _theme.ControlBorderBrush,
			BorderThickness = new Thickness(1.0),
			Padding = new Thickness(8.0, 5.0, 8.0, 5.0),
			FontFamily = _theme.BodyFontFamily,
			FontSize = 12.0,
			CaretBrush = _theme.PrimaryTextBrush,
			SelectionBrush = _theme.HighlightBrush,
			SelectionTextBrush = _theme.OnAccentTextBrush,
			FocusVisualStyle = null,
			VerticalAlignment = VerticalAlignment.Center,
			Template = _theme.CreateTextBoxTemplate(8.0)
		};
		_theme.ApplyTextContextMenu(textBox);
		return textBox;
	}

	internal ComboBox CreateOptionComboBox(double width)
	{
		var comboBox = new ComboBox
		{
			Width = width,
			FontFamily = _theme.BodyFontFamily,
			FontSize = 12.0,
			Foreground = _theme.PrimaryTextBrush,
			Background = _theme.RowSubtleBackgroundBrush,
			BorderBrush = _theme.ControlBorderBrush,
			VerticalAlignment = VerticalAlignment.Center,
			FocusVisualStyle = null,
			Template = _theme.CreateComboBoxTemplate(),
			MaxDropDownHeight = 320.0,
			ItemContainerStyle = new Style(typeof(ComboBoxItem))
			{
				Setters =
				{
					new Setter(Control.FontFamilyProperty, _theme.BodyFontFamily),
					new Setter(Control.BackgroundProperty, Brushes.Transparent),
					new Setter(Control.PaddingProperty, new Thickness(10, 5, 10, 5)),
					new Setter(Control.TemplateProperty, _theme.CreateComboBoxItemTemplate()),
					new Setter(FrameworkElement.FocusVisualStyleProperty, null)
				}
			}
		};
		comboBox.Resources[typeof(ScrollBar)] = _theme.CreateScrollBarStyle();
		return comboBox;
	}

	internal ComboBox CreateOptionComboBox(IReadOnlyList<(string Key, string Label)> options, string selected, double width)
	{
		var comboBox = CreateOptionComboBox(width);
		foreach (var (tag, content) in options)
			comboBox.Items.Add(new ComboBoxItem { Content = content, Tag = tag });
		SelectComboBoxValue(comboBox, selected);
		return comboBox;
	}

	internal string GetComboBoxValue(ComboBox comboBox)
	{
		if (!(comboBox.SelectedItem is ComboBoxItem { Tag: string tag }))
		{
			return "";
		}
		return tag;
	}

	internal void SelectComboBoxValue(ComboBox comboBox, string value)
	{
		for (int itemIndex = 0; itemIndex < comboBox.Items.Count; itemIndex++)
		{
			if (comboBox.Items[itemIndex] is ComboBoxItem { Tag: string tag } && tag == value)
			{
				comboBox.SelectedIndex = itemIndex;
				return;
			}
		}
		if (comboBox.SelectedIndex < 0 && comboBox.Items.Count > 0)
		{
			comboBox.SelectedIndex = 0;
		}
	}

	internal FrameworkElement CreateGlimbarIconShape(GlimbarIcon icon, double size, Brush brush, bool filled = false)
	{
		return new System.Windows.Shapes.Rectangle
		{
			Width = size,
			Height = size,
			OpacityMask = new ImageBrush(_icons.RenderGlimbarIcon(icon, size, filled)),
			SnapsToDevicePixels = true,
			Fill = brush,
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center
		};
	}

	internal Grid CreateAccountAvatarHost(string userName)
	{
		Grid avatar = new Grid
		{
			Width = 28.0,
			Height = 28.0,
			ClipToBounds = true
		};
		avatar.Children.Add(CreateAccountAvatar(userName));
		avatar.Children.Add(new Border
		{
			CornerRadius = new CornerRadius(14.0),
			BorderBrush = _theme.ControlBorderBrush,
			BorderThickness = new Thickness(1.0),
			IsHitTestVisible = false
		});
		return avatar;
	}

	private FrameworkElement CreateAccountAvatar(string userName)
	{
		ImageSource? accountPicture = LoadWindowsAccountPicture();
		if (accountPicture is not null)
		{
			var pictureBrush = new ImageBrush(accountPicture)
			{
				Stretch = Stretch.UniformToFill,
				AlignmentX = AlignmentX.Center,
				AlignmentY = AlignmentY.Center
			};
			RenderOptions.SetBitmapScalingMode(pictureBrush, BitmapScalingMode.HighQuality);
			return new Border
			{
				CornerRadius = new CornerRadius(14.0),
				Background = pictureBrush
			};
		}

		return new Border
		{
			CornerRadius = new CornerRadius(14.0),
			Background = _theme.RowHoverBackgroundBrush,
			Child = new TextBlock
			{
				Text = userName.Length > 0 ? userName.Substring(0, 1).ToUpperInvariant() : "?",
				Foreground = _theme.PrimaryTextBrush,
				FontFamily = _theme.BodyFontFamily,
				FontSize = 13.0,
				FontWeight = FontWeights.SemiBold,
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center
			}
		};
	}

	internal ImageSource? LoadWindowsAccountPicture()
	{
		try
		{
			string? path = WindowsAccountPictureReader.GetCurrentUserPicturePath();
			if (path is null)
				return null;

			BitmapImage image = new();
			image.BeginInit();
			image.CacheOption = BitmapCacheOption.OnLoad;
			image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
			image.DecodePixelWidth = 96;
			image.UriSource = new Uri(path, UriKind.Absolute);
			image.EndInit();
			image.Freeze();
			return image;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException
			or ArgumentException or NotSupportedException or FormatException or System.Runtime.InteropServices.COMException)
		{
			AppLogger.Log("Start: Windows account picture is unavailable: " + exception.Message);
		}
		return null;
	}

	internal ControlTemplate CreateStartMenuButtonTemplate()
	{
		ControlTemplate controlTemplate = new ControlTemplate(typeof(Button));
		FrameworkElementFactory frameworkElementFactory = new FrameworkElementFactory(typeof(Border), "Back");
		frameworkElementFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(8.0));
		frameworkElementFactory.SetValue(Border.BackgroundProperty, Brushes.Transparent);
		FrameworkElementFactory contentPresenter = new FrameworkElementFactory(typeof(ContentPresenter));
		contentPresenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
		contentPresenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
		frameworkElementFactory.AppendChild(contentPresenter);
		controlTemplate.VisualTree = frameworkElementFactory;
		Trigger trigger = new Trigger
		{
			Property = UIElement.IsMouseOverProperty,
			Value = true
		};
		trigger.Setters.Add(new Setter(Border.BackgroundProperty, _theme.RowHoverBackgroundBrush, "Back"));
		controlTemplate.Triggers.Add(trigger);
		return controlTemplate;
	}

	internal ScrollViewer WrapInWheelScrollViewer(FrameworkElement content)
	{
		return new WheelScrollViewer
		{
			Content = content,
			VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
			PanningMode = PanningMode.VerticalOnly,
			Focusable = false
		};
	}
}
