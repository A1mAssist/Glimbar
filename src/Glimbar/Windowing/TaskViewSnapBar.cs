using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static Glimbar.Windowing.GlimbarLocalization;

namespace Glimbar.Windowing;

// Six units divide exactly into halves and thirds. Round shared edges, not individual widths.
internal readonly record struct TaskViewZone(string Label, int Left, int Top, int Right, int Bottom)
{
	internal static readonly TaskViewZone[][] Layouts =
	[
		[new("Left half", 0, 0, 3, 6), new("Right half", 3, 0, 6, 6)],
		[new("Top half", 0, 0, 6, 3), new("Bottom half", 0, 3, 6, 6)],
		[new("Left two thirds", 0, 0, 4, 6), new("Right third", 4, 0, 6, 6)],
		[new("Left third", 0, 0, 2, 6), new("Right two thirds", 2, 0, 6, 6)],
		[new("Left third", 0, 0, 2, 6), new("Middle third", 2, 0, 4, 6), new("Right third", 4, 0, 6, 6)],
		[new("Top left quarter", 0, 0, 3, 3), new("Top right quarter", 3, 0, 6, 3),
		 new("Bottom left quarter", 0, 3, 3, 6), new("Bottom right quarter", 3, 3, 6, 6)]
	];

	internal NativeRect Bounds(NativeRect area) => new()
	{
		Left = area.Left + area.Width * Left / 6, Right = area.Left + area.Width * Right / 6,
		Top = area.Top + area.Height * Top / 6, Bottom = area.Top + area.Height * Bottom / 6
	};

	internal static TaskViewZone? Edge(Point point, Size display)
	{
		int side = point.X < 20 ? 0 : point.X >= display.Width - 20 ? 1 : -1;
		if (side < 0) return null;
		if (point.Y < 80) return Layouts[^1][side];
		if (point.Y >= display.Height - 80) return Layouts[^1][side + 2];
		return Layouts[0][side];
	}
}

internal sealed class TaskViewSnapBar : Canvas
{
	private readonly ThemeService _theme;
	private Button? _highlight;

	internal TaskViewSnapBar(ThemeService theme, ControlTemplate template, Action<TaskViewZone> snap)
	{
		_theme = theme;
		Height = 36;
		Width = TaskViewZone.Layouts.Length * 70 - 10;
		VerticalAlignment = VerticalAlignment.Center;
		int x = 0;
		foreach (var layout in TaskViewZone.Layouts)
		{
			foreach (var zone in layout)
			{
				var bounds = zone.Bounds(new() { Left = x, Right = x + 60, Bottom = 36 });
				var cell = new Border { CornerRadius = new CornerRadius(3), Width = bounds.Width - 2, Height = bounds.Height - 2,
					Background = theme.RowSelectedBackgroundBrush, BorderBrush = theme.SecondaryTextBrush, BorderThickness = new Thickness(1) };
				var button = new Button { Content = cell, Width = bounds.Width, Height = bounds.Height,
					Tag = zone, ToolTip = Translate(zone.Label), Cursor = Cursors.Hand, Template = template };
				AutomationProperties.SetName(button, Translate(zone.Label));
				button.Click += (_, _) => snap(zone);
				button.MouseEnter += (_, _) => Highlight(button);
				button.MouseLeave += (_, _) => Highlight(null);
				SetLeft(button, bounds.Left);
				SetTop(button, bounds.Top);
				Children.Add(button);
			}
			x += 70;
		}
	}

	private void Highlight(Button? button)
	{
		if (button == _highlight) return;
		if (_highlight?.Content is Border old) old.Background = _theme.RowSelectedBackgroundBrush;
		_highlight = button;
		if (button?.Content is Border cell) cell.Background = _theme.AccentBrush;
	}

	internal TaskViewZone? DropTarget(Point? point, TaskViewZone? edge = null)
	{
		if (edge != null || point != null)
		{
			foreach (Button button in Children)
			{
				var zone = (TaskViewZone)button.Tag;
				if (edge != null ? edge != zone : !Contains(button, point.GetValueOrDefault())) continue;
				Highlight(button);
				return zone;
			}
		}
		Highlight(null);
		return null;
	}

	private static bool Contains(Button button, Point p)
	{
		double x = p.X - GetLeft(button), y = p.Y - GetTop(button);
		return x >= 0 && x < button.Width && y >= 0 && y < button.Height;
	}
}
