using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Platform.Graphics;

internal static class WallpaperCompositor
{
	private const float DesktopScale = 0.5f;
	private const float MinimumReadableLuminance = 0.01f;
	private const float NeutralLuminance = 0.5f;

	internal static GlassBackdrop? ComposeDesktop(IReadOnlyList<WallpaperLayer> layers, GlassBackdrop? still,
		float blurSigma, float scale)
	{
		// Only the settling probe rejects black PrintWindow results. A playing video can legitimately be black.
		var readable = layers.Where(layer => layer.Frame.MeasureAverageLuminance() > MinimumReadableLuminance).ToArray();
		if (readable.Length == 0)
		{
			return null;
		}
		var bounds = new NativeRect
		{
			Left = readable.Min(layer => layer.Bounds.Left),
			Top = readable.Min(layer => layer.Bounds.Top),
			Right = readable.Max(layer => layer.Bounds.Right),
			Bottom = readable.Max(layer => layer.Bounds.Bottom)
		};
		if (still != null)
		{
			bounds.Left = Math.Min(bounds.Left, still.Origin.X);
			bounds.Top = Math.Min(bounds.Top, still.Origin.Y);
			bounds.Right = Math.Max(bounds.Right, still.Origin.X + (int)(still.Image.Width / still.Scale));
			bounds.Bottom = Math.Max(bounds.Bottom, still.Origin.Y + (int)(still.Image.Height / still.Scale));
		}

		float renderScale = DesktopScale * Math.Clamp(scale, 0.05f, 1f);
		int width = Math.Max(1, (int)(bounds.Width * renderScale));
		int height = Math.Max(1, (int)(bounds.Height * renderScale));
		using var surface = BackdropBlur.CreateSurface(width, height);
		if (surface == null)
		{
			return null;
		}
		DrawLayers(surface.Canvas, readable, still, bounds, renderScale);
		using var sharp = surface.Snapshot();
		using var output = BackdropBlur.CreateSurface(width, height);
		if (output == null)
		{
			return null;
		}
		float sigma = blurSigma * renderScale;
		BackdropBlur.Draw(output.Canvas, sharp, sigma, sigma);
		return new GlassBackdrop(output.Snapshot(), new SKPointI(bounds.Left, bounds.Top), NeutralLuminance, renderScale);
	}

	internal static Dictionary<string, GlassBackdrop>? ComposeChangedRegions(IReadOnlyList<WallpaperLayer> layers,
		GlassBackdrop? still, IReadOnlyDictionary<string, NativeRect> regions, float blurSigma, float scale, ref ulong previousFingerprint)
	{
		if (layers.Count == 0) return null;

		ulong fingerprint = BgraFrame.MixFingerprint(BgraFrame.FingerprintSeed, BitConverter.SingleToUInt32Bits(blurSigma));
		fingerprint = BgraFrame.MixFingerprint(fingerprint, BitConverter.SingleToUInt32Bits(scale));
		fingerprint = BgraFrame.MixFingerprint(fingerprint, still is null ? 0UL : 1UL);
		if (still != null)
		{
			// SKImage is immutable. A new still has its own content ID even at the same origin.
			fingerprint = BgraFrame.MixFingerprint(fingerprint, still.Image.UniqueId);
			fingerprint = MixPoint(fingerprint, still.Origin.X, still.Origin.Y);
			fingerprint = BgraFrame.MixFingerprint(fingerprint, BitConverter.SingleToUInt32Bits(still.Scale));
		}
		foreach (var layer in layers)
		{
			fingerprint = MixRect(fingerprint, layer.Bounds);
			fingerprint = BgraFrame.MixFingerprint(fingerprint, layer.Frame.ComputeSampledFrameFingerprint());
		}
		// Layer order affects the composite. Dictionary enumeration order does not.
		ulong output = BgraFrame.FingerprintSeed;
		foreach (var (key, bounds) in regions.OrderBy(entry => entry.Key, StringComparer.Ordinal))
		{
			ulong region = BgraFrame.FingerprintSeed;
			foreach (char c in key) region = BgraFrame.MixFingerprint(region, c);
			output = BgraFrame.MixFingerprint(output, MixRect(region, bounds));
		}
		fingerprint = BgraFrame.MixFingerprint(BgraFrame.MixFingerprint(fingerprint, (uint)regions.Count), output);
		if (fingerprint == previousFingerprint)
		{
			return null;
		}

		var pictures = new Dictionary<string, GlassBackdrop>(regions.Count, StringComparer.Ordinal);
		try
		{
			bool complete = true;
			foreach (var (key, bounds) in regions)
			{
				if (bounds.Width < 2 || bounds.Height < 2) continue;
				var picture = ComposeRegion(layers, still, bounds, blurSigma, scale);
				if (picture == null) complete = false;
				else pictures.Add(key, picture);
			}
			if (complete) previousFingerprint = fingerprint;
			return pictures;
		}
		catch
		{
			foreach (var picture in pictures.Values)
			{
				picture.Image.Dispose();
			}
			throw;
		}
	}

	private static ulong MixRect(ulong hash, NativeRect bounds) =>
		MixPoint(MixPoint(hash, bounds.Left, bounds.Top), bounds.Right, bounds.Bottom);

	private static ulong MixPoint(ulong hash, int x, int y) =>
		BgraFrame.MixFingerprint(BgraFrame.MixFingerprint(hash, (uint)x), (uint)y);

	internal static GlassBackdrop? ComposeRegion(IReadOnlyList<WallpaperLayer> layers, GlassBackdrop? still,
		NativeRect bounds, float blurSigma, float scale)
	{
		if (layers.Count == 0 || bounds.Width < 2 || bounds.Height < 2)
		{
			return null;
		}
		using var surface = BackdropBlur.CreateSurface(bounds.Width, bounds.Height);
		if (surface == null)
		{
			return null;
		}
		DrawLayers(surface.Canvas, layers, still, bounds, 1f);
		using var sharp = surface.Snapshot();
		using var pixels = surface.PeekPixels();
		float luminance = pixels == null ? NeutralLuminance :
			new BgraFrame(pixels.GetPixels(), pixels.RowBytes, pixels.Width, pixels.Height).MeasureAverageLuminance();
		return BackdropBlur.Create(sharp, new SKPointI(bounds.Left, bounds.Top), luminance, blurSigma, Math.Clamp(scale, 0.05f, 1f));
	}

	private static void DrawLayers(SKCanvas canvas, IReadOnlyList<WallpaperLayer> layers, GlassBackdrop? still,
		NativeRect bounds, float renderScale)
	{
		canvas.Clear(SKColors.Black);
		var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);
		if (still != null)
		{
			canvas.DrawImage(still.Image, Destination(still.Origin.X, still.Origin.Y,
				still.Image.Width / still.Scale, still.Image.Height / still.Scale), sampling);
		}
		foreach (var (frame, rect) in layers)
		{
			using var image = frame.WrapOpaquePixels();
			canvas.DrawImage(image, Destination(rect.Left, rect.Top, rect.Width, rect.Height), sampling);
		}

		SKRect Destination(int left, int top, float width, float height) => SKRect.Create(
			(left - bounds.Left) * renderScale, (top - bounds.Top) * renderScale, width * renderScale, height * renderScale);
	}
}
