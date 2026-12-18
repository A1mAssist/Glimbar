using System.Windows.Media;

namespace Glimbar.Windowing;

internal sealed record ToggleTheme(Brush CheckedTrack, Brush UncheckedBorder, Brush CheckedThumb, Brush UncheckedThumb)
{
	internal static ToggleTheme CreateDefault() => new(
		CreateBrush(10, 132, byte.MaxValue), CreateBrush(58, 58, 64), Brushes.White, CreateBrush(125, 123, 118));

	internal static Brush CreateBrush(byte red, byte green, byte blue)
	{
		SolidColorBrush brush = new(Color.FromRgb(red, green, blue));
		brush.Freeze();
		return brush;
	}
}

internal sealed record CompactSliderTheme(Brush Track, Brush Accent, Pen ThumbPen)
{
	internal static CompactSliderTheme CreateDefault()
	{
		Brush track = CreateBrush(Color.FromArgb(36, 239, 237, 232));
		Brush accent = CreateBrush(Color.FromRgb(10, 132, byte.MaxValue));
		Pen thumb = new(CreateBrush(Color.FromRgb(12, 12, 14)), 3.0);
		thumb.Freeze();
		return new CompactSliderTheme(track, accent, thumb);
	}

	internal static Brush CreateBrush(Color color)
	{
		SolidColorBrush brush = new(color);
		brush.Freeze();
		return brush;
	}
}
