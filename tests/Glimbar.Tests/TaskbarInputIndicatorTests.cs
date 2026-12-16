using System.IO;
using System.Reflection;
using Glimbar.App;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Shell.Taskbar;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class TaskbarInputIndicatorTests
{
	[Fact]
	public void UnknownThenKnownModesRenderWithoutChangingThePinyinSlotOrFont()
	{
		using var renderer = new TaskbarOverlayRenderer();
		using var bitmap = new SKBitmap(480, 120);
		using var canvas = new SKCanvas(bitmap);
		var scene = new TaskbarScene([], new Dictionary<string, SKImage>(), [], default, TaskbarExtras.Empty,
			new DateTime(2026, 12, 16, 12, 30, 0), _ => false);
		SKFont? firstFont = null;
		float? firstPosition = null;
		foreach (var (mode, label, name) in new (bool?, string, string)[]
			{ (null, "—", "unknown"), (false, "英", "english"), (true, "中", "chinese"), (null, "—", "expired") })
		{
			scene = scene with { Input = LanguageTag.FromLanguageId(0x08040804, mode, isMicrosoftPinyin: true) };
			var layout = renderer.BuildArrangement(scene);
			var slot = Assert.Single(layout.Slots, item => item.Slot.Kind == TaskbarSlotKind.Input);
			firstPosition ??= slot.X;
			Assert.Equal(firstPosition.Value, slot.X);
			Assert.Equal(78f, slot.Slot.Width);
			canvas.Clear(SKColors.Transparent);
			renderer.DrawTaskbar(canvas, 1f, bitmap.Width, bitmap.Height, scene, layout, layout.Width, TaskbarPointer.None);

			var font = Assert.IsType<SKFont>(typeof(TaskbarOverlayRenderer)
				.GetField("_imeFont", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(renderer));
			firstFont ??= font;
			Assert.Same(firstFont, font);
			Assert.All("—英中拼", glyph => Assert.True(font.ContainsGlyph(glyph)));
			Assert.Equal(label, typeof(TaskbarOverlayRenderer)
				.GetField("_imeGlyphText", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(renderer));
			Assert.IsType<SKTextBlob>(typeof(TaskbarOverlayRenderer)
				.GetField("_pinyinGlyph", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(renderer));
			if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_RENDER_DIR") is { Length: > 0 } renderDirectory)
			{
				Directory.CreateDirectory(renderDirectory);
				using SKData png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
				File.WriteAllBytes(Path.Combine(renderDirectory, $"input-mode-transition-{name}.png"), png.ToArray());
			}
		}
	}

	[Theory]
	[InlineData(true, "中拼")]
	[InlineData(false, "英拼")]
	public void PinyinUsesACompactModeAndImeLabel(bool chineseMode, string expected)
	{
		var scene = new TaskbarScene([], new Dictionary<string, SKImage>(), [], default, TaskbarExtras.Empty,
			new DateTime(2026, 12, 15, 12, 30, 0), _ => false)
		{
			Input = LanguageTag.FromLanguageId(0xE00E0804, chineseMode, isMicrosoftPinyin: true)
		};
		using var renderer = new TaskbarOverlayRenderer();
		var layout = renderer.BuildArrangement(scene);
		var slot = Assert.Single(layout.Slots, item => item.Slot.Kind == TaskbarSlotKind.Input).Slot;
		Assert.Equal(78f, slot.Width);

		using var bitmap = new SKBitmap(480, 120);
		using var canvas = new SKCanvas(bitmap);
		renderer.DrawTaskbar(canvas, 1f, bitmap.Width, bitmap.Height, scene, layout, layout.Width, TaskbarPointer.None);

		var font = Assert.IsType<SKFont>(typeof(TaskbarOverlayRenderer)
			.GetField("_imeFont", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(renderer));
		Assert.Equal(expected[..1], typeof(TaskbarOverlayRenderer)
			.GetField("_imeGlyphText", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(renderer));
		Assert.IsType<SKTextBlob>(typeof(TaskbarOverlayRenderer)
			.GetField("_pinyinGlyph", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(renderer));
		Assert.InRange(font.Size, 14f, 17f);
		Assert.True(font.ContainsGlyph(expected[0]));
		Assert.True(font.ContainsGlyph(expected[1]));
	}

	[Theory]
	[InlineData(true, "中")]
	[InlineData(false, "英")]
	public void PinyinDrawsTwoPlainCharactersWithSpaceBetween(bool chineseMode, string label)
	{
		var scene = new TaskbarScene([], new Dictionary<string, SKImage>(), [], default, TaskbarExtras.Empty,
			new DateTime(2026, 12, 15, 12, 30, 0), _ => false)
		{
			Input = LanguageTag.FromLanguageId(0xE00E0804, chineseMode, isMicrosoftPinyin: true)
		};
		using var renderer = new TaskbarOverlayRenderer();
		var layout = renderer.BuildArrangement(scene);
		var entry = Assert.Single(layout.Slots, item => item.Slot.Kind == TaskbarSlotKind.Input);
		using var bitmap = new SKBitmap(480, 120);
		using var canvas = new SKCanvas(bitmap);
		renderer.DrawTaskbar(canvas, 1f, bitmap.Width, bitmap.Height, scene, layout, layout.Width, TaskbarPointer.None);

		int left = (int)MathF.Round(TaskbarOverlayRenderer.GetSlotOriginX(bitmap.Width, layout, 1f) + entry.X);
		int top = bitmap.Height - 8 - 46;
		int LitPixels(int start, int end)
		{
			int count = 0;
			for (int y = top + 10; y < top + 36; y++)
			for (int x = left + start; x < left + end; x++)
				if (bitmap.GetPixel(x, y).Red > 140) count++;
			return count;
		}
		Assert.InRange(LitPixels(0, 32), 20, 180);
		Assert.Equal(0, LitPixels(32, 46));
		Assert.InRange(LitPixels(46, 78), 20, 180);
		double CenterOfMass(int start, int end)
		{
			double total = 0, weighted = 0;
			for (int y = top + 10; y < top + 36; y++)
			for (int x = left + start; x < left + end; x++)
			{
				int brightness = bitmap.GetPixel(x, y).Red;
				if (brightness <= 140) continue;
				total += brightness;
				weighted += (x - left) * brightness;
			}
			return weighted / total;
		}
		Assert.InRange(CenterOfMass(46, 78) - CenterOfMass(0, 32), 37.5, 40.5);
		Assert.Equal(label, typeof(TaskbarOverlayRenderer)
			.GetField("_imeGlyphText", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(renderer));
		if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_RENDER_DIR") is { Length: > 0 } renderDirectory)
		{
			Directory.CreateDirectory(renderDirectory);
			using SKData png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
			string name = chineseMode ? "input-chinese-mode.png" : "input-english-mode.png";
			File.WriteAllBytes(Path.Combine(renderDirectory, name), png.ToArray());
		}
	}

	[Fact]
	public void InputClickMatchesWindowsModeAndKeyboardGlyphs()
	{
		var pinyin = LanguageTag.FromLanguageId(0xE00E0804, true, isMicrosoftPinyin: true);
		Assert.True(IslandController.InputClickTogglesMode(pinyin, 15, 39));
		Assert.False(IslandController.InputClickTogglesMode(pinyin, 60, 39));

		var singleGlyphChinese = LanguageTag.FromLanguageId(0x08040804, true);
		Assert.True(IslandController.InputClickTogglesMode(singleGlyphChinese, 15, 39));
		Assert.True(IslandController.InputClickTogglesMode(singleGlyphChinese, 60, 39));

		var english = LanguageTag.FromLanguageId(0x04090409);
		Assert.False(IslandController.InputClickTogglesMode(english, 15, 39));
		Assert.False(IslandController.InputClickTogglesMode(null, 15, 39));
	}

	[Fact]
	public void RegionlessTagDrawsOnlyThePrimaryLine()
	{
		var now = new DateTime(2026, 12, 15, 12, 30, 0);
		TaskbarScene Scene(string region) => new(
			[], new Dictionary<string, SKImage>(), [], default, TaskbarExtras.Empty, now, _ => false)
		{
			Input = new LanguageTag.LanguageTagValue("ENG", region)
		};
		(float Width, int PrimaryPixels, int SecondaryPixels) Measure(TaskbarScene scene)
		{
			using var renderer = new TaskbarOverlayRenderer();
			var layout = renderer.BuildArrangement(scene);
			var entry = Assert.Single(layout.Slots, item => item.Slot.Kind == TaskbarSlotKind.Input);
			using var bitmap = new SKBitmap(480, 120);
			using var canvas = new SKCanvas(bitmap);
			renderer.DrawTaskbar(canvas, 1f, bitmap.Width, bitmap.Height, scene, layout, layout.Width, TaskbarPointer.None);
			int left = (int)MathF.Round(TaskbarOverlayRenderer.GetSlotOriginX(bitmap.Width, layout, 1f) + entry.X);
			int right = left + (int)MathF.Ceiling(entry.Slot.Width);
			int top = bitmap.Height - (int)TaskbarOverlayRenderer.BarHeightDip;
			int primary = 0, secondary = 0;
			for (int y = top + 8; y < top + 41; y++)
			for (int x = left + 2; x < right - 2; x++)
			{
				if (bitmap.GetPixel(x, y).Red <= 140) continue;
				if (y >= top + 31) secondary++;
				else primary++;
			}
			return (entry.Slot.Width, primary, secondary);
		}

		var twoLine = Measure(Scene("US"));
		var singleLine = Measure(Scene(""));
		// ENG already decides the slot width; hiding the shorter US line must not widen it either.
		Assert.True(singleLine.Width <= twoLine.Width);
		Assert.InRange(singleLine.PrimaryPixels, 20, 400);
		Assert.Equal(0, singleLine.SecondaryPixels);
		Assert.InRange(twoLine.PrimaryPixels, 20, 400);
		Assert.InRange(twoLine.SecondaryPixels, 5, 400);
	}
}
