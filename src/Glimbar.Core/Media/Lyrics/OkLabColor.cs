using System;
using Glimbar.Core.Agents.Activity;

namespace Glimbar.Core.Media.Lyrics;

/// <summary>
/// A perceptually uniform colour used while mixing album colours. Hue and chroma
/// stay stable through intermediate shades, so gradients do not pass through grey.
/// </summary>
public readonly record struct OkLabColor(float L, float A, float B)
{
	public float Chroma => MathF.Sqrt(A * A + B * B);

	public float Hue => MathF.Atan2(B, A);

	public static OkLabColor FromRgb(RgbColor color)
	{
		return FromSrgb(color.R / 255f, color.G / 255f, color.B / 255f);
	}

	public static OkLabColor FromSrgb(float red, float green, float blue)
	{
		float linearRed = ToLinear(red);
		float linearGreen = ToLinear(green);
		float linearBlue = ToLinear(blue);
		float l = 0.4122214708f * linearRed + 0.5363325363f * linearGreen + 0.0514459929f * linearBlue;
		float m = 0.2119034982f * linearRed + 0.6806995451f * linearGreen + 0.1073969566f * linearBlue;
		float s = 0.0883024619f * linearRed + 0.2817188376f * linearGreen + 0.6299787005f * linearBlue;
		float lRoot = MathF.Cbrt(l);
		float mRoot = MathF.Cbrt(m);
		float sRoot = MathF.Cbrt(s);
		return new OkLabColor(
			0.2104542553f * lRoot + 0.7936177850f * mRoot - 0.0040720468f * sRoot,
			1.9779984951f * lRoot - 2.4285922050f * mRoot + 0.4505937099f * sRoot,
			0.0259040371f * lRoot + 0.7827717662f * mRoot - 0.8086757660f * sRoot);
	}

	public RgbColor ToRgb()
	{
		var (red, green, blue) = InGamut().ToLinearSrgb();
		return new RgbColor(ToByte(red), ToByte(green), ToByte(blue));
	}

	public OkLabColor WithLightness(float lightness)
	{
		return new OkLabColor(Math.Clamp(lightness, 0f, 1f), A, B);
	}

	public OkLabColor WithChroma(float chroma)
	{
		float current = Chroma;
		if (current < 1E-6f)
		{
			return new OkLabColor(L, 0f, 0f);
		}
		float scale = Math.Clamp(chroma, 0f, 0.4f) / current;
		return new OkLabColor(L, A * scale, B * scale);
	}

	public OkLabColor Mix(OkLabColor other, float amount)
	{
		return Lerp(this, other, amount);
	}

	public float DistanceSquared(OkLabColor other)
	{
		float dl = L - other.L;
		float da = A - other.A;
		float db = B - other.B;
		return dl * dl + da * da + db * db;
	}

	public static OkLabColor Lerp(OkLabColor from, OkLabColor to, float amount)
	{
		amount = Math.Clamp(amount, 0f, 1f);
		return new OkLabColor(
			from.L + (to.L - from.L) * amount,
			from.A + (to.A - from.A) * amount,
			from.B + (to.B - from.B) * amount);
	}

	/// <summary>
	/// Pulls an out-of-gamut colour toward the neutral axis at constant lightness and hue.
	/// Clamping raw RGB would twist bright saturated hues instead.
	/// </summary>
	public OkLabColor InGamut()
	{
		float lightness = Math.Clamp(L, 0f, 1f);
		var normalized = new OkLabColor(lightness, A, B);
		if (normalized.FitsGamut())
		{
			return normalized;
		}
		float low = 0f;
		float high = 1f;
		for (int step = 0; step < 18; step++)
		{
			float middle = (low + high) * 0.5f;
			if (normalized.WithChromaScale(middle).FitsGamut())
			{
				low = middle;
			}
			else
			{
				high = middle;
			}
		}
		return normalized.WithChromaScale(low);
	}

	private OkLabColor WithChromaScale(float scale)
	{
		return new OkLabColor(L, A * scale, B * scale);
	}

	private bool FitsGamut()
	{
		var (red, green, blue) = ToLinearSrgb();
		return red is >= -0.0005f and <= 1.0005f
			&& green is >= -0.0005f and <= 1.0005f
			&& blue is >= -0.0005f and <= 1.0005f;
	}

	private (float Red, float Green, float Blue) ToLinearSrgb()
	{
		float lRoot = L + 0.3963377774f * A + 0.2158037573f * B;
		float mRoot = L - 0.1055613458f * A - 0.0638541728f * B;
		float sRoot = L - 0.0894841775f * A - 1.2914855480f * B;
		float l = lRoot * lRoot * lRoot;
		float m = mRoot * mRoot * mRoot;
		float s = sRoot * sRoot * sRoot;
		return (
			4.0767416621f * l - 3.3077115913f * m + 0.2309699292f * s,
			-1.2684380046f * l + 2.6097574011f * m - 0.3413193965f * s,
			-0.0041960863f * l - 0.7034186147f * m + 1.7076147010f * s);
	}

	private static float ToLinear(float channel)
	{
		channel = Math.Clamp(channel, 0f, 1f);
		return channel <= 0.04045f ? channel / 12.92f : MathF.Pow((channel + 0.055f) / 1.055f, 2.4f);
	}

	private static float ToSrgb(float channel)
	{
		channel = Math.Clamp(channel, 0f, 1f);
		return channel <= 0.0031308f ? channel * 12.92f : 1.055f * MathF.Pow(channel, 1f / 2.4f) - 0.055f;
	}

	private static byte ToByte(float linear)
	{
		return (byte)Math.Clamp((int)MathF.Round(ToSrgb(linear) * 255f), 0, 255);
	}
}
