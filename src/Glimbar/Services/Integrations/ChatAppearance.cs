using SkiaSharp;

namespace Glimbar.Services.Integrations;

internal sealed record ChatAppearance
{
	public SKColor Background { get; set; }

	public byte Opacity { get; set; }

	public SKColor Text { get; set; }

	public float TextSize { get; set; }

	public SKColor Accent { get; set; }

	public float CornerRadius { get; set; }

	public static readonly ChatAppearance Default = new ChatAppearance(new SKColor(11, 11, 12), 235, new SKColor(245, 245, 247), 14f, new SKColor(10, 132, byte.MaxValue), 22f);

	public ChatAppearance(SKColor background, byte opacity, SKColor text, float textSize, SKColor accent, float cornerRadius)
	{
		this.Background = background;
		this.Opacity = opacity;
		this.Text = text;
		this.TextSize = textSize;
		this.Accent = accent;
		this.CornerRadius = cornerRadius;
	}

	public bool SeeThrough => Opacity < 90;

	public void Deconstruct(
		out SKColor background,
		out byte opacity,
		out SKColor text,
		out float textSize,
		out SKColor accent,
		out float cornerRadius)
	{
		background = Background;
		opacity = Opacity;
		text = Text;
		textSize = TextSize;
		accent = Accent;
		cornerRadius = CornerRadius;
	}
}
