using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.Scene;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static Button CreateTextButton(string text, Action onClick)
	{
		Button button = CreateTextButton(text);
		button.Click += (_, _) => onClick();
		return button;
	}

	private static Button CreateTextButton(string text)
	{
		Button button = new Button();
		button.Content = GlimbarLocalization.Translate(text);
		button.Padding = new Thickness(14.0, 5.0, 14.0, 5.0);
		button.Background = Brushes.Transparent;
		button.Foreground = _primaryTextBrush;
		button.BorderBrush = _controlBorderBrush;
		button.BorderThickness = new Thickness(1.0);
		button.FontFamily = _bodyFontFamily;
		button.FontSize = 12.5;
		button.FontWeight = FontWeights.SemiBold;
		button.Template = CreateCardButtonTemplate();
		button.VerticalAlignment = VerticalAlignment.Center;
		return button;
	}

	private static void ShowTemporaryButtonText(Button button, string originalText, string temporaryText)
	{
		button.Content = temporaryText;
		if (button.Tag is not DispatcherTimer resetTimer)
		{
			resetTimer = new DispatcherTimer { Interval = _buttonTextResetInterval };
			resetTimer.Tick += (_, _) =>
			{
				StopFeedbackTimer(resetTimer);
				button.Content = GlimbarLocalization.Translate(originalText);
			};
			button.Tag = resetTimer;
		}
		resetTimer.Stop();
		StartFeedbackTimer(resetTimer);
	}

	private static Border CreateCloseButton(string toolTip, Action onClick, bool visible = false)
	{
		Button button = new Button();
		button.Content = CreateGlimbarIconMask(GlimbarIcon.X, 11.0);
		button.Width = 18.0;
		button.Height = 18.0;
		button.Padding = new Thickness(0.0);
		button.Margin = new Thickness(4.0, 0.0, -4.0, 0.0);
		button.Background = Brushes.Transparent;
		button.BorderThickness = new Thickness(0.0);
		Style style = new Style(typeof(Button));
		style.Setters.Add(new Setter(Control.ForegroundProperty, _secondaryTextBrush));
		style.Triggers.Add(new Trigger
		{
			Property = UIElement.IsMouseOverProperty,
			Value = true,
			Setters = { new Setter(Control.ForegroundProperty, _primaryTextBrush) }
		});
		style.Triggers.Add(new Trigger
		{
			Property = UIElement.IsKeyboardFocusedProperty,
			Value = true,
			Setters = { new Setter(Control.ForegroundProperty, _primaryTextBrush) }
		});
		button.Style = style;
		button.Template = CreateCloseButtonTemplate();
		button.FocusVisualStyle = null;
		button.Cursor = Cursors.Hand;
		button.ToolTip = GlimbarLocalization.TranslateFormat("Remove {0}", toolTip);
		button.Focusable = true;
		button.Click += delegate
		{
			onClick();
		};
		StackPanel stackPanel = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			VerticalAlignment = VerticalAlignment.Center
		};
		TextBlock textBlock = CreateTextBlock(toolTip, _primaryTextBrush, 12.0, FontWeights.SemiBold);
		textBlock.VerticalAlignment = VerticalAlignment.Center;
		stackPanel.Children.Add(textBlock);
		stackPanel.Children.Add(button);
		return new Border
		{
			Background = _rowHoverBackgroundBrush,
			BorderBrush = (visible ? _accentTextBrush : _controlBorderBrush),
			BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(13.0),
			ToolTip = (visible ? GlimbarLocalization.Translate("Not saved yet") : null),
			Padding = new Thickness(10.0, 3.0, 8.0, 3.0),
			Margin = new Thickness(0.0, 3.0, 6.0, 3.0),
			Child = stackPanel
		};
	}

	private static Button CreateTagButton(string text, Action onClick)
	{
		Button button = CreateTextButton("+ " + text, onClick);
		button.Margin = new Thickness(0.0, 2.0, 6.0, 2.0);
		return button;
	}
}
