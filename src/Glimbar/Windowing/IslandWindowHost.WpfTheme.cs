using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static readonly Lazy<ControlTemplate> VerticalScrollBarTemplate = new(() =>
		(ControlTemplate)XamlReader.Parse("""
			<ControlTemplate
				xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
				xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
				TargetType="{x:Type ScrollBar}">
				<Grid Width="10" Background="Transparent">
					<Track x:Name="PART_Track" Orientation="Vertical" IsDirectionReversed="True">
						<Track.DecreaseRepeatButton>
							<RepeatButton
								Command="{x:Static ScrollBar.PageUpCommand}"
								CommandTarget="{Binding RelativeSource={RelativeSource TemplatedParent}}"
								Focusable="False"
								IsTabStop="False">
								<RepeatButton.Template>
									<ControlTemplate TargetType="{x:Type RepeatButton}">
										<Border Background="Transparent"/>
									</ControlTemplate>
								</RepeatButton.Template>
							</RepeatButton>
						</Track.DecreaseRepeatButton>
						<Track.Thumb>
							<Thumb Width="10" MinHeight="32" Focusable="False" IsTabStop="False">
								<Thumb.Template>
									<ControlTemplate TargetType="{x:Type Thumb}">
										<Border Background="Transparent">
											<Border
												x:Name="Bar"
												Width="4"
												HorizontalAlignment="Right"
												Margin="0,0,4,0"
												CornerRadius="2"
												Opacity="0.24"
												Background="{Binding Foreground, RelativeSource={RelativeSource AncestorType={x:Type ScrollBar}}}"/>
										</Border>
										<ControlTemplate.Triggers>
											<Trigger Property="IsMouseOver" Value="True">
												<Setter TargetName="Bar" Property="Opacity" Value="0.44"/>
											</Trigger>
											<Trigger Property="IsDragging" Value="True">
												<Setter TargetName="Bar" Property="Opacity" Value="0.60"/>
											</Trigger>
										</ControlTemplate.Triggers>
									</ControlTemplate>
								</Thumb.Template>
							</Thumb>
						</Track.Thumb>
						<Track.IncreaseRepeatButton>
							<RepeatButton
								Command="{x:Static ScrollBar.PageDownCommand}"
								CommandTarget="{Binding RelativeSource={RelativeSource TemplatedParent}}"
								Focusable="False"
								IsTabStop="False">
								<RepeatButton.Template>
									<ControlTemplate TargetType="{x:Type RepeatButton}">
										<Border Background="Transparent"/>
									</ControlTemplate>
								</RepeatButton.Template>
							</RepeatButton>
						</Track.IncreaseRepeatButton>
					</Track>
				</Grid>
			</ControlTemplate>
			"""));

	private static readonly Lazy<ControlTemplate> HorizontalScrollBarTemplate = new(() =>
		(ControlTemplate)XamlReader.Parse("""
			<ControlTemplate
				xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
				xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
				TargetType="{x:Type ScrollBar}">
				<Grid Height="10" Background="Transparent">
					<Track x:Name="PART_Track" Orientation="Horizontal" IsDirectionReversed="False">
						<Track.DecreaseRepeatButton>
							<RepeatButton
								Command="{x:Static ScrollBar.PageLeftCommand}"
								CommandTarget="{Binding RelativeSource={RelativeSource TemplatedParent}}"
								Focusable="False"
								IsTabStop="False">
								<RepeatButton.Template>
									<ControlTemplate TargetType="{x:Type RepeatButton}">
										<Border Background="Transparent"/>
									</ControlTemplate>
								</RepeatButton.Template>
							</RepeatButton>
						</Track.DecreaseRepeatButton>
						<Track.Thumb>
							<Thumb Height="10" MinWidth="32" Focusable="False" IsTabStop="False">
								<Thumb.Template>
									<ControlTemplate TargetType="{x:Type Thumb}">
										<Border Background="Transparent">
											<Border
												x:Name="Bar"
												Height="4"
												VerticalAlignment="Bottom"
												Margin="0,0,0,4"
												CornerRadius="2"
												Opacity="0.24"
												Background="{Binding Foreground, RelativeSource={RelativeSource AncestorType={x:Type ScrollBar}}}"/>
										</Border>
										<ControlTemplate.Triggers>
											<Trigger Property="IsMouseOver" Value="True">
												<Setter TargetName="Bar" Property="Opacity" Value="0.44"/>
											</Trigger>
											<Trigger Property="IsDragging" Value="True">
												<Setter TargetName="Bar" Property="Opacity" Value="0.60"/>
											</Trigger>
										</ControlTemplate.Triggers>
									</ControlTemplate>
								</Thumb.Template>
							</Thumb>
						</Track.Thumb>
						<Track.IncreaseRepeatButton>
							<RepeatButton
								Command="{x:Static ScrollBar.PageRightCommand}"
								CommandTarget="{Binding RelativeSource={RelativeSource TemplatedParent}}"
								Focusable="False"
								IsTabStop="False">
								<RepeatButton.Template>
									<ControlTemplate TargetType="{x:Type RepeatButton}">
										<Border Background="Transparent"/>
									</ControlTemplate>
								</RepeatButton.Template>
							</RepeatButton>
						</Track.IncreaseRepeatButton>
					</Track>
				</Grid>
			</ControlTemplate>
			"""));

	private static void ApplyWindowThemeResources(Window window)
	{
		window.Resources[typeof(ToolTip)] = CreateToolTipStyle();
		window.Resources[typeof(ScrollBar)] = CreateScrollBarStyle();
		window.Resources[typeof(ListBoxItem)] = CreateListBoxItemStyle();
		window.Resources[typeof(ContextMenu)] = CreateContextMenuStyle();
		window.Resources[typeof(MenuItem)] = CreateMenuItemStyle();
		window.Resources[typeof(Separator)] = CreateMenuSeparatorStyle();
		window.Resources[typeof(TextBox)] = CreateTextBoxStyle();
		window.Resources[typeof(PasswordBox)] = CreatePasswordBoxStyle();
		Style focusRing = CreateFocusRingStyle();
		window.Resources[typeof(Button)] = CreateFocusVisualStyle(typeof(Button), focusRing);
		window.Resources[typeof(ToggleButton)] = CreateFocusVisualStyle(typeof(ToggleButton), focusRing);
		window.Resources[typeof(ToggleSwitch)] = CreateFocusVisualStyle(typeof(ToggleSwitch), focusRing);
		window.Resources[typeof(ComboBox)] = CreateFocusVisualStyle(typeof(ComboBox), suppressFocusVisual: true);
	}

	private static Style CreateScrollBarStyle()
	{
		var style = new Style(typeof(ScrollBar));
		style.Setters.Add(new Setter(Control.ForegroundProperty, _themeForegroundBrush));
		style.Setters.Add(new Setter(Control.TemplateProperty, VerticalScrollBarTemplate.Value));
		style.Setters.Add(new Setter(FrameworkElement.WidthProperty, 10.0));
		style.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, 0.0));
		style.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 0.0));
		style.Setters.Add(new Setter(UIElement.FocusableProperty, false));
		style.Setters.Add(new Setter(Control.IsTabStopProperty, false));
		style.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));
		style.Triggers.Add(new Trigger
		{
			Property = ScrollBar.OrientationProperty,
			Value = Orientation.Horizontal,
			Setters =
			{
				new Setter(FrameworkElement.WidthProperty, double.NaN),
				new Setter(FrameworkElement.HeightProperty, 10.0),
				new Setter(FrameworkElement.MinWidthProperty, 0.0),
				new Setter(FrameworkElement.MinHeightProperty, 0.0),
				new Setter(Control.TemplateProperty, HorizontalScrollBarTemplate.Value)
			}
		});
		return style;
	}

	private static Style CreateListBoxItemStyle()
	{
		var itemBackground = new FrameworkElementFactory(typeof(Border), "ItemBackground");
		itemBackground.SetValue(Border.CornerRadiusProperty, new CornerRadius(6.0));
		itemBackground.SetValue(Border.BackgroundProperty, Brushes.Transparent);
		itemBackground.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
		var content = new FrameworkElementFactory(typeof(ContentPresenter));
		content.SetValue(ContentPresenter.ContentSourceProperty, "Content");
		content.SetValue(FrameworkElement.HorizontalAlignmentProperty,
			new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
		content.SetValue(FrameworkElement.VerticalAlignmentProperty,
			new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
		itemBackground.AppendChild(content);

		var template = new ControlTemplate(typeof(ListBoxItem)) { VisualTree = itemBackground };
		template.Triggers.Add(WhenTrue(UIElement.IsMouseOverProperty,
			new Setter(Border.BackgroundProperty, _rowHoverBackgroundBrush, "ItemBackground")));
		template.Triggers.Add(WhenTrue(ListBoxItem.IsSelectedProperty,
			new Setter(Border.BackgroundProperty, _rowSelectedBackgroundBrush, "ItemBackground")));
		template.Triggers.Add(new MultiTrigger
		{
			Conditions =
			{
				new Condition(ListBoxItem.IsSelectedProperty, true),
				new Condition(UIElement.IsMouseOverProperty, true)
			},
			Setters = { new Setter(Border.BackgroundProperty, _rowSelectedBackgroundBrush, "ItemBackground") }
		});
		template.Triggers.Add(new Trigger
		{
			Property = UIElement.IsEnabledProperty,
			Value = false,
			Setters = { new Setter(UIElement.OpacityProperty, 0.45) }
		});

		var style = new Style(typeof(ListBoxItem));
		style.Setters.Add(new Setter(Control.ForegroundProperty, _primaryTextBrush));
		style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
		style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0.0)));
		style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8.0, 6.0, 8.0, 6.0)));
		style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
		style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
		style.Setters.Add(new Setter(Control.TemplateProperty, template));
		style.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));
		return style;
	}

	private static Style CreateContextMenuStyle()
	{
		var border = new FrameworkElementFactory(typeof(Border));
		border.SetValue(Border.BackgroundProperty, _windowSurfaceBrush);
		border.SetValue(Border.BorderBrushProperty, _controlBorderBrush);
		border.SetValue(Border.BorderThicknessProperty, new Thickness(1.0));
		border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8.0));
		border.SetValue(Border.PaddingProperty, new Thickness(4.0));
		border.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));

		var style = new Style(typeof(ContextMenu));
		style.Setters.Add(new Setter(Control.TemplateProperty,
			new ControlTemplate(typeof(ContextMenu)) { VisualTree = border }));
		style.Setters.Add(new Setter(Control.BackgroundProperty, _windowSurfaceBrush));
		style.Setters.Add(new Setter(Control.ForegroundProperty, _primaryTextBrush));
		style.Setters.Add(new Setter(Control.FontFamilyProperty, _bodyFontFamily));
		style.Setters.Add(new Setter(Control.FontSizeProperty, 12.5));
		style.Setters.Add(new Setter(ContextMenu.HasDropShadowProperty, false));
		style.Setters.Add(new Setter(ItemsControl.ItemsPanelProperty, new ItemsPanelTemplate(
			new FrameworkElementFactory(typeof(StackPanel)))));
		return style;
	}

	private static Style CreateMenuItemStyle()
	{
		var root = new FrameworkElementFactory(typeof(Border), "Root");
		root.SetValue(Border.CornerRadiusProperty, new CornerRadius(6.0));
		root.SetValue(Border.BackgroundProperty, Brushes.Transparent);
		root.SetValue(FrameworkElement.MinWidthProperty, 148.0);

		var gesture = new FrameworkElementFactory(typeof(TextBlock));
		gesture.SetValue(TextBlock.TextProperty, new TemplateBindingExtension(MenuItem.InputGestureTextProperty));
		gesture.SetValue(TextElement.ForegroundProperty, _mutedTextBrush);
		gesture.SetValue(TextElement.FontSizeProperty, 11.5);
		gesture.SetValue(FrameworkElement.MarginProperty, new Thickness(20.0, 0.0, 4.0, 0.0));
		gesture.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

		var header = new FrameworkElementFactory(typeof(ContentPresenter));
		header.SetValue(ContentPresenter.ContentSourceProperty, "Header");
		header.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
		header.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

		var layout = new FrameworkElementFactory(typeof(DockPanel));
		gesture.SetValue(DockPanel.DockProperty, Dock.Right);
		layout.AppendChild(gesture);
		layout.AppendChild(header);
		root.AppendChild(layout);

		var template = new ControlTemplate(typeof(MenuItem)) { VisualTree = root };
		template.Triggers.Add(WhenTrue(MenuItem.IsHighlightedProperty,
			new Setter(Border.BackgroundProperty, _rowHoverBackgroundBrush, "Root")));
		template.Triggers.Add(new Trigger
		{
			Property = UIElement.IsEnabledProperty,
			Value = false,
			Setters = { new Setter(UIElement.OpacityProperty, 0.45) }
		});

		var style = new Style(typeof(MenuItem));
		style.Setters.Add(new Setter(Control.TemplateProperty, template));
		style.Setters.Add(new Setter(Control.ForegroundProperty, _primaryTextBrush));
		style.Setters.Add(new Setter(Control.FontFamilyProperty, _bodyFontFamily));
		style.Setters.Add(new Setter(Control.FontSizeProperty, 12.5));
		style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8.0, 5.0, 8.0, 5.0)));
		style.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));
		return style;
	}

	private static Style CreateMenuSeparatorStyle()
	{
		var line = new FrameworkElementFactory(typeof(Border));
		line.SetValue(Border.HeightProperty, 1.0);
		line.SetValue(Border.MarginProperty, new Thickness(6.0, 4.0, 6.0, 4.0));
		line.SetValue(Border.BackgroundProperty, _rowSelectedBackgroundBrush);
		var style = new Style(typeof(Separator));
		style.Setters.Add(new Setter(Control.TemplateProperty,
			new ControlTemplate(typeof(Separator)) { VisualTree = line }));
		return style;
	}

	private static ContextMenu CreateTextContextMenu(Control target, bool readOnly = false, bool password = false)
	{
		var menu = new ContextMenu { Style = CreateContextMenuStyle() };
		Style itemStyle = CreateMenuItemStyle();
		Style separatorStyle = CreateMenuSeparatorStyle();
		void Add(string label, ICommand command, string gesture)
		{
			menu.Items.Add(new MenuItem
			{
				Header = GlimbarLocalization.Translate(label),
				Style = itemStyle,
				Command = command,
				CommandTarget = target,
				InputGestureText = gesture
			});
		}
		void AddSeparator() => menu.Items.Add(new Separator { Style = separatorStyle });

		if (password)
		{
			Add("Paste", ApplicationCommands.Paste, "Ctrl+V");
			AddSeparator();
			Add("Select all", ApplicationCommands.SelectAll, "Ctrl+A");
		}
		else if (readOnly)
		{
			Add("Copy", ApplicationCommands.Copy, "Ctrl+C");
			AddSeparator();
			Add("Select all", ApplicationCommands.SelectAll, "Ctrl+A");
		}
		else
		{
			Add("Undo", ApplicationCommands.Undo, "Ctrl+Z");
			Add("Redo", ApplicationCommands.Redo, "Ctrl+Y");
			AddSeparator();
			Add("Cut", ApplicationCommands.Cut, "Ctrl+X");
			Add("Copy", ApplicationCommands.Copy, "Ctrl+C");
			Add("Paste", ApplicationCommands.Paste, "Ctrl+V");
			Add("Delete", ApplicationCommands.Delete, "Del");
			AddSeparator();
			Add("Select all", ApplicationCommands.SelectAll, "Ctrl+A");
		}
		return menu;
	}

	private static void ApplyTextContextMenu(TextBox textBox) =>
		textBox.ContextMenu = CreateTextContextMenu(textBox, textBox.IsReadOnly);

	private static void ApplyPasswordContextMenu(PasswordBox passwordBox) =>
		passwordBox.ContextMenu = CreateTextContextMenu(passwordBox, password: true);

	private static Style CreateTextBoxStyle()
	{
		var style = new Style(typeof(TextBox));
		style.Setters.Add(new Setter(Control.TemplateProperty, CreateTextBoxTemplate(8.0)));
		style.Setters.Add(new Setter(Control.BackgroundProperty, _rowSubtleBackgroundBrush));
		style.Setters.Add(new Setter(Control.ForegroundProperty, _primaryTextBrush));
		style.Setters.Add(new Setter(Control.BorderBrushProperty, _controlBorderBrush));
		style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1.0)));
		style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8.0, 5.0, 8.0, 5.0)));
		style.Setters.Add(new Setter(Control.FontFamilyProperty, _bodyFontFamily));
		style.Setters.Add(new Setter(Control.FontSizeProperty, 12.0));
		style.Setters.Add(new Setter(TextBoxBase.CaretBrushProperty, _primaryTextBrush));
		style.Setters.Add(new Setter(TextBoxBase.SelectionBrushProperty, _highlightBrush));
		style.Setters.Add(new Setter(TextBoxBase.SelectionTextBrushProperty, _onAccentTextBrush));
		style.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));
		return style;
	}

	private static Style CreatePasswordBoxStyle()
	{
		var style = new Style(typeof(PasswordBox));
		style.Setters.Add(new Setter(Control.TemplateProperty, CreatePasswordBoxTemplate(8.0)));
		style.Setters.Add(new Setter(Control.BackgroundProperty, _rowSubtleBackgroundBrush));
		style.Setters.Add(new Setter(Control.ForegroundProperty, _primaryTextBrush));
		style.Setters.Add(new Setter(Control.BorderBrushProperty, _controlBorderBrush));
		style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1.0)));
		style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8.0, 5.0, 8.0, 5.0)));
		style.Setters.Add(new Setter(Control.FontFamilyProperty, _bodyFontFamily));
		style.Setters.Add(new Setter(Control.FontSizeProperty, 12.0));
		style.Setters.Add(new Setter(PasswordBox.CaretBrushProperty, _primaryTextBrush));
		style.Setters.Add(new Setter(PasswordBox.SelectionBrushProperty, _highlightBrush));
		style.Setters.Add(new Setter(PasswordBox.SelectionTextBrushProperty, _onAccentTextBrush));
		style.Setters.Add(new Setter(PasswordBox.SelectionOpacityProperty, 0.65));
		style.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));
		return style;
	}

	private static Style CreateFocusRingStyle()
	{
		var edge = new FrameworkElementFactory(typeof(Border));
		edge.SetValue(Border.CornerRadiusProperty, new CornerRadius(8.0));
		edge.SetValue(Border.BorderBrushProperty, _highlightBrush);
		edge.SetValue(Border.BorderThicknessProperty, new Thickness(1.5));
		edge.SetValue(FrameworkElement.MarginProperty, new Thickness(-1.0));
		edge.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
		return new Style(typeof(Control))
		{
			Setters =
			{
				new Setter(Control.TemplateProperty,
					new ControlTemplate(typeof(Control)) { VisualTree = edge })
			}
		};
	}

	private static Style CreateFocusVisualStyle(Type targetType, Style? focusRing = null, bool suppressFocusVisual = false)
	{
		var style = new Style(targetType);
		style.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty,
			suppressFocusVisual ? null : focusRing ?? CreateFocusRingStyle()));
		return style;
	}
}
