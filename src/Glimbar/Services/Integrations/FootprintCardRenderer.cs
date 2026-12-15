using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using Glimbar.App;
using Glimbar.Windowing;
using Glimbar.Rendering;
using SkiaSharp;

namespace Glimbar.Services.Integrations;

internal static class FootprintCardRenderer
{
	private const float CardWidth = 360f;

	private const float CardHeight = 196f;

	private const float RenderScale = 2f;

	private static readonly SKColor BackgroundColor = new SKColor(11, 11, 12);

	private static readonly SKColor CardColor = new SKColor(24, 24, 27);

	private static readonly SKColor BorderColor = new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, 26);

	private static readonly SKColor PrimaryTextColor = new SKColor(245, 245, 247);

	private static readonly SKColor SecondaryTextColor = new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, 153);

	public static byte[] RenderPng(string version, FootprintSample sample)
	{
		using SKSurface surface = SKSurface.Create(new SKImageInfo(720, 392, SKColorType.Bgra8888, SKAlphaType.Premul));
		SKCanvas canvas = surface.Canvas;
		canvas.Clear(BackgroundColor);
		canvas.Scale(2f);
		using SKPaint fillPaint = new SKPaint
		{
			IsAntialias = true
		};
		using SKPaint borderPaint = new SKPaint
		{
			IsAntialias = true,
			Style = SKPaintStyle.Stroke,
			StrokeWidth = 1f,
			Color = BorderColor
		};
		SKRoundRect cardBounds = new SKRoundRect(new SKRect(12f, 12f, 348f, 184f), 20f);
		fillPaint.Color = CardColor;
		canvas.DrawRoundRect(cardBounds, fillPaint);
		canvas.DrawRoundRect(cardBounds, borderPaint);
		SKImage? logo = LoadLogo();
		if (logo != null)
		{
			using (logo)
			{
				canvas.DrawImage(logo, SKRect.Create(32f, 32f, 40f, 40f), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
			}
		}
		SKTypeface semiBoldTypeface = ResolveTypeface(SKFontStyleWeight.SemiBold);
		SKTypeface regularTypeface = ResolveTypeface(SKFontStyleWeight.Normal);
		using SKFont titleFont = new SKFont(semiBoldTypeface, 19f)
		{
			Subpixel = true
		};
		using SKFont measurementFont = new SKFont(semiBoldTypeface, 30f)
		{
			Subpixel = true
		};
		using SKFont captionFont = new SKFont(regularTypeface, 12.5f)
		{
			Subpixel = true
		};
		using TextShaperCache textShaperCache = new TextShaperCache();
		fillPaint.Color = PrimaryTextColor;
		textShaperCache.DrawText(canvas, "Glimbar " + version, 84f, 50f, SKTextAlign.Left, titleFont, fillPaint);
		fillPaint.Color = SecondaryTextColor;
		textShaperCache.DrawText(canvas, GlimbarLocalization.Translate("Right now, on this PC"), 84f, 68f, SKTextAlign.Left, captionFont, fillPaint);
		fillPaint.Color = PrimaryTextColor;
		textShaperCache.DrawText(canvas, FormatMeasurement(sample.MegaBytes) + " MB", 32f, 128f, SKTextAlign.Left, measurementFont, fillPaint);
		textShaperCache.DrawText(canvas, FormatMeasurement(sample.CpuPercent) + "%", 196f, 128f, SKTextAlign.Left, measurementFont, fillPaint);
		fillPaint.Color = SecondaryTextColor;
		textShaperCache.DrawText(canvas, GlimbarLocalization.Translate("Memory"), 32f, 148f, SKTextAlign.Left, captionFont, fillPaint);
		textShaperCache.DrawText(canvas, GlimbarLocalization.Translate("CPU"), 196f, 148f, SKTextAlign.Left, captionFont, fillPaint);
		using SKImage cardImage = surface.Snapshot();
		using SKData encodedPng = cardImage.Encode(SKEncodedImageFormat.Png, 100);
		return encodedPng.ToArray();
	}

	public static bool TryCopyToClipboard(byte[] pngBytes)
	{
		try
		{
			BitmapFrame image = BitmapFrame.Create(new MemoryStream(pngBytes), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
			DataObject dataObject = new DataObject();
			dataObject.SetData("PNG", new MemoryStream(pngBytes));
			dataObject.SetImage(image);
			Clipboard.SetDataObject(dataObject, copy: true);
			return true;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Footprint card not copied: " + exception.Message);
			return false;
		}
	}

	public static string FormatMeasurement(double measurement)
	{
		return measurement.ToString("0.0", CultureInfo.CurrentCulture);
	}

	private static SKImage? LoadLogo()
	{
		try
		{
			using Stream? stream = typeof(FootprintCardRenderer).Assembly.GetManifestResourceStream("Glimbar.Assets.logo-128.png");
			if (stream == null)
			{
				return null;
			}
			using SKData data = SKData.Create(stream);
			return SKImage.FromEncodedData(data);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Footprint logo: " + exception.Message);
			return null;
		}
	}

	private static SKTypeface ResolveTypeface(SKFontStyleWeight weight)
	{
		SKTypeface? languageTypeface = FontCatalog.GetTypefaceForCurrentLanguage(weight);
		if (languageTypeface != null)
		{
			return languageTypeface;
		}
		int probe = GlimbarLocalization.FontProbeCodePoint;
		if (probe != GlimbarLocalization.DefaultFontProbeCodePoint)
		{
			SKTypeface matchedTypeface = SKFontManager.Default.MatchCharacter("Segoe UI", weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright, null, probe);
			if (matchedTypeface != null)
			{
				return matchedTypeface;
			}
		}
		return SKTypeface.FromFamilyName("Segoe UI", weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright) ?? SKTypeface.Default;
	}
}
