using SkiaSharp;

namespace Glimbar.Platform.Graphics;

public sealed record GlassBackdrop
{
	public SKImage Image { get; set; }

	public SKPointI Origin { get; set; }

	public float Luminance { get; set; }

	public float Scale { get; set; }

	public float BlackShare { get; set; }

	public GlassBackdrop(SKImage image, SKPointI origin, float luminance, float scale = 1f, float blackShare = 0f)
	{
		Image = image;
		Origin = origin;
		Luminance = luminance;
		Scale = scale;
		BlackShare = blackShare;
	}

	public void Deconstruct(out SKImage image, out SKPointI origin, out float luminance, out float scale, out float blackShare)
	{
		image = Image;
		origin = Origin;
		luminance = Luminance;
		scale = Scale;
		blackShare = BlackShare;
	}
}
