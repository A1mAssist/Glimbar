using Brush = System.Windows.Media.Brush;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Notifications;
using Glimbar.Core.Taskbar;
using Glimbar.Platform.Windows;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;
using System.Globalization;
using System.IO.Compression;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls.Primitives;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows;
using System;
using W = System.Windows.Window;
using Windows.ApplicationModel.Appointments;
using Windows.UI.Notifications.Management;

namespace Glimbar.App.Features.Taskbar;

internal sealed partial class TrayCardCoordinator
{
	private static bool Chinese => GlimbarLocalization.CurrentLanguage.Code=="zh-Hans";
	private static string L(string zh,string en)=>Chinese?zh:en;
	private static Brush Ink(string hex) => (Brush)new BrushConverter().ConvertFromString("#" + hex)!;
	private static readonly Brush white = Ink("F7F8FC");
	private static readonly Brush soft = Ink("B5BCCB");
	private static readonly Brush blue = Ink("316DC6");
	private static TextBlock Label(string value, int size = 13, bool bold = false) => new()
	{
		Text = value,
		FontSize = size,
		Foreground = bold ? white : soft,
		FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
		TextWrapping = TextWrapping.Wrap,
		VerticalAlignment = VerticalAlignment.Center,
		Margin = new Thickness(3, 2, 3, 2)
	};
	private static Border Tap(string text, Action act, bool selected = false)
	{
		var t = Label(text, 13, true);
		t.HorizontalAlignment = HorizontalAlignment.Center;
		var b = new Border
		{
			Child = t,
			CornerRadius = new CornerRadius(10),
			Cursor = Cursors.Hand,
			MinWidth = 30,
			Padding = new Thickness(2),
			Margin = new Thickness(1),
			Background = selected ? blue : Brushes.Transparent
		};
		b.MouseEnter += (_, _) => b.Background = selected ? blue : Ink("404755");
		b.MouseLeave += (_, _) => b.Background = selected ? blue : Brushes.Transparent;
		b.Focusable = true;
		b.KeyDown += (_, e) =>
		{
			if (e.Key is Key.Space or Key.Enter)
			{
				e.Handled = true;
				act();
			}
		};
		b.MouseLeftButtonUp += (_, e) =>
		{
			e.Handled = true;
			act();
		};
		return b;
	}
	private static void Row(StackPanel list,bool audio,string title, string detail, Action? open = null, Action? remove = null, ImageSource? icon = null)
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
			var picture = new Image
			{
				Source = icon,
				Width = 22,
				Height = 22,
				Margin = new Thickness(0, 0, 8, 0),
				VerticalAlignment = VerticalAlignment.Center,
				Stretch = Stretch.Uniform
			};
			DockPanel.SetDock(picture, Dock.Left);
			header.Children.Add(picture);
		}

		var caption = Label(title, 13, true);
		caption.TextTrimming = TextTrimming.CharacterEllipsis;
		caption.TextWrapping = TextWrapping.NoWrap;
		header.Children.Add(caption);
		content.Children.Add(header);
		if (!audio && detail.Length > 0)
		{
			var note = Label(detail, 12);
			note.LineHeight = 18;
			content.Children.Add(note);
		}

		var row = new Border
		{
			Child = content,
			Background = Ink("292F3C"),
			CornerRadius = new CornerRadius(13),
			Padding = new Thickness(9, 6, 9, 7),
			Margin = new Thickness(0, 3, 3, 3)
		};
		if (audio && detail.Length > 0)
		{
			row.Background = Ink("263F61");
			caption.Foreground = Ink("A9D6FF");
		}

		if (open != null)
		{
			var normal = row.Background;
			row.MouseEnter += (_, _) => row.Background = Ink("39475D");
			row.MouseLeave += (_, _) => row.Background = normal;
			row.Cursor = Cursors.Hand;
			row.MouseLeftButtonUp += (_, _) => open();
		}

		list.Children.Add(row);
	}
}
