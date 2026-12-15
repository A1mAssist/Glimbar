using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Brushes = System.Windows.Media.Brushes;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public sealed partial class AppLauncherPanel
	{
		private FrameworkElement CreateAppTile(string appId, double size)
		{
			var image = new System.Windows.Controls.Image { Width = size, Height = size };
			RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
			var tile = new Grid { Width = size, Height = size, Children = { image } };
			if (_installedAppIconCache.TryGetValue(appId, out ImageSource? icon))
				SetIcon(icon);
			else
				_window.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => SetIcon(GetAppIcon(appId)));
			return tile;

			void SetIcon(ImageSource? source)
			{
				image.Source = source;
				if (source is null && appId.Length > 0)
					tile.Children.Add(CreateLetterTile(ResolveTargetTitle(appId), size));
			}
		}

		private static Border CreateLetterTile(string label, double size)
		{
			return new Border
			{
				CornerRadius = new CornerRadius(size * 0.24),
				Background = _rowHoverBackgroundBrush,
				BorderBrush = ControlBorderBrush,
				BorderThickness = new Thickness(1.0),
				Child = new TextBlock
				{
					Text = ((label.Length > 0) ? label.Substring(0, 1).ToUpperInvariant() : "?"),
					Foreground = _primaryTextBrush,
					FontFamily = _bodyFontFamily,
					FontSize = size * 0.44,
					FontWeight = FontWeights.SemiBold,
					HorizontalAlignment = HorizontalAlignment.Center,
					VerticalAlignment = VerticalAlignment.Center
				}
			};
		}

		private Border CreateInteractiveRow(FrameworkElement content, Thickness padding, string automationName, Action pressed, Action? menu)
		{
			var row = new Border
			{
				Child = content,
				Padding = padding,
				CornerRadius = new CornerRadius(8.0),
				Background = Brushes.Transparent,
				Cursor = Cursors.Hand
			};
			row.MouseEnter += (_, _) => row.Background = _rowHoverBackgroundBrush;
			row.MouseLeave += (_, _) => row.Background = IsSelectedRow(row) ? _rowHoverBackgroundBrush : Brushes.Transparent;
			row.MouseLeftButtonDown += (_, _) => _pressedRow = row;
			row.MouseLeftButtonUp += (_, e) =>
			{
				e.Handled = true;
				bool pressedHere = _pressedRow == row;
				_pressedRow = null;
				if (pressedHere && !_launcherDragActive)
					pressed();
			};
			row.MouseRightButtonUp += (_, e) =>
			{
				e.Handled = true;
				_pressedRow = null;
				if (menu is not null)
				{
					row.ToolTip = null;
					menu();
				}
			};
			ToolTipService.SetInitialShowDelay(row, 600);
			row.ToolTip = automationName;
			row.MouseEnter += (_, _) => row.ToolTip ??= automationName;
			row.ToolTipOpening += (_, e) =>
			{
				if (_launcherDragActive || !HasTrimmedText(row))
					e.Handled = true;
			};
			return row;
		}

		private bool IsSelectedRow(Border row) =>
			_rowIndex >= 0 && _rowIndex < _rows.Count && _rows[_rowIndex].Row == row;

		private static TextBlock CreateSectionTitle(string text)
		{
			return new TextBlock
			{
				Text = text,
				Foreground = _primaryTextBrush,
				FontFamily = _bodyFontFamily,
				FontSize = 14.0,
				FontWeight = FontWeights.SemiBold,
				VerticalAlignment = VerticalAlignment.Center
			};
		}

		private static FrameworkElement CreateSectionHeader(string title, string? button = null, Action? pressed = null, double topMargin = 0.0)
		{
			Grid grid = new Grid
			{
				Margin = new Thickness(4.0, topMargin, 4.0, 10.0)
			};
			grid.Children.Add(CreateSectionTitle(title));
			if (button != null && pressed != null)
			{
				Button actionButton = IslandWindowHost.CreateTextButton(button, pressed);
				actionButton.HorizontalAlignment = HorizontalAlignment.Right;
				grid.Children.Add(actionButton);
			}
			return grid;
		}

		private static TextBlock CreateDescriptionText(string text)
		{
			return new TextBlock
			{
				Text = text,
				Foreground = _secondaryTextBrush,
				FontFamily = _bodyFontFamily,
				FontSize = 12.5,
				Margin = new Thickness(4.0, 6.0, 4.0, 0.0),
				TextWrapping = TextWrapping.Wrap
			};
		}

		private static Style CreateToolTipStyle()
		{
			System.Windows.Media.Color color = GetSurfaceColor();
			FrameworkElementFactory borderTemplate = new FrameworkElementFactory(typeof(Border));
			borderTemplate.SetValue(Border.BackgroundProperty, new SolidColorBrush(System.Windows.Media.Color.FromRgb(color.R, color.G, color.B)));
			borderTemplate.SetValue(Border.BorderBrushProperty, ControlBorderBrush);
			borderTemplate.SetValue(Border.BorderThicknessProperty, new Thickness(1.0));
			borderTemplate.SetValue(Border.CornerRadiusProperty, new CornerRadius(8.0));
			borderTemplate.SetValue(Border.PaddingProperty, new Thickness(9.0, 5.0, 9.0, 6.0));
			borderTemplate.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
			return new Style(typeof(ToolTip))
			{
				Setters =
				{
					(SetterBase)new Setter(Control.TemplateProperty, new ControlTemplate(typeof(ToolTip))
					{
						VisualTree = borderTemplate
					}),
					(SetterBase)new Setter(Control.ForegroundProperty, _primaryTextBrush),
					(SetterBase)new Setter(Control.FontFamilyProperty, _bodyFontFamily),
					(SetterBase)new Setter(Control.FontSizeProperty, 12.0),
					(SetterBase)new Setter(FrameworkElement.MaxWidthProperty, 420.0),
					(SetterBase)new Setter(ToolTip.HasDropShadowProperty, false)
				}
			};
		}

		private static bool HasTrimmedText(DependencyObject element)
		{
			if (element is TextBlock { TextTrimming: not TextTrimming.None, ActualWidth: > 0.0 } textBlock && IsTextOverflowing(textBlock))
			{
				return true;
			}
			for (int index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++)
			{
				if (HasTrimmedText(VisualTreeHelper.GetChild(element, index)))
				{
					return true;
				}
			}
			return false;
		}

		private static bool IsTextOverflowing(TextBlock textBlock)
		{
			FormattedText formattedText = new FormattedText(textBlock.Text, CultureInfo.CurrentUICulture, textBlock.FlowDirection, new Typeface(textBlock.FontFamily, textBlock.FontStyle, textBlock.FontWeight, textBlock.FontStretch), textBlock.FontSize, System.Windows.Media.Brushes.Black, VisualTreeHelper.GetDpi(textBlock).PixelsPerDip);
			if (textBlock.TextWrapping == TextWrapping.NoWrap)
			{
				return formattedText.Width > textBlock.ActualWidth + 0.5;
			}
			formattedText.MaxTextWidth = textBlock.ActualWidth;
			return formattedText.Height > textBlock.ActualHeight + 1.0;
		}
	}
}
