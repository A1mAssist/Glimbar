using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Common;

public static class ScreenVideoGeometry
{
	public static (int Width, int Height) FitPixelAspect(int width, int height, uint pixelAspectNumerator, uint pixelAspectDenominator)
	{
		if (pixelAspectNumerator != 0 && pixelAspectDenominator != 0 && pixelAspectNumerator != pixelAspectDenominator)
		{
			return (Width: (int)Math.Round((double)width * (double)pixelAspectNumerator / (double)pixelAspectDenominator), Height: height);
		}
		return (Width: width, Height: height);
	}

	public static VideoPlacement ComputePlacement(int width, int height, ScreenRect bounds)
	{
		if (width <= 0 || height <= 0 || bounds.IsEmpty)
		{
			return new VideoPlacement(1.0, bounds.Left, bounds.Top);
		}
		double coverScale = Math.Max((double)bounds.Width / (double)width, (double)bounds.Height / (double)height);
		return new VideoPlacement(coverScale, (double)bounds.Left + ((double)bounds.Width - (double)width * coverScale) / 2.0, (double)bounds.Top + ((double)bounds.Height - (double)height * coverScale) / 2.0);
	}

	public static (int Width, int Height) ComputeThumbnailSize(int width, int height, IReadOnlyList<ScreenRect> screens)
	{
		if (width <= 0 || height <= 0 || screens.Count == 0)
		{
			return (Width: 0, Height: 0);
		}
		double thumbnailScale = Math.Min(1.0, screens.Max((ScreenRect screen) => Math.Max((double)screen.Width / (double)width, (double)screen.Height / (double)height)));
		return (Width: (int)Math.Round((double)width * thumbnailScale), Height: (int)Math.Round((double)height * thumbnailScale));
	}

	public static VideoPart ComputeCroppedPart(int width, int height, ScreenRect bounds)
	{
		if (width <= 0 || height <= 0 || bounds.IsEmpty)
		{
			return new VideoPart(0.0, 0.0, 1.0, 1.0);
		}
		VideoPlacement placement = ComputePlacement(width, height, bounds);
		double fractionWidth = (double)bounds.Width / ((double)width * placement.Scale);
		double fractionHeight = (double)bounds.Height / ((double)height * placement.Scale);
		double left = ((double)bounds.Left - placement.X) / ((double)width * placement.Scale);
		double top = ((double)bounds.Top - placement.Y) / ((double)height * placement.Scale);
		return new VideoPart(left, top, left + fractionWidth, top + fractionHeight);
	}
}
