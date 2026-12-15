using System.Runtime.InteropServices;
using SkiaSharp;

namespace Glimbar.Platform.Graphics;

internal static class DisplayPixelGeometry
{
	private static volatile int _cachedGeometry = -1;

	private const uint GetFontSmoothingAction = 74u;

	private const uint GetFontSmoothingTypeAction = 8202u;

	private const uint GetFontSmoothingOrientationAction = 8210u;

	private const uint ClearTypeSmoothing = 2u;

	private const uint BgrOrientation = 0u;

	private const uint RgbOrientation = 1u;

	public static SKPixelGeometry Current
	{
		get
		{
			int geometry = _cachedGeometry;
			if (geometry < 0)
			{
				geometry = (_cachedGeometry = (int)DetectPixelGeometry());
			}
			return (SKPixelGeometry)geometry;
		}
	}

	public static void InvalidateCache()
	{
		_cachedGeometry = -1;
	}

	private static SKPixelGeometry DetectPixelGeometry()
	{
		uint smoothingEnabled = 0u;
		uint smoothingType = 0u;
		uint orientation = 1u;
		if (!SystemParametersInfoW(74u, 0u, ref smoothingEnabled, 0u) || smoothingEnabled == 0)
		{
			return SKPixelGeometry.Unknown;
		}
		if (!SystemParametersInfoW(8202u, 0u, ref smoothingType, 0u) || smoothingType != 2)
		{
			return SKPixelGeometry.Unknown;
		}
		SystemParametersInfoW(8210u, 0u, ref orientation, 0u);
		if (orientation != 0)
		{
			return SKPixelGeometry.RgbHorizontal;
		}
		return SKPixelGeometry.BgrHorizontal;
	}

	[DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
	private static extern bool SystemParametersInfoW(uint action, uint param, ref uint value, uint winIni);
}
