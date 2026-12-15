using System.IO;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class NoticeRenderingTests
{
	private static NoticeEntry Notice(string app, string title, string body, int minutes) =>
		new(new NotificationItem((uint)minutes, app, "", title, body, null, NoticeGlyph.Message),
			DateTimeOffset.Now.AddMinutes(-minutes), null);

	private static readonly NoticeEntry[] Messages =
	[
		Notice("Mail", "Design review", "The new layouts are ready for feedback.", 2),
		Notice("Chat", "Sam", "Meet by the entrance at 7?", 5),
		Notice("Mail", "Project notes", "The last three screens and the draft for the team meeting are attached. Please review before Friday.", 9),
		Notice("Calendar", "Team meeting", "Meeting room A", 17),
		Notice("Files", "Download finished", "Open the project folder to see the files.", 21)
	];

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void NoticeStackUsesOriginalIndicesAndClippedHitRegions(bool expanded)
	{
		using var renderer = new IslandRenderer(new IslandMetrics()) { ReduceMotion = true };
		using var bitmap = new SKBitmap(760, 464);
		using var canvas = new SKCanvas(bitmap);
		canvas.Clear(SKColors.Black);
		canvas.Scale(2);
		int saved = canvas.SaveCount;
		var content = new PanelContent
		{
			Notices = Messages,
			NoticeExpanded = expanded ? new HashSet<string> { "Mail" } : null
		};
		renderer.Pointer = new SKPoint(140, 49);
		renderer.DrawNoticePanel(canvas, SKRect.Create(380, 232), 1, content);
		Assert.Equal(saved, canvas.SaveCount);
		Assert.Equal(170f, renderer.NoticeScrollMetrics.Viewport);
		Assert.Equal(expanded ? 277f : 201f, renderer.NoticeScrollMetrics.Content);
		Assert.Equal(!expanded, renderer.IsCollapsedNoticeStack(Messages[0]));
		Assert.Equal(IslandHit.NoticeScrollbar, renderer.HitTest(370, 110).Kind);
		Assert.True(renderer.PageNoticeScroll(196, 0) > 0);
		Assert.True(renderer.DragNoticeScroll(35, 90, 0) > 0);
		Assert.NotEqual(IslandHit.NoticeItem, renderer.HitTest(60, 200).Kind);
		if (expanded)
		{
			Assert.Equal(IslandHit.NoticeStackCollapse, renderer.HitTest(346, 39).Kind);
			Assert.Equal(new Hit(IslandHit.NoticeItem, 2), renderer.HitTest(60, 133));
			Assert.True(renderer.HasTruncatedNoticeText(Messages[2]));
			Assert.Equal(0f, renderer.GetExpandedNoticeOffset(Messages[0], 0));
			Assert.True(renderer.GetExpandedNoticeOffset(Messages[4], 0) > 0);
			float offset = Assert.IsType<float>(renderer.GetExpandedNoticeOffset(Messages[2], 0));
			using var detailRenderer = new IslandRenderer(new IslandMetrics()) { ReduceMotion = true };
			using var detailBitmap = new SKBitmap(760, 464);
			using var detailCanvas = new SKCanvas(detailBitmap);
			detailCanvas.Scale(2);
			detailCanvas.Clear(SKColors.Black);
			detailRenderer.DrawNoticePanel(detailCanvas, SKRect.Create(380, 232), 1,
				content with { NoticeOpen = Messages[2], NoticesScroll = offset });
			float growth = detailRenderer.NoticeScrollMetrics.Content - renderer.NoticeScrollMetrics.Content;
			Assert.True(growth > 0);
			Assert.Equal(Math.Max(0, 80 + 44 + growth - 170), offset);
			Assert.Equal(new Hit(IslandHit.NoticeItem, 2), detailRenderer.HitTest(60, 108 + 40 + growth - offset));
			SavePreview(detailBitmap, "detail.png");
		}
		else
		{
			Assert.Equal(new Hit(IslandHit.NoticeStackNext, 0), renderer.HitTest(348, 57));
			Assert.Equal(new Hit(IslandHit.NoticeItem, 1), renderer.HitTest(60, 100));
			Assert.Null(renderer.GetExpandedNoticeOffset(Messages[2], 0));
		}
		SavePreview(bitmap, expanded ? "expanded.png" : "collapsed.png");
	}

	private static void SavePreview(SKBitmap bitmap, string file)
	{
		if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_RENDER_DIR") is { Length: > 0 } directory)
		{
			Directory.CreateDirectory(directory);
			using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
			File.WriteAllBytes(Path.Combine(directory, file), data.ToArray());
		}
	}

	[Fact]
	public void WrappingConsumesEachWordOnceAndKeepsCompleteTextElements()
	{
		using var renderer = new IslandRenderer(new IslandMetrics());
		using var font = new SKFont(SKTypeface.Default, 14);
		const string words = "one two three four five six seven eight nine ten";
		var lines = renderer.WrapTextLinesCore("  " + words + "  ", font, 72, 15);
		Assert.True(lines.Length >= 3);
		Assert.Equal(words, string.Join(" ", lines));
		Assert.Equal(["👩‍💻", "e\u0301", "好"], renderer.WrapTextLinesCore("👩‍💻e\u0301好", font, 0, 5));
		Assert.Empty(renderer.WrapTextLinesCore("  ", font, 20, 1));
		Assert.EndsWith("…", renderer.WrapTextLinesCore(words, font, 72, 2)[^1]);
	}

	[Fact]
	public void RemovingAllRowsResetsScrollAndExpansion()
	{
		using var renderer = new IslandRenderer(new IslandMetrics()) { ReduceMotion = true };
		using var bitmap = new SKBitmap(380, 232);
		using var canvas = new SKCanvas(bitmap);
		var bounds = SKRect.Create(380, 232);
		renderer.DrawNoticePanel(canvas, bounds, 1, new PanelContent { Notices = Messages });
		renderer.DrawNoticePanel(canvas, bounds, 1, new PanelContent { Notices = [] });
		Assert.Equal((0f, 0f), renderer.NoticeScrollMetrics);
		Assert.False(renderer.IsCollapsedNoticeStack(Messages[0]));
		Assert.Null(renderer.GetExpandedNoticeOffset(Messages[0], 0));
		Assert.Equal(0, renderer.PageNoticeScroll(100, 0));
	}
}
