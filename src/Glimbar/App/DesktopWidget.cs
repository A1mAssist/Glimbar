namespace Glimbar.App;

public sealed record DesktopWidget
{
	public string Tile { get; set; }

	public double X { get; set; }

	public double Y { get; set; }

	public int? Size { get; set; }

	public string? Text { get; set; }

	public DesktopWidget(string tile, double x, double y, int? size = null, string? text = null)
	{
		Tile = tile;
		X = x;
		Y = y;
		Size = size;
		Text = text;
	}

	public void Deconstruct(out string tile, out double x, out double y, out int? size, out string? text)
	{
		tile = Tile;
		x = X;
		y = Y;
		size = Size;
		text = Text;
	}
}
