using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using SkiaSharp;
using ShapesPath = System.Windows.Shapes.Path;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private static readonly ChoiceCardMetrics PetChoiceMetrics = new(74.0, 5, 94.0, 480.0, new Thickness(6.0, 7.0, 6.0, 5.0));
	private static readonly ChoiceCardMetrics SurfaceChoiceMetrics = new(86.0, 5, 82.0, 480.0, new Thickness(3.0, 7.0, 3.0, 5.0));
	private static readonly ChoiceCardMetrics ProgressChoiceMetrics = new(112.0, 3, 84.0, 480.0, new Thickness(8.0, 6.0, 8.0, 5.0));

	private readonly record struct ChoiceCardMetrics(
		double MinItemWidth, int MaxColumns, double CardHeight, double NaturalWidth, Thickness Padding);

	private SolidColorBrush CreateAlphaBrush(Brush source, byte alpha)
	{
		Color color = GetBrushColor(source);
		SolidColorBrush brush = new(Color.FromArgb(alpha, color.R, color.G, color.B));
		brush.Freeze();
		return brush;
	}

	private sealed class FocusAwareToggleButton : ToggleButton
	{
		public static readonly DependencyProperty IsKeyboardFocusVisibleProperty = DependencyProperty.Register(
			nameof(IsKeyboardFocusVisible), typeof(bool), typeof(FocusAwareToggleButton), new PropertyMetadata(false));

		public FocusAwareToggleButton()
		{
			FocusVisualStyle = null;
		}

		public bool IsKeyboardFocusVisible
		{
			get => (bool)GetValue(IsKeyboardFocusVisibleProperty);
			private set => SetValue(IsKeyboardFocusVisibleProperty, value);
		}

		protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
		{
			base.OnGotKeyboardFocus(e);
			if (InputManager.Current.MostRecentInputDevice is KeyboardDevice)
				IsKeyboardFocusVisible = true;
		}

		protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
		{
			IsKeyboardFocusVisible = false;
			base.OnLostKeyboardFocus(e);
		}

		protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
		{
			IsKeyboardFocusVisible = false;
			base.OnPreviewMouseDown(e);
		}
	}

	private sealed class ChoiceCardPanel : Panel
	{
		private const double HorizontalGap = 8.0;
		private const double VerticalGap = 8.0;

		private readonly double _minItemWidth;
		private readonly int _maxColumns;
		private readonly double _naturalWidth;

		public ChoiceCardPanel(int count, ChoiceCardMetrics metrics)
		{
			_minItemWidth = metrics.MinItemWidth;
			_maxColumns = Math.Max(1, Math.Min(metrics.MaxColumns, Math.Max(1, count)));
			_naturalWidth = metrics.NaturalWidth;
		}

		private int ColumnsFor(double width)
		{
			int count = InternalChildren.Count;
			if (count <= 0)
				return 1;
			int columns = (int)Math.Floor((Math.Max(width, _minItemWidth) + HorizontalGap) / (_minItemWidth + HorizontalGap));
			return Math.Clamp(columns, 1, Math.Min(_maxColumns, count));
		}

		protected override Size MeasureOverride(Size availableSize)
		{
			int count = InternalChildren.Count;
			if (count == 0)
				return new Size(0.0, 0.0);
			bool unbounded = double.IsInfinity(availableSize.Width);
			double width = unbounded ? _naturalWidth : Math.Max(_minItemWidth, availableSize.Width);
			int columns = ColumnsFor(width);
			double itemWidth = Math.Max(1.0, (width - (columns - 1) * HorizontalGap) / columns);
			double itemHeight = 0.0;
			for (int index = 0; index < count; index++)
			{
				UIElement child = InternalChildren[index];
				child.Measure(new Size(itemWidth, double.PositiveInfinity));
				itemHeight = Math.Max(itemHeight, child.DesiredSize.Height);
			}
			int rows = (int)Math.Ceiling(count / (double)columns);
			return new Size(width, rows * itemHeight + Math.Max(0, rows - 1) * VerticalGap);
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			int count = InternalChildren.Count;
			if (count == 0 || finalSize.Width <= 0.0)
				return finalSize;
			int columns = ColumnsFor(finalSize.Width);
			double itemWidth = Math.Max(1.0, (finalSize.Width - (columns - 1) * HorizontalGap) / columns);
			double rowHeight = 0.0;
			for (int index = 0; index < count; index++)
				rowHeight = Math.Max(rowHeight, InternalChildren[index].DesiredSize.Height);
			for (int index = 0; index < count; index++)
			{
				int row = index / columns;
				int column = index % columns;
				InternalChildren[index].Arrange(new Rect(
					column * (itemWidth + HorizontalGap),
					row * (rowHeight + VerticalGap),
					itemWidth,
					rowHeight));
			}
			return finalSize;
		}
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

	private sealed class ChoicePetPreview : FrameworkElement
	{
		private readonly string[] _rows;
		private readonly Brush _coat;
		private readonly Brush _eye;

		public ChoicePetPreview(PetKind kind, Color foreground, Color background)
		{
			_rows = PetCatalog.Get(kind).GetClip(PetClip.Sit).Frames[0].Rows;
			_coat = new SolidColorBrush(foreground);
			_coat.Freeze();
			_eye = new SolidColorBrush(background);
			_eye.Freeze();
			Width = 62.0;
			Height = 46.0;
			SnapsToDevicePixels = true;
			UseLayoutRounding = true;
			RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
		}

		protected override void OnRender(DrawingContext drawingContext)
		{
			if (ActualWidth <= 0.0 || ActualHeight <= 0.0)
				return;
			DpiScale dpi = VisualTreeHelper.GetDpi(this);
			double pixelSize = Math.Floor(Math.Min(ActualWidth * dpi.DpiScaleX / 16.0, ActualHeight * dpi.DpiScaleY / 12.0));
			pixelSize = Math.Max(1.0, pixelSize);
			double cellWidth = pixelSize / dpi.DpiScaleX;
			double cellHeight = pixelSize / dpi.DpiScaleY;
			double left = Math.Round((ActualWidth * dpi.DpiScaleX - 16.0 * pixelSize) / 2.0) / dpi.DpiScaleX;
			double top = Math.Round((ActualHeight * dpi.DpiScaleY - 12.0 * pixelSize) / 2.0) / dpi.DpiScaleY;
			for (int row = 0; row < 12 && row < _rows.Length; row++)
			{
				string pixels = _rows[row];
				for (int column = 0; column < 16 && column < pixels.Length; column++)
				{
					char pixel = pixels[column];
					if (pixel == '.')
						continue;
					drawingContext.DrawRectangle(
						pixel == 'o' ? _eye : _coat,
						null,
						new Rect(left + column * cellWidth, top + row * cellHeight, cellWidth, cellHeight));
				}
			}
		}
	}

	private sealed class ChoiceSurfacePreview : FrameworkElement
	{
		private readonly string _key;
		private readonly ThemePalette _palette;

		public ChoiceSurfacePreview(string key, string accentKey, string? customAccent)
		{
			_key = key;
			string effectiveAccent = ThemePalette.GetMatchingAccentKey(key) ?? accentKey;
			_palette = ThemePalette.Resolve(key, effectiveAccent, customAccent);
			Width = 74.0;
			Height = 32.0;
		}

		private static Color FromSk(SKColor color, byte? alpha = null) =>
			Color.FromArgb(alpha ?? color.Alpha, color.Red, color.Green, color.Blue);

		private static SolidColorBrush Brush(Color color)
		{
			SolidColorBrush brush = new(color);
			brush.Freeze();
			return brush;
		}

		private static LinearGradientBrush Gradient(params (double Offset, Color Color)[] stops)
		{
			GradientStopCollection collection = new();
			foreach (var (offset, color) in stops)
				collection.Add(new GradientStop(color, offset));
			LinearGradientBrush brush = new(collection, new Point(0.0, 0.0), new Point(1.0, 1.0));
			brush.Freeze();
			return brush;
		}

		private static Color WithAlpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);

		protected override void OnRender(DrawingContext drawingContext)
		{
			if (ActualWidth <= 0.0 || ActualHeight <= 0.0)
				return;
			double width = Math.Min(72.0, ActualWidth - 4.0);
			double height = 26.0;
			double x = (ActualWidth - width) / 2.0;
			double y = (ActualHeight - height) / 2.0;
			Rect capsule = new(x, y, width, height);
			double radius = height / 2.0;
			bool translucent = _key is "glass" or "acrylic" or "candyglass" or "christmas";

			if (translucent)
				DrawTranslucent(drawingContext, capsule, radius);
			else
				DrawSolid(drawingContext, capsule, radius);

			if (_key == "christmas")
				DrawChristmas(drawingContext, capsule, radius);

			Brush baseBrush = _key is "chroma" or "chromablack"
				? Gradient(
					(0.0, Color.FromRgb(255, 104, 191)),
					(0.34, Color.FromRgb(89, 205, 255)),
					(0.67, Color.FromRgb(174, 129, 255)),
					(1.0, Color.FromRgb(255, 206, 120)))
				: Brush(_palette.Edge is { } edge
					? FromSk(edge, _key is "rose" or "lavender" or "peach" or "sakura" or "candyglass" ? (byte)225 : edge.Alpha)
					: translucent
						? Color.FromArgb(125, 255, 255, 255)
						: _palette.LightSurface
							? Color.FromArgb(65, 0, 0, 0)
							: Color.FromArgb(58, 255, 255, 255));
			Pen outline = new(baseBrush, _key is "rose" or "lavender" or "peach" or "sakura" or "candyglass" ? 1.6 : 1.2);
			outline.Freeze();
			drawingContext.DrawRoundedRectangle(null, outline, capsule, radius, radius);
		}

		private void DrawTranslucent(DrawingContext drawingContext, Rect capsule, double radius)
		{
			LinearGradientBrush backdrop = _key switch
			{
				"acrylic" => Gradient(
					(0.0, Color.FromRgb(55, 100, 132)),
					(0.5, Color.FromRgb(126, 133, 161)),
					(1.0, Color.FromRgb(174, 155, 181))),
				"candyglass" => Gradient(
					(0.0, Color.FromRgb(255, 124, 173)),
					(0.5, Color.FromRgb(188, 137, 255)),
					(1.0, Color.FromRgb(255, 190, 130))),
				"christmas" => Gradient(
					(0.0, Color.FromRgb(18, 53, 48)),
					(0.55, Color.FromRgb(24, 66, 83)),
					(1.0, Color.FromRgb(78, 33, 60))),
				_ => Gradient(
					(0.0, Color.FromRgb(76, 132, 204)),
					(0.5, Color.FromRgb(169, 126, 218)),
					(1.0, Color.FromRgb(244, 166, 197)))
			};
			drawingContext.PushClip(new RectangleGeometry(capsule, radius, radius));
			drawingContext.DrawRectangle(backdrop, null, capsule);
			drawingContext.DrawEllipse(
				Brush(Color.FromArgb(62, 255, 255, 255)), null,
				new Point(capsule.Left + capsule.Width * 0.28, capsule.Top + capsule.Height * 0.38),
				capsule.Width * 0.28, capsule.Height * 0.48);
			drawingContext.DrawEllipse(
				Brush(Color.FromArgb(46, 255, 255, 255)), null,
				new Point(capsule.Left + capsule.Width * 0.76, capsule.Top + capsule.Height * 0.68),
				capsule.Width * 0.24, capsule.Height * 0.4);
			byte tintAlpha = _key switch
			{
				"acrylic" => 92,
				"candyglass" => 108,
				_ => 104
			};
			if (_key == "christmas")
				tintAlpha = 112;
			drawingContext.DrawRectangle(Brush(Color.FromArgb(tintAlpha, _palette.Pill.Red, _palette.Pill.Green, _palette.Pill.Blue)), null, capsule);
			drawingContext.DrawRoundedRectangle(
				Brush(Color.FromArgb(88, 255, 255, 255)), null,
				new Rect(capsule.Left + 6.0, capsule.Top + 3.0, capsule.Width - 12.0, 2.4), 1.2, 1.2);
			drawingContext.Pop();
		}

		private void DrawSolid(DrawingContext drawingContext, Rect capsule, double radius)
		{
			Brush fill = _key switch
			{
				"chroma" => Gradient(
					(0.0, Color.FromRgb(229, 235, 243)),
					(0.5, Color.FromRgb(186, 213, 247)),
					(1.0, Color.FromRgb(234, 198, 241))),
				"chromablack" => Gradient(
					(0.0, Color.FromRgb(39, 45, 60)),
					(0.55, Color.FromRgb(19, 21, 29)),
					(1.0, Color.FromRgb(30, 23, 42))),
				"graphite" => Gradient(
					(0.0, Color.FromRgb(44, 45, 50)),
					(1.0, Color.FromRgb(22, 23, 26))),
				"purewhite" => Brush(Colors.White),
				_ => Brush(FromSk(_palette.Pill))
			};
			drawingContext.DrawRoundedRectangle(fill, null, capsule, radius, radius);
			if (_key == "chroma")
			{
				drawingContext.DrawEllipse(
					Brush(Color.FromArgb(70, 255, 170, 221)), null,
					new Point(capsule.Left + capsule.Width * 0.3, capsule.Top + capsule.Height * 0.58),
					capsule.Width * 0.25, capsule.Height * 0.42);
				drawingContext.DrawEllipse(
					Brush(Color.FromArgb(62, 128, 221, 255)), null,
					new Point(capsule.Left + capsule.Width * 0.72, capsule.Top + capsule.Height * 0.4),
					capsule.Width * 0.22, capsule.Height * 0.38);
			}
			Color sheenColor = _palette.LightSurface ? Color.FromArgb(22, 0, 0, 0) : Color.FromArgb(30, 255, 255, 255);
			drawingContext.DrawRoundedRectangle(
				Brush(sheenColor), null,
				new Rect(capsule.Left + 6.0, capsule.Top + 3.0, capsule.Width - 12.0, 2.2), 1.1, 1.1);
		}

		private static void DrawChristmas(DrawingContext drawingContext, Rect capsule, double radius)
		{
			drawingContext.PushClip(new RectangleGeometry(capsule, radius, radius));
			(Color Snow, double X, double Y, double R)[] snow =
			[
				(Color.FromArgb(220, 255, 255, 255), 0.16, 0.3, 1.25),
				(Color.FromArgb(170, 255, 255, 255), 0.32, 0.74, 1.0),
				(Color.FromArgb(200, 255, 255, 255), 0.52, 0.38, 1.2),
				(Color.FromArgb(185, 255, 255, 255), 0.71, 0.76, 1.05),
				(Color.FromArgb(220, 255, 255, 255), 0.86, 0.28, 1.15)
			];
			foreach (var flake in snow)
			{
				drawingContext.DrawEllipse(
					Brush(flake.Snow), null,
					new Point(capsule.Left + capsule.Width * flake.X, capsule.Top + capsule.Height * flake.Y),
					flake.R, flake.R);
			}
			Color[] lights =
			[
				Color.FromRgb(255, 100, 104),
				Color.FromRgb(255, 215, 112),
				Color.FromRgb(107, 224, 147),
				Color.FromRgb(255, 122, 147),
				Color.FromRgb(255, 224, 139)
			];
			for (int index = 0; index < lights.Length; index++)
			{
				double lightX = capsule.Left + 9.0 + (capsule.Width - 18.0) * index / (lights.Length - 1);
				double lightY = capsule.Top + 4.2 + Math.Abs(index - 2) * 0.5;
				drawingContext.DrawEllipse(Brush(WithAlpha(lights[index], 80)), null, new Point(lightX, lightY), 3.2, 3.2);
				drawingContext.DrawEllipse(Brush(lights[index]), null, new Point(lightX, lightY), 1.35, 1.35);
			}
			drawingContext.Pop();
		}
	}

	private sealed class ChoiceProgressAnimator
	{
		private readonly List<ChoiceProgressPreview> _runningPreviews = [];
		private bool _tickerRunning;

		internal void Add(ChoiceProgressPreview preview)
		{
			_runningPreviews.Add(preview);
			if (!_tickerRunning)
			{
				_tickerRunning = true;
				CompositionTarget.Rendering += OnPreviewFrame;
			}
		}

		internal void Remove(ChoiceProgressPreview preview)
		{
			_runningPreviews.Remove(preview);
			if (_runningPreviews.Count == 0 && _tickerRunning)
			{
				_tickerRunning = false;
				CompositionTarget.Rendering -= OnPreviewFrame;
			}
		}

		private void OnPreviewFrame(object? sender, EventArgs e)
		{
			double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
			for (int index = _runningPreviews.Count - 1; index >= 0; index--)
				_runningPreviews[index].Advance(now);
		}
	}

	private sealed class ChoiceProgressPreview : FrameworkElement
	{
		private const double HeartSize = 7.4;
		private const double HeartOutlineThickness = 1.25 * HeartSize / 24.0;

		private readonly string _style;
		private readonly ChoiceProgressAnimator _animator;
		private readonly Color _accent;
		private readonly Color _foreground;
		private readonly float[] _weights;
		private readonly bool _animate;
		private readonly double _speed;
		private readonly SolidColorBrush _accentBrush;
		private readonly SolidColorBrush _foregroundBrush;
		private readonly SolidColorBrush _trackBrush;
		private readonly SolidColorBrush _foreground35Brush;
		private readonly SolidColorBrush _foreground52Brush;
		private readonly SolidColorBrush _foreground31Brush;
		private readonly SolidColorBrush _accent68Brush;
		private SolidColorBrush?[]? _accentAlphaBrushes;
		private readonly Pen _waveTrackPen;
		private readonly Pen _waveAccentPen;
		private readonly Pen _heartOutlinePen;
		private readonly LinearGradientBrush _cometTail;
		private readonly StreamGeometry _waveGeometry = new();
		private readonly StreamGeometry _playedHeartsGeometry = new();
		private readonly StreamGeometry _cursorHeartGeometry = new();
		private readonly StreamGeometry _remainingHeartsGeometry = new();
		private bool _clockRunning;
		private double _lastFrameTicks;
		private double _startedAt;
		private double _seconds = 0.62;

		public ChoiceProgressPreview(ChoiceProgressAnimator animator, string style, Color accent, Color foreground, bool animate, double speed)
		{
			_animator = animator;
			_style = LyricStyleCatalog.NormalizeStyle(style);
			_accent = accent;
			_foreground = foreground;
			_weights = _style == LyricStyleCatalog.Shape ? LyricStyleCatalog.BuildWeights("Glimbar", 36) : [];
			_animate = animate;
			_speed = Math.Clamp(speed, 0.5, 2.0);
			_accentBrush = Brush(_accent);
			_foregroundBrush = Brush(_foreground);
			_trackBrush = Brush(WithAlpha(_foreground, 34));
			_foreground35Brush = Brush(WithAlpha(_foreground, 35));
			_foreground52Brush = Brush(WithAlpha(_foreground, 52));
			_foreground31Brush = Brush(WithAlpha(_foreground, 31));
			_accent68Brush = Brush(WithAlpha(_accent, 68));
			_waveTrackPen = RoundPen(WithAlpha(_foreground, 34), 1.6);
			_waveAccentPen = RoundPen(_accent, 2.3);
			_heartOutlinePen = RoundPen(WithAlpha(_foreground, 86), HeartOutlineThickness);
			_cometTail = new LinearGradientBrush { StartPoint = new Point(0.0, 0.5), EndPoint = new Point(1.0, 0.5) };
			_cometTail.GradientStops.Add(new GradientStop(WithAlpha(_accent, 22), 0.0));
			_cometTail.GradientStops.Add(new GradientStop(WithAlpha(_accent, 144), 0.74));
			_cometTail.GradientStops.Add(new GradientStop(_accent, 1.0));
			_cometTail.Freeze();
			Width = 104.0;
			Height = 34.0;
			HorizontalAlignment = HorizontalAlignment.Stretch;
			VerticalAlignment = VerticalAlignment.Center;
			SnapsToDevicePixels = true;
			Loaded += (_, _) => StartClock();
			Unloaded += (_, _) => StopClock();
			IsVisibleChanged += (_, _) =>
			{
				if (IsVisible)
					StartClock();
				else
					StopClock();
			};
		}

		private void StartClock()
		{
			if (!_animate || _clockRunning)
				return;
			_clockRunning = true;
			_startedAt = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
			_lastFrameTicks = 0L;
			_animator.Add(this);
			InvalidateVisual();
		}

		private void StopClock()
		{
			if (!_clockRunning)
				return;
			_clockRunning = false;
			_animator.Remove(this);
		}

		internal void Advance(double now)
		{
			if (now - _lastFrameTicks < 1.0 / 30.0)
				return;
			_lastFrameTicks = now;
			_seconds = (now - _startedAt) * _speed;
			InvalidateVisual();
		}

		private static Color WithAlpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);

		private static SolidColorBrush Brush(Color color)
		{
			SolidColorBrush brush = new(color);
			brush.Freeze();
			return brush;
		}

		private SolidColorBrush AccentBrush(byte alpha)
		{
			if (alpha == 255)
				return _accentBrush;
			if (alpha == 68)
				return _accent68Brush;
			SolidColorBrush?[] brushes = _accentAlphaBrushes ??= new SolidColorBrush?[256];
			SolidColorBrush? brush = brushes[alpha];
			if (brush != null)
				return brush;
			brush = Brush(WithAlpha(_accent, alpha));
			brushes[alpha] = brush;
			return brush;
		}

		private static Pen RoundPen(Color color, double thickness)
		{
			Pen pen = new(Brush(color), thickness)
			{
				StartLineCap = PenLineCap.Round,
				EndLineCap = PenLineCap.Round,
				LineJoin = PenLineJoin.Round
			};
			pen.Freeze();
			return pen;
		}

		protected override void OnRender(DrawingContext drawingContext)
		{
			if (ActualWidth <= 0.0 || ActualHeight <= 0.0)
				return;
			double left = 6.0;
			double right = Math.Max(left + 24.0, ActualWidth - 6.0);
			double width = right - left;
			double centerY = ActualHeight / 2.0;
			double head = left + width * 0.62;
			double seconds = _animate ? _seconds : 0.62;
			switch (_style)
			{
				case LyricStyleCatalog.Pixels:
					DrawPixels(drawingContext, left, right, centerY, head, seconds);
					break;
				case LyricStyleCatalog.Comet:
					DrawComet(drawingContext, left, right, centerY, head, seconds);
					break;
				case LyricStyleCatalog.Shape:
					DrawShape(drawingContext, left, right, centerY, head, seconds);
					break;
				case LyricStyleCatalog.Simple:
					DrawSimple(drawingContext, left, width, centerY, head);
					break;
				case LyricStyleCatalog.Hearts:
					DrawHearts(drawingContext, left, width, centerY, seconds);
					break;
				default:
					DrawWave(drawingContext, left, right, centerY, head, seconds);
					break;
			}
		}

		private void DrawSimple(DrawingContext drawingContext, double left, double width, double centerY, double head)
		{
			drawingContext.DrawRoundedRectangle(
				_trackBrush, null,
				new Rect(left, centerY - 2.0, width, 4.0), 2.0, 2.0);
			drawingContext.DrawRoundedRectangle(
				_accentBrush, null,
				new Rect(left, centerY - 2.0, Math.Max(4.0, head - left), 4.0), 2.0, 2.0);
		}

		private void DrawWave(DrawingContext drawingContext, double left, double right, double centerY, double head, double seconds)
		{
			if (head + 5.0 < right)
				drawingContext.DrawLine(_waveTrackPen, new Point(head + 5.0, centerY), new Point(right, centerY));
			_waveGeometry.Clear();
			using (StreamGeometryContext context = _waveGeometry.Open())
			{
				bool started = false;
				for (double x = left; x <= head; x += 1.5)
				{
					double taper = Math.Clamp((head - x) / 10.0, 0.0, 1.0);
					double y = centerY + Math.Sin((x - left) / 18.0 * Math.PI * 2.0 - seconds * 4.4) * 2.5 * taper;
					if (!started)
					{
						context.BeginFigure(new Point(x, y), false, false);
						started = true;
					}
					else
					{
						context.LineTo(new Point(x, y), true, true);
					}
				}
				if (started)
					context.LineTo(new Point(head, centerY), true, true);
			}
			drawingContext.DrawGeometry(null, _waveAccentPen, _waveGeometry);
			drawingContext.DrawRoundedRectangle(
				_foregroundBrush, null,
				new Rect(head - 1.7, centerY - 5.5, 3.4, 11.0), 1.7, 1.7);
		}

		private void DrawPixels(DrawingContext drawingContext, double left, double right, double centerY, double head, double seconds)
		{
			const double spacing = 5.0;
			const double pixel = 3.2;
			int count = Math.Max(1, (int)Math.Floor((right - left) / spacing));
			double startX = left + ((right - left) - count * spacing) / 2.0 + (spacing - pixel) / 2.0;
			int headIndex = Math.Clamp((int)Math.Floor((head - left) / spacing), 0, count - 1);
			for (int index = 0; index < count; index++)
			{
				double centerX = startX + index * spacing + pixel / 2.0;
				bool played = centerX <= head;
				double intensity = played
					? 0.62 + 0.38 * (0.5 + 0.5 * Math.Sin(seconds * 5.0 - index * 0.45))
					: 0.17;
				SolidColorBrush brush = played
					? AccentBrush((byte)(255.0 * Math.Clamp(intensity, 0.0, 1.0)))
					: _foreground35Brush;
				drawingContext.DrawRectangle(brush, null, new Rect(startX + index * spacing, centerY - 1.6, pixel, pixel));
			}
			double headX = startX + headIndex * spacing - 0.4;
			double pulse = 0.5 + 0.5 * Math.Sin(seconds * 4.0);
			drawingContext.DrawRectangle(
				AccentBrush((byte)(55 + 45 * pulse)), null,
				new Rect(headX - 1.2, centerY - 3.0, 5.6, 5.6));
			drawingContext.DrawRectangle(_foregroundBrush, null, new Rect(headX, centerY - 1.8, 3.8, 3.8));
			drawingContext.DrawRectangle(_foregroundBrush, null, new Rect(headX, centerY - 5.8, 3.8, 3.2));
		}

		private void DrawComet(DrawingContext drawingContext, double left, double right, double centerY, double head, double seconds)
		{
			drawingContext.DrawRoundedRectangle(
				_foreground31Brush, null,
				new Rect(left, centerY - 1.6, right - left, 3.2), 1.6, 1.6);
			drawingContext.DrawRoundedRectangle(
				_cometTail, null,
				new Rect(left, centerY - 1.7, Math.Max(3.0, head - left), 3.4), 1.7, 1.7);
			for (int index = 0; index < 6; index++)
			{
				double age = (seconds * 0.9 + index * 0.173) % 1.0;
				double x = head - age * 27.0;
				double y = centerY + Math.Sin(index * 1.9 + age * 8.0) * 6.0 * age;
				drawingContext.DrawRectangle(
					AccentBrush((byte)Math.Clamp(205.0 * (1.0 - age), 0.0, 255.0)), null,
					new Rect(x, y, 1.5, 1.5));
			}
			double pulse = Math.Pow(Math.Max(0.0, Math.Sin(seconds * Math.PI * 2.0)), 10.0);
			drawingContext.DrawEllipse(
				_accent68Brush, null,
				new Point(head, centerY), 6.2 + 1.8 * pulse, 6.2 + 1.8 * pulse);
			drawingContext.DrawEllipse(
				_foregroundBrush, null,
				new Point(head, centerY), 3.1 + 0.5 * pulse, 3.1 + 0.5 * pulse);
		}

		private void DrawShape(DrawingContext drawingContext, double left, double right, double centerY, double head, double seconds)
		{
			int count = _weights.Length;
			double step = (right - left) / count;
			for (int index = 0; index < count; index++)
			{
				double barLeft = left + index * step;
				double barWidth = Math.Max(1.5, step - 1.15);
				double centerX = barLeft + barWidth / 2.0;
				double pulse = Math.Max(0.0, 1.0 - Math.Abs(centerX - head) / 9.0) * 0.38 * Math.Abs(Math.Sin(seconds * 9.0 + index));
				double height = Math.Max(2.2, _weights[index] * 11.2 + pulse);
				SolidColorBrush brush = centerX <= head ? _accentBrush : _foreground52Brush;
				drawingContext.DrawRoundedRectangle(
					brush, null,
					new Rect(barLeft, centerY - height / 2.0, barWidth, height), barWidth / 2.0, barWidth / 2.0);
			}
		}

		private void DrawHearts(DrawingContext drawingContext, double left, double width, double centerY, double seconds)
		{
			int count = Math.Max(4, (int)(width / 14.5));
			double spacing = width / (count - 1);
			int playedCount = (int)Math.Round((count - 1) * 0.62);
			if (playedCount > 0)
			{
				_playedHeartsGeometry.Clear();
				using (StreamGeometryContext context = _playedHeartsGeometry.Open())
				{
					for (int index = 0; index < playedCount; index++)
					{
						double lift = Math.Sin(seconds * 4.0 - index * 0.5) * 1.3;
						AppendHeart(context, left + index * spacing, centerY + lift, HeartSize);
					}
				}
				drawingContext.DrawGeometry(_accentBrush, null, _playedHeartsGeometry);
			}
			if (playedCount < count)
			{
				_cursorHeartGeometry.Clear();
				using (StreamGeometryContext context = _cursorHeartGeometry.Open())
				{
					double pulse = 1.0 + 0.14 * Math.Max(0.0, Math.Sin(seconds * 7.5));
					AppendHeart(context, left + playedCount * spacing, centerY, 9.8 * pulse);
				}
				drawingContext.DrawGeometry(_foregroundBrush, null, _cursorHeartGeometry);
			}
			if (playedCount + 1 < count)
			{
				_remainingHeartsGeometry.Clear();
				using (StreamGeometryContext context = _remainingHeartsGeometry.Open())
				{
					for (int index = playedCount + 1; index < count; index++)
						AppendHeart(context, left + index * spacing, centerY, HeartSize);
				}
				drawingContext.DrawGeometry(null, _heartOutlinePen, _remainingHeartsGeometry);
			}
		}

		private static void AppendHeart(StreamGeometryContext context, double centerX, double centerY, double size)
		{
			double scale = size / 24.0;
			double offsetX = centerX - 12.0 * scale;
			double offsetY = centerY - 11.25 * scale;
			Point Map(double x, double y) => new(offsetX + x * scale, offsetY + y * scale);
			context.BeginFigure(Map(12.0, 21.0), true, true);
			context.BezierTo(Map(10.0, 19.0), Map(8.0, 17.0), Map(5.6, 14.8), true, true);
			context.BezierTo(Map(2.5, 11.8), Map(0.5, 9.25), Map(0.5, 6.8), true, true);
			context.BezierTo(Map(0.5, 3.7), Map(2.9, 1.5), Map(5.8, 1.5), true, true);
			context.BezierTo(Map(8.1, 1.5), Map(10.4, 2.9), Map(12.0, 5.1), true, true);
			context.BezierTo(Map(13.6, 2.9), Map(15.9, 1.5), Map(18.2, 1.5), true, true);
			context.BezierTo(Map(21.1, 1.5), Map(23.5, 3.7), Map(23.5, 6.8), true, true);
			context.BezierTo(Map(23.5, 9.25), Map(21.5, 11.8), Map(18.4, 14.8), true, true);
			context.BezierTo(Map(16.0, 17.0), Map(14.0, 19.0), Map(12.0, 21.0), true, true);
		}
	}
}
