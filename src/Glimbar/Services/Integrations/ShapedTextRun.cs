using SkiaSharp;

namespace Glimbar.Services.Integrations;

internal sealed record ShapedTextRun
{
	public SKFont Font { get; set; }

	public ushort[] Glyphs { get; set; }

	public SKPoint[] Points { get; set; }

	public float Width { get; set; }

	public ShapedTextRun(SKFont font, ushort[] glyphs, SKPoint[] points, float width)
	{
		this.Font = font;
		this.Glyphs = glyphs;
		this.Points = points;
		this.Width = width;
	}

	public void Deconstruct(out SKFont font, out ushort[] glyphs, out SKPoint[] points, out float width)
	{
		font = Font;
		glyphs = Glyphs;
		points = Points;
		width = Width;
	}
}
