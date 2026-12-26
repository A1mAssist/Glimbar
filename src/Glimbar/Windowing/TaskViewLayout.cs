using System;
using System.Collections.Generic;
using System.Windows;

namespace Glimbar.Windowing;

internal static class TaskViewLayout
{
	internal const double Caption = 38;
	internal const double Header = 94;
	private const double Gap = 28;

	internal static int Capacity(Size display) => Math.Clamp((int)(display.Width / 246), 1, 6)
		* Math.Clamp((int)((display.Height - Header) / 194), 1, 4);

	// Compare balanced row counts by visible image area, not by the number of empty grid cells.
	internal static Rect[] Arrange(Size display, IReadOnlyList<Rect> frames)
	{
		int count = frames.Count;
		if (count == 0) return [];
		double width = display.Width * (count == 1 ? 0.70 : 0.91);
		double height = Math.Max(1, display.Height - Header - 58);
		double best = -1;
		var result = new Rect[count];
		var candidate = new Rect[count];
		for (int rows = 1; rows <= count; rows++)
		{
			double row = (height + Gap) / rows;
			double maxH = row - Gap - Caption;
			if (maxH < 70 && rows > 1) break;
			int index = 0;
			double score = 0;
			for (int r = 0; r < rows; r++)
			{
				int columns = count / rows + (r < count % rows ? 1 : 0);
				double cell = (width + Gap) / columns;
				for (int c = 0; c < columns; c++, index++)
				{
					Rect frame = frames[index];
					double scale = Math.Min(Math.Max(1, cell - Gap) / frame.Width, Math.Max(1, maxH) / frame.Height);
					double w = frame.Width * scale, h = frame.Height * scale;
					double x = (display.Width - width) / 2 + cell * c + (cell - Gap - w) / 2;
					double y = Header + row * r + (maxH - h) / 2;
					candidate[index] = new Rect(x, y, w, h);
					score += Math.Sqrt(w * h);
				}
			}
			if (score <= best) continue;
			best = score;
			(candidate, result) = (result, candidate);
		}
		return result;
	}

	internal static Rect Tween(Rect start, Rect end, double progress) => new(
		start.X + (end.X - start.X) * progress, start.Y + (end.Y - start.Y) * progress,
		start.Width + (end.Width - start.Width) * progress, start.Height + (end.Height - start.Height) * progress);
	// Mouse capture stays on the origin HWND. Only physical pixels are shared between displays.
	internal static Point ScreenPoint(Point local, NativeRect bounds, double scale) =>
		new(bounds.Left + Math.Round(local.X * scale), bounds.Top + Math.Round(local.Y * scale));

	internal static Point? LocalPoint(Point screen, NativeRect bounds, double scale) =>
		bounds.ContainsPoint((int)screen.X, (int)screen.Y)
			? new Point((screen.X - bounds.Left) / scale, (screen.Y - bounds.Top) / scale) : null;

	internal static NativeRect ToPixels(Rect frame, double scale) => new()
	{
		Left = (int)Math.Round(frame.Left * scale), Top = (int)Math.Round(frame.Top * scale),
		Right = (int)Math.Round(frame.Right * scale), Bottom = (int)Math.Round(frame.Bottom * scale)
	};
}
