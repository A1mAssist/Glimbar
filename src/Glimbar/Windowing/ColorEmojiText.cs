using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace Glimbar.Windowing;

internal static class ColorEmojiText
{
	internal static void SetText(TextBlock label, string text)
	{
		label.ClearValue(AutomationProperties.NameProperty);
		label.Text = text;
		Apply(label);
	}

	internal static TextBlock Apply(TextBlock label)
	{
		string text = label.Text;
		if (!text.AsSpan().ContainsAnyInRange('\u20E3', '\u2BFF') && !text.AsSpan().ContainsAnyInRange('\uD800', '\uFE0F')) return label;
		double size = label.FontSize;
		int start = 0;
		for (int i = 0, length; i < text.Length; i += length)
		{
			length = StringInfo.GetNextTextElementLength(text.AsSpan(i));
			var cluster = text.AsSpan(i, length);
			if (length > 32 || cluster.Contains('\uFE0E') || !Rune.TryGetRuneAt(text, i, out var rune)) continue;
			if (rune.Value is not (>= 0x1F000 and <= 0x1FAFF or >= 0x2300 and <= 0x27BF or >= 0x2B00 and <= 0x2BFF)
				&& !cluster.Contains('\uFE0F') && !cluster.Contains('\u20E3')) continue;
			if (EmojiCache.Get(cluster.ToString()) is not { } bitmap) continue;
			if (start == 0)
			{
				label.Inlines.Clear();
				AutomationProperties.SetName(label, text);
			}
			if (i > start) label.Inlines.Add(new Run(text[start..i]));
			var image = new Image { Source = bitmap, Width = size * 1.4, Height = size * 1.4, IsHitTestVisible = false };
			RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
			label.Inlines.Add(new InlineUIContainer(image) { BaselineAlignment = BaselineAlignment.Center });
			start = i + length;
		}
		if (start > 0 && start < text.Length) label.Inlines.Add(new Run(text[start..]));
		return label;
	}

	// WPF draws monochrome glyphs. Shape the whole emoji (including skin tone and joiners) once.
	private static class EmojiCache
	{
		private static readonly SKTypeface? Face = SKFontManager.Default.MatchFamily("Segoe UI Emoji");
		private static readonly SKShaper? Shaper = Face == null ? null : new SKShaper(Face);
		private static readonly Dictionary<string, BitmapSource?> Images = new();
		private static readonly LruCacheIndex<string> Recent = new();

		internal static BitmapSource? Get(string text)
		{
			lock (Images)
			{
				Recent.Add(text);
				if (Images.TryGetValue(text, out var image)) return image;
				if (Recent.EvictOldestIfOver(128, out var old)) Images.Remove(old);
				return Images[text] = Render(text);
			}
		}

		private static BitmapSource? Render(string text)
		{
			if (Shaper == null) return null;
			const int size = 48;
			using var font = new SKFont(Face, 34);
			var shaped = TextShaper.ShapeToBlob(text, font, static (_, f) => f, static _ => Shaper);
			using var blob = shaped.Blob;
			if (blob == null || shaped.Width > size) return null;
			using var bitmap = new SKBitmap(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
			using var canvas = new SKCanvas(bitmap);
			using var paint = new SKPaint { IsAntialias = true };
			canvas.Clear(SKColors.Transparent);
			var metrics = font.Metrics;
			float baseline = (size - metrics.Ascent - metrics.Descent) / 2;
			canvas.DrawText(blob, (size - shaped.Width) / 2, baseline, paint);
			// Keep plain symbols and missing glyphs in the original text, with its theme ink.
			var pixels = bitmap.GetPixelSpan();
			for (int i = 0; i < pixels.Length; i += 4)
			{
				if (pixels[i] == pixels[i + 1] && pixels[i] == pixels[i + 2]) continue;
				var image = BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, bitmap.GetPixels(), bitmap.ByteCount, bitmap.RowBytes);
				image.Freeze();
				return image;
			}
			return null;
		}
	}
}
