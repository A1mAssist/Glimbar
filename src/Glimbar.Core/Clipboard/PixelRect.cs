namespace Glimbar.Core.Clipboard;

public record struct PixelRect(int Left, int Top, int Width, int Height)
{
	public int Right => Left + Width;
	public int Bottom => Top + Height;
}
