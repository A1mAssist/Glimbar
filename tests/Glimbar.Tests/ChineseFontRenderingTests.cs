using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Common;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Widgets;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using Glimbar.Widgets;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class ChineseFontRenderingTests(Xunit.Abstractions.ITestOutputHelper output)
{
	private const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;
	private const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Instance;
	private static string SelectedKey => FontCatalog.FontOptions.Single(f => f.Label == FontCatalog.SelectedFontName).Key;

	[Fact]
	public async Task SettingsUseOneSimplifiedChineseFamilyForTextAndPunctuation()
	{
		await UiDispatcher.Dispatcher.InvokeAsync(() =>
		{
			foreach (string field in new[] { "_bodyFontFamily", "_monoFontFamily" })
			{
				var family = (FontFamily)typeof(IslandWindowHost).GetField(field, Static)!.GetValue(null)!;
				foreach (var weight in new[] { FontWeights.Normal, FontWeights.SemiBold })
				{
					var face = new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal);
					var text = new FormattedText("常规，设置。 Ctrl+F12", CultureInfo.GetCultureInfo("en-US"),
						FlowDirection.LeftToRight, face, 14, Brushes.White, 1);
					var visual = new DrawingVisual();
					using (var context = visual.RenderOpen()) context.DrawText(text, new Point());
					var runs = visual.Drawing.Children.OfType<DrawingGroup>().SelectMany(group => group.Children)
						.OfType<GlyphRunDrawing>().Select(drawing => drawing.GlyphRun).ToArray();
					Assert.NotEmpty(runs);
					var shortcut = Assert.Single(runs, run => run.Characters.Contains('F'));
					Assert.Contains(field == "_monoFontFamily" ? "Geist Mono" : FontCatalog.SelectedFontName,
						shortcut.GlyphTypeface.FamilyNames.Values);
					foreach (var run in runs)
						output.WriteLine($"{new string(run.Characters.ToArray())} {run.GlyphTypeface.FontUri} {run.GlyphTypeface.Weight}");
					if (Fonts.SystemFontFamilies.Any(f => f.Source == "Microsoft YaHei UI"))
					{
						var chinese = Assert.Single(runs, run => run.Characters.Any(c => c > 127));
						Assert.Contains("Microsoft YaHei UI", chinese.GlyphTypeface.FamilyNames.Values);
						Assert.Equal(weight == FontWeights.Normal ? FontWeights.Normal : FontWeights.Bold, chinese.GlyphTypeface.Weight);
					}
				}
			}
		});
	}

	[Fact]
	public async Task AppearanceChangesTheOpenWindowAndExistingPreview()
	{
		await UiDispatcher.Dispatcher.InvokeAsync(async () =>
		{
			var host = typeof(IslandWindowHost);
			string language = GlimbarLocalization.CurrentLanguage.Code;
			string original = SelectedKey;
			var log = AppLogger.Sink;
			var settings = new AppSettings { Language = "zh-Hans", Font = "geist", ReduceMotion = true };
			var context = new SettingsContext(false, false, () => false, enabled => new(true, enabled), 2,
				() => false, () => false, () => false);
			Window? window = null;
			try
			{
				AppLogger.Sink = _ => { };
				GlimbarLocalization.SetLanguage(settings.Language);
				var page = IslandWindowHost.BuildGeneralSettingsPage(settings, context, edit => settings = edit(settings));
				var appearance = host.GetMethod("GetSettingsAppearance", Static)!.Invoke(null, null);
				ContentControl content;
				(window, content) = ((Window, ContentControl))host.GetMethod("CreateSettingsWindowShell", Static)!.Invoke(null, [appearance])!;
				window.WindowStartupLocation = WindowStartupLocation.Manual;
				window.Left = window.Top = -10000;
				window.ShowActivated = window.ShowInTaskbar = false;
				content.Content = page;
				window.Show();
				Find<Button>(content).Single(b => AutomationProperties.GetName(b) == GlimbarLocalization.Translate("Appearance"))
					.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
				await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
				var inter = Find<ToggleButton>(content).Single(b => Equals(b.Tag, "inter"));
				var viewer = Find<WheelScrollViewer>(content).Single(v => v.IsAncestorOf(inter));
				viewer.ScrollToVerticalOffset(inter.TranslatePoint(new Point(), (UIElement)viewer.Content).Y - 145);
				viewer.UpdateLayout();
				async Task<string> PreviewFont()
				{
					await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
					var preview = Find<IslandSurfaceHost>(content).Single();
					var image = Find<Image>(preview).Single();
					for (int i = 0; image.Source == null && i < 100; i++) await Task.Delay(20);
					Assert.IsType<WriteableBitmap>(image.Source);
					if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_RENDER_DIR") != null) await Task.Delay(600);
					SavePage((FrameworkElement)window.Content, $"appearance-zh-Hans-{settings.Font}.png");
					var renderer = typeof(IslandSurfaceHost).GetField("_renderer", Instance)!.GetValue(preview);
					return ((SKFont)typeof(IslandRenderer).GetField("_titleFont", Instance)!.GetValue(renderer)!).Typeface.FamilyName;
				}
				string initial = await PreviewFont();
				inter.IsChecked = true;
				string updated = await PreviewFont();
				output.WriteLine($"Setting: {settings.Font}, window: {window.FontFamily.Source}, preview: {initial} -> {updated}");
				Assert.Equal("inter", settings.Font);
				Assert.Contains("./#Inter,", window.FontFamily.Source);
				Assert.Equal(("Geist", "Inter"), (initial, updated));
				var selected = Find<ToggleButton>(content).Single(b => Equals(b.Tag, "inter"));
				Assert.True(selected.IsChecked);
				Assert.Equal(window.FontFamily, selected.FontFamily);
			}
			finally
			{
				if (window != null) host.GetMethod("CloseSettingsWindowShell", Static)!.Invoke(null, [window]);
				host.GetMethod("ReleaseSettingsContent", Static)!.Invoke(null, null);
				FontCatalog.SelectFont(original);
				host.GetMethod("RefreshFontFamily", Static)!.Invoke(null, null);
				GlimbarLocalization.SetLanguage(language);
				AppLogger.Sink = log;
			}
		}).Task.Unwrap();
	}

	private static void SavePage(FrameworkElement root, string filename)
	{
		if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_RENDER_DIR") is not { Length: > 0 } directory) return;
		Directory.CreateDirectory(directory);
		var bitmap = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
		bitmap.Render(root);
		var encoder = new PngBitmapEncoder();
		encoder.Frames.Add(BitmapFrame.Create(bitmap));
		using var stream = File.Create(Path.Combine(directory, filename));
		encoder.Save(stream);
	}

	private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
	{
		foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
		{
			if (child is T match) yield return match;
			foreach (var descendant in Find<T>(child)) yield return descendant;
		}
	}

	[Theory]
	[InlineData("geist", 1f)]
	[InlineData("geist", 2f)]
	[InlineData("inter", 2f)]
	public void ChineseNoticesKeepSelectedLatinTypefaceAndFitTheirRows(string key, float dpi)
	{
		string language = GlimbarLocalization.CurrentLanguage.Code;
		string original = SelectedKey;
		try
		{
			GlimbarLocalization.SetLanguage("zh-Hans");
			FontCatalog.SelectFont(key);
			using var renderer = new IslandRenderer(new IslandMetrics()) { ReduceMotion = true };
			using var bitmap = new SKBitmap((int)(380 * dpi), (int)(232 * dpi));
			using var canvas = new SKCanvas(bitmap);
			canvas.Clear(SKColors.Black);
			canvas.Scale(dpi);
			var mail = new NoticeEntry(new NotificationItem(1, "邮件", "", "Glimbar 会议通知 14:30",
				"常规，设置。请按 Ctrl+F12 打开外观选项（简体中文）。", null, NoticeGlyph.Message), DateTimeOffset.Now.AddMinutes(-2), null);
			var chat = new NoticeEntry(new NotificationItem(2, "消息", "", "设计评审 · 上海 Studio A",
				"今天下午 3 点见。请带上第一版设计稿和最新的会议纪要，我们一起核对全部细节。", null, NoticeGlyph.Message), DateTimeOffset.Now.AddMinutes(-5), null);
			renderer.DrawNoticePanel(canvas, SKRect.Create(380, 232), 1, new PanelContent { Notices = [mail, chat] });
			IslandFrameSample.SavePreview(bitmap, $"notices-zh-Hans-{key}-{dpi * 100:0}.png");
			Assert.True(renderer.HasTruncatedNoticeText(chat));
			Assert.Equal(FontCatalog.SelectedFontName, FontCatalog.GetTypefaceForCurrentLanguage(SKFontStyleWeight.SemiBold)?.FamilyName);
		}
		finally
		{
			FontCatalog.SelectFont(original);
			GlimbarLocalization.SetLanguage(language);
		}
	}

	[Fact]
	public void TaskbarMeasuresTheChineseInputLabelAndDrawsMixedTextAfterReload()
	{
		var scene = new TaskbarScene([], new Dictionary<string, SKImage>(), [], default, TaskbarExtras.Empty,
			IslandFrameSample.Now.DateTime, _ => false) { Input = new LanguageTag.LanguageTagValue("简体中文", "拼音输入法") };
		using var renderer = new TaskbarOverlayRenderer { IsIslandStyle = true };
		var layout = renderer.BuildArrangement(scene);
		renderer.RefreshLanguageFonts();
		var input = Assert.Single(layout.Slots, slot => slot.Slot.Kind == TaskbarSlotKind.Input);
		if (SKFontManager.Default.MatchFamily("Microsoft YaHei UI") != null)
			Assert.True(input.Slot.Width >= 5 * 11 + 24);
		using var bitmap = new SKBitmap(880, 208);
		using var canvas = new SKCanvas(bitmap);
		renderer.DrawTaskbar(canvas, 2, 440, 104, scene, layout, layout.Width,
			new TaskbarPointer(-1, -1, "Glimbar 设计评审（上海） · Ctrl+F12", 220));
		IslandFrameSample.SavePreview(bitmap, "taskbar-zh-Hans-200.png");
	}

	[Theory]
	[InlineData(1f)]
	[InlineData(1.5f)]
	[InlineData(2f)]
	public void PinyinKeepsTheCompactGlyphAfterSwitchingLayoutsAndRefreshingFonts(float dpi)
	{
		var quick = new QuickStatus(new NetworkSnapshot(NetworkKind.Wifi, 4), .6f, false, true, 68, false);
		var scene = new TaskbarScene([], new Dictionary<string, SKImage>(), [], quick, TaskbarExtras.Empty,
			IslandFrameSample.Now.DateTime, _ => false);
		using var renderer = new TaskbarOverlayRenderer { IsIslandStyle = true };
		using var bitmap = new SKBitmap((int)(380 * dpi), (int)(62 * dpi));
		using var canvas = new SKCanvas(bitmap);
		int glyphLeft = 0, glyphRight = 0;
		float Draw(long layoutId)
		{
			scene.Input = LanguageTag.FromLanguageId(layoutId);
			var layout = renderer.BuildArrangement(scene);
			renderer.DrawTaskbar(canvas, dpi, 380, 62, scene, layout, layout.Width, TaskbarPointer.None);
			var entry = Assert.Single(layout.Slots, slot => slot.Slot.Kind == TaskbarSlotKind.Input);
			float origin = TaskbarOverlayRenderer.GetSlotOriginX(380, layout, dpi);
			glyphLeft = (int)MathF.Floor((origin + entry.X) * dpi) - 1;
			glyphRight = (int)MathF.Ceiling((origin + entry.X + entry.Slot.Width) * dpi) + 1;
			return entry.Slot.Width;
		}

		Assert.Equal(68f, Draw(0xE00E0804));
		var first = bitmap.Bytes;
		Assert.True(Draw(0x04090409) > 36f);
		Assert.False(first.AsSpan().SequenceEqual(bitmap.Bytes));
		renderer.RefreshLanguageFonts();
		Assert.Equal(68f, Draw(0x08040804));
		var afterRefresh = bitmap.Bytes;
		int stride = bitmap.Width * 4;
		for (int y = 0; y < bitmap.Height; y++)
		for (int x = glyphLeft; x < glyphRight; x++)
			Assert.Equal(first.AsSpan().Slice(y * stride + x * 4, 4).ToArray(), afterRefresh.AsSpan().Slice(y * stride + x * 4, 4).ToArray());
		IslandFrameSample.SavePreview(bitmap, $"pinyin-{dpi * 100:0}.png");
	}

	[Fact]
	public void ChangingBrowserFontKeepsTheSharedFaceAliveForOtherWindows()
	{
		string original = SelectedKey;
		try
		{
			FontCatalog.SelectFont("nunito");
			var borrowed = FontCatalog.GetSelectedTypeface(SKFontStyleWeight.Normal)!;
			var chrome = new BrowserChromeController();
			var ensureFont = typeof(BrowserChromeController).GetMethod("EnsureChromeFont", Instance)!;
			ensureFont.Invoke(chrome, [1f]);
			FontCatalog.SelectFont("inter");
			ensureFont.Invoke(chrome, [1f]);
			var font = (SKFont)typeof(BrowserChromeController).GetField("_font", Instance)!.GetValue(chrome)!;
			string actual = font.Typeface.FamilyName;
			typeof(BrowserChromeController).GetMethod("ResetFontCache", Instance)!.Invoke(chrome, null);
			Assert.NotEqual(IntPtr.Zero, borrowed.Handle);
			Assert.Equal("Inter", actual);
			FontCatalog.SelectFont("nunito");
			var face = FontCatalog.GetSelectedTypeface(SKFontStyleWeight.Normal);
			Assert.Same(borrowed, face);
			Assert.Equal("Nunito", borrowed.FamilyName);
		}
		finally
		{
			FontCatalog.SelectFont(original);
		}
	}

	[Theory]
	[InlineData("窗外的雨慢慢停下来，远处的灯亮了。")]
	[InlineData("A quiet road through the hills and back")]
	[InlineData("中文 Mixed 👩‍💻 e\u0301 清晨，早安")]
	public void LyricsWrapOnceWithinTheDrawerWithoutSplittingTextElements(string text)
	{
		using var drawer = new LyricsDrawerWidget(() => throw new InvalidOperationException(), () => { }, _ => { });
		var build = typeof(LyricsDrawerWidget).GetMethod("BuildLinePlacements", Instance)!
			.CreateDelegate<Func<LyricSheet, float, float, List<LyricsDrawerWidget.LyricsLinePlacement>>>(drawer);
		var sheet = new LyricSheet([new LyricLine(TimeSpan.Zero, text)], true);
		var line = Assert.Single(build(sheet, 108, 1));
		Assert.True(line.Rows.Length > 1);
		Assert.Equal(text.Replace(" ", ""), string.Concat(line.Rows).Replace(" ", ""));
		Assert.Equal(FontCatalog.SelectedFontName, line.Face.FamilyName);
		using var shaper = new TextShaperCache();
		using var font = new SKFont(line.Face, 23);
		Assert.All(line.Rows, row => Assert.True(shaper.MeasureText(row, font) <= 108, row));
		var narrow = Assert.Single(build(sheet, 1, 1));
		Assert.Equal(new StringInfo(text.Replace(" ", "")).LengthInTextElements, narrow.Rows.Length);
		Assert.All(narrow.Rows, row => Assert.Equal(1, new StringInfo(row).LengthInTextElements));
	}

	[Fact]
	public void ChineseLineBreaksKeepPunctuationWithItsWordAcrossPanels()
	{
		using var renderer = new IslandRenderer(new IslandMetrics());
		using var font = new SKFont(FontCatalog.GetSelectedTypeface(SKFontStyleWeight.Normal), 16);
		using var shaper = new TextShaperCache();
		using var layout = new TextLayoutEngine(16);
		using var drawer = new LyricsDrawerWidget(() => throw new InvalidOperationException(), () => { }, _ => { });
		var wrap = typeof(LyricsDrawerWidget).GetMethod("WrapLines", Instance)!
			.CreateDelegate<Func<string, SKFont, float, string[]>>(drawer);
		foreach (var text in new[] { "天地间。", "天空（晴）", "早安呀！" })
		{
			float width = shaper.MeasureText(text[..3], font) + 1;
			string[] expected = [text[..2], text[2..]];
			Assert.Equal(expected, wrap(text, font, width));
			Assert.Equal(expected, renderer.WrapTextLinesCore(text, font, width, 3));
			Assert.Equal(expected, renderer.WrapPreviewText(text, font, width, 3));
			var chat = layout.LayoutWords([(text, false, SKColors.White)], 0, width);
			Assert.Equal(2, chat.Lines);
			Assert.Equal(2, chat.Runs.Where(run => run.Line == 0).Sum(run => run.Run.Glyphs.Length));
		}
		Assert.Equal(1, TextLineBreak.BeforePunctuation("好。", 0, 1));
		Assert.Equal(1, TextLineBreak.BeforePunctuation("中👩‍💻！", 0, "中👩‍💻".Length));
	}

	[Fact]
	public void ChineseLyricsDrawInsideTheBodyAtDesktopScale()
	{
		using var drawer = new LyricsDrawerWidget(() => throw new InvalidOperationException(), () => { }, _ => { });
		using var bitmap = new SKBitmap(570, 636);
		using var canvas = new SKCanvas(bitmap);
		var background = new SKColor(24, 25, 30);
		canvas.Clear(background);
		var body = SKRect.Create(33, 12, 504, 612);
		var frame = new LyricsDrawerWidget.LyricsDrawerFrame(SKRect.Create(570, 636), default, default, default, body, default, default, 1.5f);
		var sheet = new LyricSheet([
			new LyricLine(TimeSpan.Zero, "窗外的雨慢慢停下来，远处的灯亮了。"),
			new LyricLine(TimeSpan.FromSeconds(8), "小巷尽头，电车轻轻拐了弯"),
			new LyricLine(TimeSpan.FromSeconds(16), "下一站 · 上海 Shanghai"),
			new LyricLine(TimeSpan.FromSeconds(24), "我们数着那些陌生又熟悉的街道。")], true);
		typeof(LyricsDrawerWidget).GetField("_scrollOffset", Instance)!.SetValue(drawer, float.NaN);
		typeof(LyricsDrawerWidget).GetMethod("DrawLyrics", Instance)!.Invoke(drawer,
			[canvas, frame, sheet, IslandFrameSample.Playing with { IsPlaying = false }, 0d]);
		IslandFrameSample.SavePreview(bitmap, "lyrics-zh-Hans-150.png");
		var pixels = bitmap.Pixels;
		Assert.Contains(pixels, pixel => pixel.Red > 180);
		for (int y = 0; y < bitmap.Height; y++)
		{
			Assert.Equal(background, pixels[y * bitmap.Width + (int)body.Left - 1]);
			Assert.Equal(background, pixels[y * bitmap.Width + (int)body.Right]);
		}
	}

	[Fact]
	public void ChineseFallbackPreservesWeightAndReturnsToTheBaseFont()
	{
		if (SKFontManager.Default.MatchFamily("Microsoft YaHei UI") == null) return;
		using var layout = new TextLayoutEngine(16);
		foreach (bool bold in new[] { false, true })
		{
			var runs = layout.ShapeEllipsizedText("AB中文，设置。12", bold, 500);
			Assert.Equal(3, runs.Count);
			Assert.Same(runs[0].Font, runs[2].Font);
			Assert.Equal(FontCatalog.SelectedFontName, runs[0].Font.Typeface.FamilyName);
			Assert.Equal("Microsoft YaHei UI", runs[1].Font.Typeface.FamilyName);
			Assert.Equal(bold ? 700 : 400, runs[1].Font.Typeface.FontWeight);
			Assert.Equal(6, runs[1].Glyphs.Length);
			Assert.DoesNotContain((ushort)0, runs[1].Glyphs);
		}
	}

	[Fact]
	public void ReloadedMusicWidgetMatchesAFreshRendererWithTheNewFont()
	{
		string original = SelectedKey;
		try
		{
			FontCatalog.SelectFont("geist");
			var media = IslandFrameSample.Playing with { Title = "中 · A123", Artist = "Studio 上海", IsPlaying = false };
			var content = IslandFrameSample.CreateWidgetContent();
			using var renderer = new IslandRenderer(new IslandMetrics());
			renderer.SetMediaSnapshot(media, null);
			using var initial = renderer.RenderWidgetPicture(WidgetTiles.MusicRecord, content, IslandFrameSample.Now, 1.5f)!;
			FontCatalog.SelectFont("inter");
			renderer.ReloadFonts();
			using var reloaded = renderer.RenderWidgetPicture(WidgetTiles.MusicRecord, content, IslandFrameSample.Now, 1.5f)!;
			using var fresh = new IslandRenderer(new IslandMetrics());
			fresh.SetMediaSnapshot(media, null);
			using var expected = fresh.RenderWidgetPicture(WidgetTiles.MusicRecord, content, IslandFrameSample.Now, 1.5f)!;
			int bytes = expected.Width * expected.Height * 4;
			Assert.False(initial.Pixels.AsSpan(0, bytes).SequenceEqual(expected.Pixels.AsSpan(0, bytes)));
			Assert.True(reloaded.Pixels.AsSpan(0, bytes).SequenceEqual(expected.Pixels.AsSpan(0, bytes)));
		}
		finally
		{
			FontCatalog.SelectFont(original);
		}
	}

	[Fact]
	public void NarrowingTheLastLineBelowTheEllipsisWidthInvalidatesItsCachedFit()
	{
		using var renderer = new IslandRenderer(new IslandMetrics());
		using var font = new SKFont(FontCatalog.GetDefaultTypeface(SKFontStyleWeight.Normal), 16);
		float width = font.MeasureText("…");
		Assert.Equal("…", Assert.Single(renderer.WrapTextLinesCore("中文 ABC", font, width, 1)));
		Assert.Empty(Assert.Single(renderer.WrapTextLinesCore("中文 ABC", font, width - 0.01f, 1)));
	}

	[Fact]
	public void RepeatedMixedTitlesReuseTheirFitUntilTheFontSizeOrWidthChanges()
	{
		using var shaper = new TextShaperCache();
		using var font = new SKFont(FontCatalog.GetSelectedTypeface(SKFontStyleWeight.Bold), 15);
		const string title = "十二月的夜晚 · December in Shanghai 👩‍💻";
		var fitted = shaper.Ellipsize(title, font, 112);
		Assert.EndsWith("…", fitted);
		long before = GC.GetAllocatedBytesForCurrentThread();
		for (int i = 0; i < 120; i++)
		{
			_ = FontCatalog.GetSelectedTypeface(SKFontStyleWeight.Bold);
			_ = shaper.Ellipsize(title, font, 112);
		}
		long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
		output.WriteLine($"120 warm title fits including face lookup: {bytes} bytes");
		Assert.InRange(bytes, 0, 1024);
		Assert.True(shaper.MeasureText(shaper.Ellipsize(title, font, 65), font) <= 65);
		Assert.Equal(title, shaper.Ellipsize(title, font, 600));
		font.Size = 30;
		var larger = shaper.Ellipsize(title, font, 112);
		Assert.NotEqual(fitted, larger);
		Assert.True(shaper.MeasureText(larger, font) <= 112);
	}

	[Fact]
	public void NarrowRowsKeepTextElementsTogetherAndDoNotOverflowWithAnEllipsis()
	{
		using var layout = new TextLayoutEngine(16);
		var wrapped = layout.LayoutWords([("中👩‍💻e\u0301文", false, SKColors.White)], 0, 1);
		Assert.Equal(4, wrapped.Lines);
		Assert.Empty(layout.ShapeEllipsizedText("ABC中文", false, 1));
		using var renderer = new IslandRenderer(new IslandMetrics());
		using var font = new SKFont(FontCatalog.GetSelectedTypeface(SKFontStyleWeight.Normal), 16);
		Assert.Equal("", Assert.Single(renderer.WrapTextLinesCore("ABC中文", font, 1, 1)));
		using var shaper = new TextShaperCache();
		const string title = "打开👩‍💻e\u0301程序窗口（测试）";
		Assert.Empty(shaper.Ellipsize(title, font, 1));
		var boundaries = StringInfo.ParseCombiningCharacters(title);
		for (int width = 16; width < 160; width += 3)
		{
			string result = shaper.Ellipsize(title, font, width);
			Assert.True(shaper.MeasureText(result, font) <= width);
			if (result != title && result != "") Assert.Contains(result.Length - 1, boundaries);
		}
	}
}
