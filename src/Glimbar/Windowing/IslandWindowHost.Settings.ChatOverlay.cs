using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Glimbar.App;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static void BuildChatChannelSettings(StackPanel panel, AppSettings settings, Action<Func<AppSettings, AppSettings>> updateSettings)
	{
		panel.Children.Add(CreateSectionHeading("Stream chat"));
		panel.Children.Add(BuildSettingsSection(
			BuildToggleRow(Labels.ChatOverlay, settings.ChatOverlay, enabled =>
			{
				updateSettings(current => current with { ChatOverlay = enabled });
				return enabled;
			}),
			BuildTextFieldRow(Labels.TwitchChannel, settings.ChatTwitch,
				value => updateSettings(current => current with { ChatTwitch = value }), 220.0, "Save"),
			BuildTextFieldRow(Labels.YouTubeChannel, settings.ChatYouTube,
				value => updateSettings(current => current with { ChatYouTube = value }), 220.0, "Save")));
	}

	private static void BuildChatAppearanceSettings(StackPanel panel, AppSettings settings, Action<Func<AppSettings, AppSettings>> updateSettings)
	{
		panel.Children.Add(CreateSectionHeading("Chat appearance"));
		panel.Children.Add(BuildSettingsSection(
			BuildToggleRow(Labels.ChatPopups, settings.ChatPopups, enabled =>
			{
				updateSettings(current => current with { ChatPopups = enabled });
				return enabled;
			}),
			BuildColorHexEditorRow(Labels.ChatBackground, _chatBackgroundPresets, settings.ChatBackground,
				value => updateSettings(current => current with { ChatBackground = value })),
			BuildSliderRow(Labels.BackgroundOpacity, settings.ChatOpacity, 0, 100,
				value => updateSettings(current => current with { ChatOpacity = value }), "%"),
			BuildColorHexEditorRow(Labels.TextColour, _chatTextColorPresets, settings.ChatTextColor,
				value => updateSettings(current => current with { ChatTextColor = value })),
			BuildSliderRow(Labels.ChatTextSize, settings.ChatTextSize, 10, 28,
				value => updateSettings(current => current with { ChatTextSize = value }), " pt")));
	}

	private static Grid BuildColorHexEditorRow(SettingText setting, IReadOnlyList<string> presetColors, string initialColor, Action<string> onChanged)
	{
		var colorEditor = new ColorHexEditor(initialColor, onChanged);
		var wrapPanel = new WrapPanel
		{
			Orientation = Orientation.Horizontal,
			VerticalAlignment = VerticalAlignment.Center
		};
		foreach (string hexColor in presetColors)
		{
			Color color = (Color)ColorConverter.ConvertFromString(hexColor);
			var selectionRing = new Ellipse
			{
				Width = 24.0,
				Height = 24.0,
				StrokeThickness = 2.0,
				Stroke = string.Equals(hexColor, initialColor, StringComparison.OrdinalIgnoreCase) ? _accentBrush : Brushes.Transparent
			};
			var swatch = new Ellipse
			{
				Width = 16.0,
				Height = 16.0,
				Fill = new SolidColorBrush(color),
				Stroke = _colorSwatchStrokeBrush,
				StrokeThickness = 1.0
			};
			var grid = new Grid
			{
				Width = 24.0,
				Height = 24.0,
				Margin = new Thickness(0.0, 0.0, 4.0, 0.0),
				Cursor = Cursors.Hand,
				Background = Brushes.Transparent,
				ToolTip = hexColor
			};
			grid.Children.Add(selectionRing);
			grid.Children.Add(swatch);
			grid.MouseLeftButtonUp += (_, _) => colorEditor.ApplyColor(hexColor, fromTextBox: false);
			colorEditor.ColorSwatches.Add((selectionRing, hexColor));
			wrapPanel.Children.Add(grid);
		}
		RegisterDeferredAction(colorEditor.CommitHexInput);
		wrapPanel.Children.Add(new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Margin = new Thickness(0.0, 2.0, 0.0, 2.0),
			Children =
			{
				colorEditor.HexInput,
				colorEditor.SaveButton
			}
		});
		return BuildSettingRow(setting, wrapPanel, true);
	}

	internal static string NormalizeHexColor(string value)
	{
		string trimmed = value.Trim();
		return (trimmed.StartsWith('#') ? trimmed : "#" + trimmed).ToUpperInvariant();
	}
}
