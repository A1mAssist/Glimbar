namespace Glimbar.Core.Media.Lyrics;

public static class LayoutPart
{
	public record struct LayoutPartValue(float X, float Y, float Width, float Height);

	public static LayoutPartValue Fit(int width, int height, float contentWidth, float contentHeight)
	{
		if (width <= 0 || height <= 0)
		{
			return default;
		}
		LayoutPartValue fullBounds = new LayoutPartValue(0f, 0f, width, height);
		if (!(contentWidth > 0f) || !(contentHeight > 0f) || float.IsInfinity(contentWidth) || float.IsInfinity(contentHeight))
		{
			return fullBounds;
		}
		float contentAspect = contentWidth / contentHeight;
		float viewportAspect = (float)width / (float)height;
		if (viewportAspect > contentAspect)
		{
			float fittedWidth = (float)height * contentAspect;
			return new LayoutPartValue(((float)width - fittedWidth) / 2f, 0f, fittedWidth, height);
		}
		if (viewportAspect < contentAspect)
		{
			float fittedHeight = (float)width / contentAspect;
			return new LayoutPartValue(0f, ((float)height - fittedHeight) / 2f, width, fittedHeight);
		}
		return fullBounds;
	}
}
