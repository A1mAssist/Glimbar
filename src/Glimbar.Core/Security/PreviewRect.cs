namespace Glimbar.Core.Security;

public record struct PreviewRect(float Left, float Top, float Width, float Height)
{
	public float Right => Left + Width;

	public float Bottom => Top + Height;

	public bool Contains(float x, float y)
	{
		if (x >= Left && x < Right && y >= Top)
		{
			return y < Bottom;
		}
		return false;
	}
}
