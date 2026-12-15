namespace Glimbar.Core.Clipboard;

public sealed record GlassBlurLook
{
	public float Sigma { get; set; }

	public float Scale { get; set; }

	public float Tint { get; set; }

	public GlassBlurLook(float sigma, float scale, float tint)
	{
		this.Sigma = sigma;
		this.Scale = scale;
		this.Tint = tint;

	}

	public void Deconstruct(out float sigma, out float scale, out float tint)
	{
		sigma = Sigma;
		scale = Scale;
		tint = Tint;
	}
}
