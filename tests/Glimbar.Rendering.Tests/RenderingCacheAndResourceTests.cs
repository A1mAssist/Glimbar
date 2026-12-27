using Glimbar.Core.Agents;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Integrations;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Rendering.Painters;
using Glimbar.Services.Integrations;
using SkiaSharp;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class RenderingCacheAndResourceTests
{
	[Fact]
	public void ClipboardIndexKeyInvalidatesOnSourceFilterOrSizeChange()
	{
		ClipboardEntry[] entries = [new("alpha", "alpha", DateTimeOffset.UnixEpoch)];
		Snippet[] snippets = [new("Alpha", "alpha")];
		ClipboardPainter.ClipboardIndexKey key = new(entries, snippets, ClipFilter.All, entries.Length, snippets.Length);

		Assert.True(key.Matches(new(entries, snippets, ClipFilter.All, entries.Length, snippets.Length)));
		Assert.False(key.Matches(new(entries, snippets, ClipFilter.Pinned, entries.Length, snippets.Length)));
		Assert.False(key.Matches(new([entries[0]], snippets, ClipFilter.All, entries.Length, snippets.Length)));
		Assert.False(key.Matches(new(entries, [snippets[0]], ClipFilter.All, entries.Length, snippets.Length)));
		Assert.False(key.Matches(new(entries, snippets, ClipFilter.All, entries.Length + 1, snippets.Length)));
		Assert.False(key.Matches(new(entries, snippets, ClipFilter.All, entries.Length, snippets.Length + 1)));
	}

	[Fact]
	public void ActionBarKeyInvalidatesOnSessionFooterFontOrLanguageChange()
	{
		using SKFont font = new(SKTypeface.Default, 12f);
		using SKFont otherFont = new(SKTypeface.Default, 12f);
		AgentsPainter.ActionBarKey key = new(
			AgentKind.Codex, "Codex:session", AgentState.Working, 42, true, "", 320f, font, "en");

		Assert.Equal(key, new(
			AgentKind.Codex, "Codex:session", AgentState.Working, 42, true, "", 320f, font, "en"));
		Assert.NotEqual(key, key with { State = AgentState.Waiting });
		Assert.NotEqual(key, key with { Pid = null });
		Assert.NotEqual(key, key with { IsExpanded = false });
		Assert.NotEqual(key, key with { HostApp = "Windows Terminal" });
		Assert.NotEqual(key, key with { FooterWidth = 280f });
		Assert.NotEqual(key, key with { CaptionFont = otherFont });
		Assert.NotEqual(key, key with { Language = "zh-Hans" });
	}

	[Fact]
	public void NoticeLayoutKeyInvalidatesOnTimeLabelViewportFontOrLanguageChange()
	{
		using SKFont body = new(SKTypeface.Default, 12f);
		using SKFont caption = new(SKTypeface.Default, 11f);
		using SKFont mono = new(SKTypeface.Default, 10f);
		using SKFont other = new(SKTypeface.Default, 10f);
		NoticeEntry[] entries = [];
		NotificationPainter.NoticeLayoutKey key = new(
			entries, entries.Length, null, "now", 320f, 500f, false, false, body, caption, mono, "en");

		Assert.True(key.Matches(new(entries, entries.Length, null, "now", 320f, 500f, false, false, body, caption, mono, "en")));
		Assert.False(key.Matches(key with { OpenTimeLabel = "1m" }));
		Assert.False(key.Matches(key with { Width = 321f }));
		Assert.False(key.Matches(key with { Height = 501f }));
		Assert.False(key.Matches(key with { ClockTime = true }));
		Assert.False(key.Matches(key with { ReduceMotion = true }));
		Assert.False(key.Matches(key with { MonoFont = other }));
		Assert.False(key.Matches(key with { Language = "zh-Hans" }));
		Assert.False(key.Matches(key with { EntryCount = 1 }));
		Assert.False(key.Matches(key with { Entries = [.. entries] }));
	}

	[Fact]
	public void NoticeCountKeyInvalidatesOnEntriesSeenThroughOrLanguageChange()
	{
		NoticeEntry[] entries = [];
		NotificationPainter.NoticeCountKey key = new(entries, 0, DateTimeOffset.UnixEpoch, "en");

		Assert.True(key.Matches(new(entries, 0, DateTimeOffset.UnixEpoch, "en")));
		Assert.False(key.Matches(key with { SeenThrough = DateTimeOffset.UnixEpoch.AddSeconds(1) }));
		Assert.False(key.Matches(key with { Language = "zh-Hans" }));
		Assert.False(key.Matches(key with { EntryCount = 1 }));
		Assert.False(key.Matches(key with { Entries = [.. entries] }));
	}
}

// Island and taskbar previews populate the same process-wide cache between draws.
[CollectionDefinition(nameof(BatteryGeometryTests), DisableParallelization = true)]
public sealed class BatteryGeometryCollection { }

[Collection(nameof(BatteryGeometryTests))]
public sealed class BatteryGeometryTests
{
	[Fact]
	public void BatteryGeometryIsReusedAndClearedWithoutChangingPixels()
	{
		BatteryGlyphPainter.ClearGeometryCache();
		try
		{
			SKPoint center = new(24.5f, 24.25f);
			byte[] first = RenderBattery(center);
			Assert.Equal(1, BatteryGlyphPainter.CachedGeometryCount);

			byte[] cached = RenderBattery(center);
			Assert.Equal(1, BatteryGlyphPainter.CachedGeometryCount);
			Assert.Equal(first, cached);

			BatteryGlyphPainter.ClearGeometryCache();
			Assert.Equal(0, BatteryGlyphPainter.CachedGeometryCount);

			byte[] recreated = RenderBattery(center);
			Assert.Equal(1, BatteryGlyphPainter.CachedGeometryCount);
			Assert.Equal(first, recreated);

			RenderBattery(new SKPoint(25f, 24.25f));
			Assert.Equal(2, BatteryGlyphPainter.CachedGeometryCount);
		}
		finally
		{
			BatteryGlyphPainter.ClearGeometryCache();
		}
		Assert.Equal(0, BatteryGlyphPainter.CachedGeometryCount);
	}

	private static byte[] RenderBattery(SKPoint center)
	{
		using SKBitmap bitmap = new(new SKImageInfo(64, 64, SKColorType.Bgra8888, SKAlphaType.Premul));
		using SKCanvas canvas = new(bitmap);
		canvas.Clear(SKColors.Transparent);
		using SKPaint fill = new() { IsAntialias = true };
		using SKPaint stroke = new() { IsAntialias = true };
		BatteryGlyphPainter.Draw(canvas, center, 1f, 73, true,
			new SKColor(240, 240, 240), BatteryGlyphPainter.ChargeFill, new SKColor(20, 20, 20), fill, stroke);
		return bitmap.Bytes;
	}
}
