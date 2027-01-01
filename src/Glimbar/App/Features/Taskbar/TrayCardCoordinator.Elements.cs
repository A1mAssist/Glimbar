using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Glimbar.App.Features.Notifications;
using Glimbar.Core.Agents.Activity;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App.Features.Taskbar;

// Content is measured only at its target size. The spring animates the plate and its
// rounded viewport, never stretching text or changing the layout of the controls.
internal sealed partial class TrayCardView : Grid
{
	// Only this drawing changes size. Resizing WPF borders would relayout the host every frame.
	internal sealed class MenuPlate(RectangleGeometry clip, bool shadow, Brush background, Brush border) : FrameworkElement
	{
		private static readonly Pen[] Rim = [Stroke(18), Stroke(13), Stroke(9), Stroke(6), Stroke(3), Stroke(1)];
		internal Brush Background { get; } = background;
		internal Pen Outline { get; } = new(border, 1);

		private static Pen Stroke(byte alpha)
		{
			var pen = new Pen(ThemeService.CreateArgbBrush(0, 0, 0, alpha), 2);
			pen.Freeze();
			return pen;
		}

		protected override void OnRender(DrawingContext context)
		{
			var bounds = clip.Rect;
			if (bounds.Width < 1 || bounds.Height < 1) return;
			double radius = clip.RadiusX;
			if (shadow)
			{
				var rim = bounds;
				rim.Offset(0, 1);
				double r = radius;
				foreach (var pen in Rim)
				{
					context.DrawRoundedRectangle(null, pen, rim, r, r);
					rim.Inflate(2, 2);
					r += 2;
				}
			}
			// Like Border, leave the translucent rim over the backdrop, not over the tint.
			bounds.Inflate(-.5, -.5);
			context.DrawRoundedRectangle(null, Outline, bounds, radius, radius);
			if (bounds.Width <= 1 || bounds.Height <= 1) return;
			bounds.Inflate(-.5, -.5);
			context.DrawRoundedRectangle(Background, null, bounds, radius - .5, radius - .5);
		}
	}

	private readonly WindowControlFactory _controls;
	private readonly Brush _onAccent;
	private readonly Grid _viewport = new() { Background = Brushes.Transparent };
	private readonly RectangleGeometry _clip = new();
	private readonly TranslateTransform _position = new();
	private readonly TranslateTransform _shift = new();
	private bool _springOwnsFrame;
	private ThemeService Theme => _controls.Theme;
	private Brush Accent => Theme.AccentTextBrush;
	private readonly bool _menu;
	internal readonly MenuPlate Plate;
	internal readonly StackPanel Body = new();
	internal readonly StackPanel List = new();
	internal readonly ScrollViewer Scroll;
	internal readonly Action Dismiss;
	internal bool Active { get; private set; } = true;
	internal event Action? Released;

	internal TrayCardView(ThemePalette palette, TrayCardKind kind, WindowIconService icons, Action dismiss, bool menu = true)
	{
		Dismiss = dismiss;
		_menu = menu;
		_controls = new WindowControlFactory(new ThemeService(icons), icons);
		if (menu) Theme.ApplyMenuPalette(palette);
		else Theme.ApplyThemePalette(palette);
		Resources[typeof(ToolTip)] = Theme.CreateToolTipStyle();
		var on = palette.OnAccent;
		_onAccent = ThemeService.CreateRgbBrush(on.Red, on.Green, on.Blue);
		TextBlock.SetFontFamily(this, Theme.BodyFontFamily);
		TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
		UseLayoutRounding = SnapsToDevicePixels = true;
		bool compact = kind is TrayCardKind.Sound or TrayCardKind.Battery or TrayCardKind.Network or TrayCardKind.Bluetooth or TrayCardKind.Input;
		Width = menu && compact ? 320 : 352;
		var ink = ThemePalette.ToRgb(Theme.LightSurface ? SKColors.Black : new SKColor(239, 237, 232));
		Color Lift(double amount)
		{
			var rgb = ColorMath.Blend(ThemePalette.ToRgb(palette.Pill), ink, amount);
			return Color.FromArgb(!menu && palette.Glass ? (byte)235 : (byte)255, rgb.R, rgb.G, rgb.B);
		}
		var background = menu
			? new LinearGradientBrush(Lift(Theme.LightSurface ? 0 : .06), Lift(Theme.LightSurface ? .035 : .025), 90)
			: new LinearGradientBrush(Lift(Theme.LightSurface ? .01 : .08), Lift(.035), 68);
		RenderTransform = _position;
		Plate = new MenuPlate(_clip, menu, background, Theme.ControlBorderBrush) { IsHitTestVisible = false };
		Children.Add(Plate);
		Body.Margin = menu ? new Thickness(15, 14, 15, 14)
			: compact ? new Thickness(12, 12, 12, 10) : new Thickness(15, 13, 15, 14);
		Body.RenderTransform = _shift;
		_viewport.Children.Add(Body);
		_viewport.Clip = _clip;
		Children.Add(_viewport);
		_notificationList = kind == TrayCardKind.Notifications ? new NotificationList() : null;
		Scroll = _notificationList?.Scroll ?? new ScrollViewer { Content = List };
		Scroll.Template = ScrollTemplate;
		Scroll.Foreground = Theme.MutedTextBrush;
		Scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
		Scroll.MaxHeight = kind switch { TrayCardKind.Calendar => 142, TrayCardKind.Sound => 160, TrayCardKind.ControlCenter => 195, _ => 294 };
		Scroll.MinHeight = kind switch { TrayCardKind.Calendar => 44, TrayCardKind.Sound => 36, _ => 38 };
		SizeChanged += (_, _) =>
		{
			// WPF can finish arranging a new page after the spring has already hidden its text.
			if (!_springOwnsFrame) SizePlate(ActualWidth, ActualHeight);
		};
	}

	internal void SetMenuGlass(bool enabled)
	{
		if (!_menu) return;
		// Keep the text and controls opaque. Only the plate lets the live backdrop through.
		double opacity = enabled ? (Theme.LightSurface ? .68 : .70) + (LiquidGlassShader.NativeTintOpacity - .4f) / 3 : 1;
		if (Plate.Background.Opacity == opacity) return;
		Plate.Background.Opacity = opacity;
		Plate.Outline.Brush = enabled
			? ThemeService.CreateArgbBrush(255, 255, 255, Theme.LightSurface ? (byte)115 : (byte)32)
			: Theme.ControlBorderBrush;
	}

	internal GlassBackdropShape BackdropShape(double left, double top, double unit) =>
		GlassBackdropShape.RoundedRect(SKRect.Create((float)(left * unit), (float)(top * unit),
			(float)(_clip.Rect.Width * unit), (float)(_clip.Rect.Height * unit)), (float)(_clip.RadiusX * unit));

	private void SizePlate(double width, double height)
	{
		if (_clip.Rect.Width == width && _clip.Rect.Height == height) return;
		_clip.Rect = new Rect(0, 0, width, height);
		// Keep the same curvature as the island at the spring's current width, even mid-switch.
		var metrics = IslandMetrics.Default;
		double radius = _menu ? Math.Min(height / 2, Math.Clamp(width * metrics.ExpandedRadius / metrics.ExpandedWidth, 14, metrics.ExpandedRadius)) : 20;
		_clip.RadiusX = _clip.RadiusY = radius;
		if (Active) Plate.InvalidateVisual();
	}

	internal void SetFrame(double width, double height, double reveal, double shift, double left = 0, double top = 0)
	{
		_springOwnsFrame = true;
		_position.X = left;
		_position.Y = top;
		SizePlate(width, height);
		_shift.X = shift;
		_shift.Y = shift == 0 ? -8 * (1 - reveal) : 0;
		_viewport.Opacity = reveal;
	}

	internal void Release()
	{
		Active = false;
		IsHitTestVisible = false;
		IsEnabled = false;
		Plate.Visibility = Visibility.Hidden;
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

	private void Settings(string uri)
	{
		Dismiss();
		NotificationCoordinator.OpenPath(uri);
	}

	internal void DesktopMenu(IReadOnlyList<TrayMenuItem> items, bool animate, double textSize, Action<int> select)
	{
		var scale = SettingValueCoercion.CoerceSpeed(textSize, AccessibilitySettings.GetTextScalePercent());
		Width = Math.Min(352, Math.Ceiling(220 * scale));
		Body.Margin = new Thickness(8);
		Body.LayoutTransform = new ScaleTransform(scale, scale);
		Body.FlowDirection = GlimbarLocalization.CurrentLanguage.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
		var hover = ((SolidColorBrush)Theme.RowHoverBackgroundBrush).Color;
		var idle = Color.FromArgb(0, hover.R, hover.G, hover.B);
		var accent = ((SolidColorBrush)Accent).Color;
		void Run(int id, FrameworkElement row)
		{
			Dismiss();
			select(id);
		}
		foreach (var item in items)
		{
			Body.Children.Add(item.IsSeparator ? Separator() :
				TrayMenuService.CreateTrayMenuItem(_controls, item, animate, false, hover, idle, accent, Run));
		}
	}

	private Border Separator() => new()
	{
		Height = 1, Background = _menu ? Theme.RowSubtleBackgroundBrush : Theme.RowHoverBackgroundBrush, Margin = new Thickness(7, 6, 7, 5)
	};

	private DockPanel Heading(GlimbarIcon icon, string title, FrameworkElement? accessory = null) =>
		Heading(Icon(icon, 19, _menu ? Theme.PrimaryTextBrush : Accent), title, accessory);

	private DockPanel Heading(FrameworkElement glyph, string title, FrameworkElement? accessory)
	{
		var row = new DockPanel { Margin = new Thickness(9, 2, 8, 6), MinHeight = 28 };
		glyph.Margin = new Thickness(0, 0, 7, 0);
		row.Children.Add(glyph);
		if (accessory != null)
		{
			DockPanel.SetDock(accessory, Dock.Right);
			row.Children.Add(accessory);
		}
		row.Children.Add(Label(title, 16, true));
		Body.Children.Add(row);
		return row;
	}

	private ToggleSwitch RadioHeading(GlimbarIcon icon, string title, Action toggle)
	{
		var button = new ToggleSwitch(false, Theme.ToggleTheme) { LayoutTransform = new ScaleTransform(.8, .8) };
		AutomationProperties.SetName(button, title);
		button.Toggled += _ => toggle();
		Heading(icon, title, button);
		return button;
	}

	private TextBlock Footer(GlimbarIcon icon, string text, Action action)
	{
		var (button, caption) = FooterRow(icon, text, Icon(GlimbarIcon.ChevronRight, 13, Theme.MutedTextBrush));
		BindAction(button, text, action);
		return caption;
	}

	private (Border Button, TextBlock Caption) FooterRow(GlimbarIcon icon, string text, FrameworkElement arrow, TextBlock? detail = null)
	{
		var row = new DockPanel { Margin = new Thickness(10, 0, 10, 0) };
		row.Children.Add(Icon(icon, 15, Theme.SecondaryTextBrush));
		DockPanel.SetDock(arrow, Dock.Right);
		row.Children.Add(arrow);
		var caption = Label(text);
		caption.Foreground = Theme.PrimaryTextBrush;
		caption.Margin = new Thickness(10, 0, 0, 0);
		row.Children.Add(caption);
		if (detail != null)
		{
			detail.Margin = new Thickness(4, 0, 8, 0);
			row.Children.Add(detail);
		}
		var button = new Border { Height = 32, Child = row, Background = Brushes.Transparent, CornerRadius = new CornerRadius(9) };
		Body.Children.Add(button);
		return (button, caption);
	}

	private void Choice(GlimbarIcon icon, string name, bool selected, Action? select, string? tip = null, string? detail = null, string? subtitle = null)
	{
		var row = new DockPanel { Margin = new Thickness(9, 0, 10, 0) };
		row.Children.Add(Icon(icon, 17, selected ? Accent : Theme.SecondaryTextBrush));
		if (detail != null || selected)
		{
			var end = detail != null ? Label(detail, 11) : Icon(GlimbarIcon.Check, 16, Accent);
			DockPanel.SetDock(end, Dock.Right);
			row.Children.Add(end);
		}
		var label = Label(name, 13, selected && !_menu);
		label.Foreground = Theme.PrimaryTextBrush;
		label.Margin = new Thickness(10, 0, 4, 0);
		label.TextWrapping = TextWrapping.NoWrap;
		label.TextTrimming = TextTrimming.CharacterEllipsis;
		if (subtitle == null) row.Children.Add(label);
		else
		{
			var caption = Label(subtitle, 12);
			caption.TextWrapping = TextWrapping.NoWrap;
			caption.TextTrimming = TextTrimming.CharacterEllipsis;
			label.Margin = caption.Margin = new Thickness(0);
			row.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 4, 0), Children = { label, caption } });
		}
		var item = new Border
		{
			Child = row, Height = subtitle == null ? 36 : 48, Margin = new Thickness(0, 1, 0, 1), CornerRadius = new CornerRadius(_menu ? 14 : 10),
			Background = selected ? Theme.RowSelectedBackgroundBrush : Brushes.Transparent, ToolTip = tip ?? name
		};
		string accessibleName = subtitle == null ? name : tip ?? name + " · " + subtitle;
		if (select != null) BindAction(item, detail != null ? accessibleName + " · " + detail : selected ? accessibleName + L("，已选择", ", selected") : accessibleName, select);
		else item.IsEnabled = false;
		List.Children.Add(item);
	}

	private CompactSlider MeterSlider(string label)
	{
		var slider = new CompactSlider(0, 0, 100, Theme.CompactSliderTheme with { Accent = Theme.HighlightBrush })
		{
			Width = double.NaN, Height = 30, VerticalAlignment = VerticalAlignment.Center
		};
		AutomationProperties.SetName(slider, label);
		return slider;
	}

	private Border Tap(string text, Action act, bool selected = false, Brush? background = null)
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
			Background = selected ? Theme.RowSelectedBackgroundBrush : background ?? Brushes.Transparent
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

	private Border NoticeGroupHeading(NotificationRow item, Action collapse, Action clear)
	{
		var panel = new DockPanel();
		string text = L("清除此组", "Clear group");
		var remove = Tap(text + " · " + item.Title, clear);
		remove.Child = Label(text, 12);
		remove.Margin = new Thickness(16, 1, 1, 1);
		DockPanel.SetDock(remove, Dock.Right);
		panel.Children.Add(remove);
		var arrow = Icon(GlimbarIcon.ChevronUp, 14);
		DockPanel.SetDock(arrow, Dock.Right);
		panel.Children.Add(arrow);
		panel.Children.Add(NotificationImage(item));
		var title = ColorEmojiText.Apply(Label($"{item.Title} ({item.GroupCount})", 13, true));
		title.TextTrimming = TextTrimming.CharacterEllipsis;
		title.TextWrapping = TextWrapping.NoWrap;
		panel.Children.Add(title);
		var row = new Border { Child = panel, MinHeight = 32, Padding = new Thickness(7, 0, 4, 0), Background = Brushes.Transparent, CornerRadius = new CornerRadius(9) };
		BindAction(row, L("收起", "Collapse") + " · " + item.Title, collapse);
		return row;
	}

	private Border NoticeRow(NotificationRow item, Action expand, Action open, Action remove)
	{
		var time = new DateTimeOffset(item.UtcTicks, TimeSpan.Zero).LocalDateTime;
		string stamp = time.ToString(time.Date == DateTime.Today ? "HH:mm" : "MM/dd HH:mm");
		string title = item.Title + "  ·  " + stamp;
		var content = new StackPanel();
		var header = new DockPanel();
		var x = Tap(GlimbarLocalization.Translate("Remove") + " · " + title, remove);
		x.Child = Icon(GlimbarIcon.X, 14, Theme.SecondaryTextBrush);
		x.ToolTip = GlimbarLocalization.Translate("Remove");
		x.MinHeight = 28;
		x.VerticalAlignment = VerticalAlignment.Center;
		DockPanel.SetDock(x, Dock.Right);
		header.Children.Add(x);
		if (item.GroupCount > 0)
		{
			string text = L($"{item.GroupCount} 条", $"{item.GroupCount} total");
			var more = Tap(L("展开", "Expand") + " · " + item.Title + " · " + text, expand, background: Theme.RowSubtleBackgroundBrush);
			more.Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { Label(text, 11), Icon(GlimbarIcon.ChevronDown, 12, Theme.SecondaryTextBrush) } };
			more.Padding = new Thickness(4, 1, 6, 1);
			more.VerticalAlignment = VerticalAlignment.Center;
			DockPanel.SetDock(more, Dock.Right);
			header.Children.Add(more);
		}
		var timestamp = Label(stamp, 11);
		timestamp.Margin = new Thickness(3, 2, 7, 2);
		DockPanel.SetDock(timestamp, Dock.Right);
		header.Children.Add(timestamp);
		content.Children.Add(header);
		if (!item.Expanded || item.Detail.Length == 0)
		{
			if (!item.Expanded) header.Children.Add(NotificationImage(item));
			var caption = ColorEmojiText.Apply(Label(item.Title, 13, true));
			caption.TextTrimming = TextTrimming.CharacterEllipsis;
			caption.TextWrapping = TextWrapping.NoWrap;
			header.Children.Add(caption);
		}
		if (item.Detail.Length > 0) AddNoticeText(item, header, content);
		var row = new Border
		{
			Child = content,
			Background = Theme.RowSubtleBackgroundBrush,
			CornerRadius = new CornerRadius(13),
			Padding = new Thickness(9, 6, 9, 7),
			Margin = new Thickness(0, 3, 3, 3)
		};
		BindAction(row, title, open);
		RevealDismissal(row, x);
		return row;
	}

	private void AddNoticeText(NotificationRow item, DockPanel header, StackPanel content)
	{
		var note = ColorEmojiText.Apply(Label(item.Detail, 12));
		note.LineHeight = 18;
		note.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
		var full = _notificationList!.FullText;
		double preview = 3 * note.LineHeight + note.Margin.Top + note.Margin.Bottom;
		// Measure wrapped text at the actual viewport width, including inline emoji.
		var clip = new StackPanel { ClipToBounds = true, MaxHeight = full.Contains(item) ? double.PositiveInfinity : preview, Children = { note } };
		(item.Expanded ? header.Children : content.Children).Add(clip);
		Border? button = null;
		void UpdateText()
		{
			bool show = full.Contains(item);
			clip.MaxHeight = show ? double.PositiveInfinity : preview;
			string label = show ? L("收起全文", "Show less") : L("展开全文", "Show more");
			var text = Label(label, 11);
			text.Foreground = Accent;
			button!.Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { text, Icon(show ? GlimbarIcon.ChevronUp : GlimbarIcon.ChevronDown, 12, Accent) } };
			AutomationProperties.SetName(button, label);
		}
		note.SizeChanged += (_, _) =>
		{
			bool overflows = note.ActualHeight > 3 * note.LineHeight + 1;
			if (overflows && button == null)
			{
				button = Tap("", () =>
				{
					if (!full.Add(item)) full.Remove(item);
					UpdateText();
				});
				button.HorizontalAlignment = HorizontalAlignment.Left;
				button.Margin = new Thickness(0, 1, 0, 0);
				button.Padding = new Thickness(0, 2, 5, 2);
				content.Children.Add(button);
				UpdateText();
			}
			if (button != null) button.Visibility = overflows ? Visibility.Visible : Visibility.Collapsed;
		};
	}
}
