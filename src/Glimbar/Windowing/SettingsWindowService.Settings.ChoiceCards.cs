using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using ShapesPath = System.Windows.Shapes.Path;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private static readonly ChoiceCardMetrics PetChoiceMetrics = new(74.0, 5, 94.0, 480.0, new Thickness(6.0, 7.0, 6.0, 5.0));
	private static readonly ChoiceCardMetrics SurfaceChoiceMetrics = new(86.0, 5, 82.0, 480.0, new Thickness(3.0, 7.0, 3.0, 5.0));
	private static readonly ChoiceCardMetrics ProgressChoiceMetrics = new(112.0, 3, 84.0, 480.0, new Thickness(8.0, 6.0, 8.0, 5.0));

	private SolidColorBrush CreateAlphaBrush(Brush source, byte alpha)
	{
		Color color = GetBrushColor(source);
		SolidColorBrush brush = new(Color.FromArgb(alpha, color.R, color.G, color.B));
		brush.Freeze();
		return brush;
	}

	private Grid BuildChoiceCardRow(
		SettingText setting,
		IReadOnlyList<(string Key, string Label)> options,
		string selected,
		Action<string> onSelected,
		Func<string, FrameworkElement> previewFactory,
		ChoiceCardMetrics metrics,
		Func<string, string>? optionHelp = null,
		TextBlock? feedback = null)
	{
		TextBlock? hint = null;
		string initialHelp = optionHelp?.Invoke(selected) ?? "";
		if (initialHelp.Length > 0)
		{
			hint = CreateTextBlock(initialHelp, _secondaryTextBrush, 11.5);
			hint.LineHeight = 17.0;
			hint.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
		}

		ChoiceCardPanel cardPanel = new(options.Count, metrics)
		{
			Tag = "fit-when-stacked",
			HorizontalAlignment = HorizontalAlignment.Stretch,
			VerticalAlignment = VerticalAlignment.Top
		};
		ControlTemplate template = CreateChoiceCardTemplate();
		List<FocusAwareToggleButton> cards = new(options.Count);
		string selectedKey = selected;
		foreach (var option in options)
		{
			string key = option.Key;
			string label = GlimbarLocalization.Translate(option.Label);
			FrameworkElement preview = previewFactory(key);
			preview.HorizontalAlignment = HorizontalAlignment.Center;
			preview.VerticalAlignment = VerticalAlignment.Center;
			preview.IsHitTestVisible = false;

			Grid content = new();
			content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.0, GridUnitType.Star) });
			content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
			content.Children.Add(preview);
			TextBlock caption = new()
			{
				Text = label,
				FontFamily = _bodyFontFamily,
				FontSize = 12.5,
				FontWeight = FontWeights.SemiBold,
				HorizontalAlignment = HorizontalAlignment.Center,
				TextAlignment = TextAlignment.Center,
				TextWrapping = TextWrapping.Wrap,
				LineHeight = 14.5,
				LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
				Margin = new Thickness(0.0, 2.0, 0.0, 0.0),
				IsHitTestVisible = false
			};
			Grid.SetRow(caption, 1);
			content.Children.Add(caption);

			bool initiallySelected = key == selected;
			FocusAwareToggleButton button = new()
			{
				Content = content,
				IsChecked = initiallySelected,
				Tag = key,
				Template = template,
				Height = metrics.CardHeight,
				Padding = metrics.Padding,
				Foreground = _secondaryTextBrush,
				HorizontalContentAlignment = HorizontalAlignment.Stretch,
				VerticalContentAlignment = VerticalAlignment.Stretch,
				Cursor = Cursors.Hand,
				Focusable = true,
				IsTabStop = true
			};
			AutomationProperties.SetName(button, label);
			cards.Add(button);
			cardPanel.Children.Add(button);
		}

		for (int index = 0; index < cards.Count; index++)
		{
			FocusAwareToggleButton card = cards[index];
			card.Checked += (sender, _) =>
			{
				FocusAwareToggleButton chosen = (FocusAwareToggleButton)sender;
				foreach (FocusAwareToggleButton other in cards)
				{
					if (other != chosen && other.IsChecked == true)
						other.IsChecked = false;
				}
				string key = (string)chosen.Tag;
				if (key == selectedKey)
					return;
				selectedKey = key;
				if (optionHelp != null && hint != null)
				{
					string help = optionHelp(key);
					hint.Text = GlimbarLocalization.Translate(help);
					hint.Visibility = help.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
				}
				onSelected(key);
			};
			card.Unchecked += (sender, _) =>
			{
				if (cards.TrueForAll(candidate => candidate.IsChecked != true))
					((ToggleButton)sender).IsChecked = true;
			};
			card.PreviewKeyDown += (_, keyEvent) =>
			{
				int direction = keyEvent.Key switch
				{
					Key.Left => -1,
					Key.Right => 1,
					_ => 0
				};
				if (direction == 0)
					return;
				keyEvent.Handled = true;
				FocusAwareToggleButton next = cards[(index + direction + cards.Count) % cards.Count];
				next.Focus();
				next.IsChecked = true;
			};
		}

		return BuildSettingRow(setting, cardPanel, true, feedback, hint);
	}

	private ControlTemplate CreateChoiceCardTemplate()
	{
		FrameworkElementFactory card = new(typeof(Border), "card");
		card.SetValue(Border.BackgroundProperty, _rowSubtleBackgroundBrush);
		card.SetValue(Border.BorderBrushProperty, _controlBorderBrush);
		card.SetValue(Border.BorderThicknessProperty, new Thickness(1.0));
		card.SetValue(Border.CornerRadiusProperty, new CornerRadius(12.0));
		card.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

		FrameworkElementFactory content = new(typeof(ContentPresenter));
		content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
		content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Stretch);
		content.SetBinding(TextElement.ForegroundProperty, new Binding(nameof(Control.Foreground))
		{
			RelativeSource = RelativeSource.TemplatedParent
		});
		card.AppendChild(content);

		FrameworkElementFactory check = new(typeof(Border), "check");
		check.SetValue(FrameworkElement.WidthProperty, 18.0);
		check.SetValue(FrameworkElement.HeightProperty, 18.0);
		check.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
		check.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Top);
		check.SetValue(FrameworkElement.MarginProperty, new Thickness(0.0, 5.0, 5.0, 0.0));
		check.SetValue(Border.BackgroundProperty, _accentBrush);
		check.SetValue(Border.CornerRadiusProperty, new CornerRadius(9.0));
		check.SetValue(UIElement.IsHitTestVisibleProperty, false);
		check.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
		FrameworkElementFactory tick = new(typeof(ShapesPath));
		tick.SetValue(ShapesPath.DataProperty, Geometry.Parse("M 1.5,5.5 L 4.2,8.0 L 9.6,2.6"));
		tick.SetValue(ShapesPath.StrokeProperty, _onAccentTextBrush);
		tick.SetValue(ShapesPath.StrokeThicknessProperty, 1.5);
		tick.SetValue(ShapesPath.StrokeStartLineCapProperty, PenLineCap.Round);
		tick.SetValue(ShapesPath.StrokeEndLineCapProperty, PenLineCap.Round);
		tick.SetValue(ShapesPath.StrokeLineJoinProperty, PenLineJoin.Round);
		tick.SetValue(FrameworkElement.WidthProperty, 11.0);
		tick.SetValue(FrameworkElement.HeightProperty, 9.0);
		check.AppendChild(tick);

		FrameworkElementFactory layers = new(typeof(Grid));
		layers.AppendChild(card);
		layers.AppendChild(check);
		ControlTemplate template = new(typeof(ToggleButton)) { VisualTree = layers };

		Brush selectedFill = CreateAlphaBrush(_accentTextBrush, 28);
		Brush selectedHoverFill = CreateAlphaBrush(_accentTextBrush, 46);
		Brush selectedBorder = CreateAlphaBrush(_accentTextBrush, 168);
		template.Triggers.Add(new Trigger
		{
			Property = UIElement.IsMouseOverProperty,
			Value = true,
			Setters =
			{
				new Setter(Border.BackgroundProperty, _rowHoverBackgroundBrush, "card"),
				new Setter(Control.ForegroundProperty, _primaryTextBrush)
			}
		});
		template.Triggers.Add(new Trigger
		{
			Property = ToggleButton.IsCheckedProperty,
			Value = true,
			Setters =
			{
				new Setter(Border.BackgroundProperty, selectedFill, "card"),
				new Setter(Border.BorderBrushProperty, selectedBorder, "card"),
				new Setter(UIElement.VisibilityProperty, Visibility.Visible, "check"),
				new Setter(Control.ForegroundProperty, _primaryTextBrush)
			}
		});
		template.Triggers.Add(new MultiTrigger
		{
			Conditions =
			{
				new System.Windows.Condition(ToggleButton.IsCheckedProperty, true),
				new System.Windows.Condition(UIElement.IsMouseOverProperty, true)
			},
			Setters =
			{
				new Setter(Border.BackgroundProperty, selectedHoverFill, "card"),
				new Setter(Border.BorderBrushProperty, selectedBorder, "card"),
				new Setter(UIElement.VisibilityProperty, Visibility.Visible, "check"),
				new Setter(Control.ForegroundProperty, _primaryTextBrush)
			}
		});
		template.Triggers.Add(new Trigger
		{
			Property = FocusAwareToggleButton.IsKeyboardFocusVisibleProperty,
			Value = true,
			Setters = { new Setter(Border.BorderBrushProperty, _highlightBrush, "card") }
		});
		return template;
	}
}
