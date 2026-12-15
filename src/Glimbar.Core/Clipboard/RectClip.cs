using System;

namespace Glimbar.Core.Clipboard;

public static class RectClip
{
	public static (int X, int Y, int W, int H) ExpandAndClip((int Left, int Top, int Right, int Bottom) shape, (int X, int Y, int W, int H) stage, int paddingX, int paddingY)
	{
		int left = Math.Max(stage.X, shape.Left - paddingX);
		int top = Math.Max(stage.Y, shape.Top - paddingY);
		int right = Math.Min(stage.X + stage.W, shape.Right + paddingX);
		int bottom = Math.Min(stage.Y + stage.H, shape.Bottom + paddingY);
		return (X: left, Y: top, W: Math.Max(0, right - left), H: Math.Max(0, bottom - top));
	}
}
