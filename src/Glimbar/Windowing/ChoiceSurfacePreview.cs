using System;
using System.Windows;
using System.Windows.Media;
using Glimbar.Platform.Graphics;
using SkiaSharp;

namespace Glimbar.Windowing;

internal sealed class ChoiceSurfacePreview : FrameworkElement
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
