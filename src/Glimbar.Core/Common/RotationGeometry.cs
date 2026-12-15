namespace Glimbar.Core.Common;

public static class RotationGeometry
{
	public static int NormalizeRotationDegrees(int degrees)
	{
		int normalizedDegrees = (degrees % 360 + 360) % 360;
		if (normalizedDegrees % 90 != 0)
		{
			return 0;
		}
		return normalizedDegrees;
	}

	public static (int Width, int Height) GetRotatedSize(int width, int height, int rotationDegrees)
	{
		return rotationDegrees is 90 or 270 ? (height, width) : (width, height);
	}

	public static int NormalizeRotationForVideoProcessor(int degrees)
	{
		return NormalizeRotationDegrees(degrees);
	}
}
