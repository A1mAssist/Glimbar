using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Glimbar.Core.Agents.Activity;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App.Features.Taskbar;

// Content is measured only at its target size. The spring animates the plate and its
// rounded viewport, never stretching text or changing the layout of the controls.
internal sealed partial class TrayCardView : Grid
{
	private readonly WindowControlFactory _controls;
	private readonly Brush _onAccent;
	private readonly Grid _viewport = new();
	private readonly RectangleGeometry _clip = new();
	private readonly TranslateTransform _shift = new();
	private readonly Border _shadow;
	private ThemeService Theme => _controls.Theme;
	private Brush Accent => Theme.AccentTextBrush;
	private const double Radius = 20;
	internal readonly Border Plate = new();
	internal readonly StackPanel Body = new();
	internal readonly StackPanel List = new();
	internal readonly ScrollViewer Scroll;
	internal readonly Action Dismiss;
	internal bool Active { get; private set; } = true;
	internal event Action? Released;

	internal TrayCardView(ThemePalette palette, TrayCardKind kind, WindowIconService icons, Action dismiss, bool menu = true)
	{
		Dismiss = dismiss;
		_controls = new WindowControlFactory(new ThemeService(icons), icons);
		Theme.ApplyThemePalette(palette);
		var on = palette.OnAccent;
		_onAccent = ThemeService.CreateRgbBrush(on.Red, on.Green, on.Blue);
		TextBlock.SetFontFamily(this, Theme.BodyFontFamily);
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
		UseLayoutRounding = SnapsToDevicePixels = true;
		Width = menu && kind == TrayCardKind.Sound ? 320 : 352;
		var ink = ThemePalette.ToRgb(Theme.LightSurface ? SKColors.Black : new SKColor(239, 237, 232));
		Color Lift(double amount)
		{
			var rgb = ColorMath.Blend(ThemePalette.ToRgb(palette.Pill), ink, amount);
			return Color.FromArgb(palette.Glass ? (byte)235 : (byte)255, rgb.R, rgb.G, rgb.B);
		}
		Plate.Background = new LinearGradientBrush(Lift(Theme.LightSurface ? .01 : .08), Lift(.035), 68);
		Plate.BorderBrush = Theme.ControlBorderBrush;
		Plate.BorderThickness = new Thickness(1);
		Plate.CornerRadius = new CornerRadius(Radius);
		_shadow = new Border
		{
			CornerRadius = Plate.CornerRadius,
			Background = Brushes.Black,
			Opacity = menu ? .24 : 0,
			IsHitTestVisible = false,
			Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Color = Colors.Black }
		};
		Children.Add(new Canvas { Children = { _shadow, Plate } });
		Body.Margin = kind == TrayCardKind.Sound ? new Thickness(12, 12, 12, 10) : new Thickness(15, 13, 15, 14);
		Body.RenderTransform = _shift;
		_viewport.Children.Add(Body);
		_viewport.Clip = _clip;
		Children.Add(_viewport);
		Scroll = new ScrollViewer
		{
			Template = ScrollTemplate,
			Foreground = Theme.MutedTextBrush,
			Content = List,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			MaxHeight = kind switch { TrayCardKind.Calendar => 142, TrayCardKind.Sound => 160, TrayCardKind.ControlCenter => 195, _ => 294 },
			MinHeight = kind switch { TrayCardKind.Calendar => 44, TrayCardKind.Sound => 36, _ => 38 }
		};
		SizeChanged += (_, _) => SetFrame(ActualWidth, ActualHeight, 1, 0);
	}

	internal void SetFrame(double width, double height, double reveal, double shift)
	{
		Plate.Width = _shadow.Width = width;
		Plate.Height = _shadow.Height = height;
		_clip.Rect = new Rect(0, 0, width, height);
		_clip.RadiusX = _clip.RadiusY = Radius;
		_shift.X = shift;
		_shift.Y = shift == 0 ? -8 * (1 - reveal) : 0;
		_viewport.Opacity = reveal;
	}

	internal void Release()
	{
		Active = false;
		IsHitTestVisible = false;
		IsEnabled = false;
		Plate.Visibility = _shadow.Visibility = Visibility.Hidden;
		Released?.Invoke();
		Released = null;
	}

	internal static bool Chinese => GlimbarLocalization.CurrentLanguage.Code == "zh-Hans";
	internal static string L(string zh, string en) => Chinese ? zh : en;
	private FrameworkElement Icon(GlimbarIcon kind, double size, Brush? ink = null) =>
		_controls.CreateGlimbarIconShape(kind, size, ink ?? Theme.PrimaryTextBrush);

	private TextBlock Label(string value, int size = 13, bool bold = false) => new()
	{
		Text = value,
		FontSize = size,
		Foreground = bold ? Theme.PrimaryTextBrush : Theme.SecondaryTextBrush,
		FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
		TextWrapping = TextWrapping.Wrap,
		VerticalAlignment = VerticalAlignment.Center,
		Margin = new Thickness(3, 2, 3, 2)
	};

	private CompactSlider MeterSlider(string label)
	{
		var slider = new CompactSlider(0, 0, 100, Theme.CompactSliderTheme with { Accent = Theme.HighlightBrush })
		{
			Width = double.NaN, Height = 30, VerticalAlignment = VerticalAlignment.Center
		};
		AutomationProperties.SetName(slider, label);
		return slider;
	}

	private Border Tap(string text, Action act, bool selected = false)
	{
		var t = Label(text, 13, true);
		t.HorizontalAlignment = HorizontalAlignment.Center;
		var b = new Border
		{
			Child = t,
			CornerRadius = new CornerRadius(10),
			MinWidth = 30,
			Padding = new Thickness(2),
			Margin = new Thickness(1),
			Background = selected ? Theme.RowSelectedBackgroundBrush : Brushes.Transparent
		};
		BindAction(b, text, act);
		return b;
	}

	private void BindAction(Border row, string name, Action action)
	{
		var normal = row.Background;
		row.Focusable = true;
		row.Cursor = Cursors.Hand;
		AutomationProperties.SetName(row, name);
		void Highlight() => row.Background = row.IsMouseOver || row.IsKeyboardFocused ? Theme.RowHoverBackgroundBrush : normal;
		row.MouseEnter += (_, _) => Highlight();
		row.MouseLeave += (_, _) => Highlight();
		row.IsKeyboardFocusedChanged += (_, _) => Highlight();
		row.KeyDown += (_, e) =>
		{
			if (!e.Handled && e.Key is Key.Space or Key.Enter)
			{
				e.Handled = true;
				action();
			}
		};
		row.MouseLeftButtonUp += (_, e) =>
		{
			e.Handled = true;
			action();
		};
	}

	private void NoticeRow(string title, string detail, Action open, Action? remove = null, ImageSource? icon = null)
	{
		var content = new StackPanel();
		var header = new DockPanel();
		if (remove != null)
		{
			var x = Tap("×", remove);
			DockPanel.SetDock(x, Dock.Right);
			header.Children.Add(x);
		}
		if (icon != null)
		{
			header.Children.Add(new Image { Source = icon, Width = 22, Height = 22, Margin = new Thickness(0, 0, 8, 0) });
		}
		var caption = Label(title, 13, true);
		caption.TextTrimming = TextTrimming.CharacterEllipsis;
		caption.TextWrapping = TextWrapping.NoWrap;
		header.Children.Add(caption);
		content.Children.Add(header);
		if (detail.Length > 0)
		{
			var note = Label(detail, 12);
			note.LineHeight = 18;
			content.Children.Add(note);
		}
		var row = new Border
		{
			Child = content,
			Background = Theme.RowSubtleBackgroundBrush,
			CornerRadius = new CornerRadius(13),
			Padding = new Thickness(9, 6, 9, 7),
			Margin = new Thickness(0, 3, 3, 3)
		};
		BindAction(row, title, open);
		List.Children.Add(row);
	}
}
