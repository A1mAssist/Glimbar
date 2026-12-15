namespace Glimbar.Core.Common;

public record struct ScreenRect(int Left, int Top, int Right, int Bottom)
{
	public int Width => Right - Left;

	public int Height => Bottom - Top;

	public bool IsEmpty
	{
		get
		{
			if (Width > 0)
			{
				return Height <= 0;
			}
			return true;
		}
	}
}
