using Glimbar.Core.Integrations;
using Glimbar.Core.UiSupport;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using SkiaSharp;
using static Glimbar.Tests.IslandFrameSample;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class IslandPanelGeometryTests
{
	private const float Dpi = 1.5f;
	private readonly IslandMetrics _metrics = new();

	private CardPanelController Open(CardPanel panel, bool side = false)
	{
		var controller = new CardPanelController(_metrics);
		controller.SetSidePlacement(side);
		controller.SetMediaSessionAvailable(true);
		controller.SelectPanel(panel);
		controller.SetOpenRequested(true);
		controller.SnapToTargets();
		return controller;
	}

	private static SKBitmap Draw(IslandRenderer renderer, CardPanelController controller, PanelContent content,
		float width, float height, string file)
	{
		var bitmap = new SKBitmap((int)MathF.Ceiling(width * Dpi), (int)MathF.Ceiling(height * Dpi));
		using var canvas = new SKCanvas(bitmap);
		canvas.Clear(SKColors.Transparent);
		renderer.DrawFrame(canvas, Dpi, width, controller, Playing, null, default, content, Now, 1);
		SavePreview(bitmap, file);
		return bitmap;
	}

	[Theory]
	[InlineData(IslandSide.Left, 1.3f, true)]
	[InlineData(IslandSide.Right, 1.3f, false)]
	[InlineData(IslandSide.Right, 0.8f, true)]
	[InlineData(IslandSide.Left, 0.8f, false)]
	public void SidePanelKeepsTheScaledFrameAndItsControlsInsideTheStage(IslandSide side, float zoom, bool atTop)
	{
		float width = _metrics.ExpandedWidth * MathF.Max(1, zoom) + _metrics.TopOffset + 2 * _metrics.StagePadding;
		float height = _metrics.MaxExpandedHeight * MathF.Max(1, zoom) + 2 * _metrics.StagePadding;
		var controller = Open(CardPanel.Launcher, side: true);
		controller.OpenCaptures(CaptureKind.Screenshot);
		controller.SnapToTargets();
		using var renderer = new IslandRenderer(_metrics)
		{
			Side = side, StageHeight = height, SideCenterY = atTop ? 0 : height, OpenScale = zoom, ReduceMotion = true
		};
		using var bitmap = Draw(renderer, controller, new PanelContent { Launcher = new([], false, true) },
			width, height, $"captures-{side}-{zoom * 100:0}.png");
		var bounds = renderer.GetWindowShape(controller, width).Rect;
		Assert.Equal(_metrics.SideMargin, atTop ? bounds.Top : height - bounds.Bottom, 3);
		float tabY = bounds.Top + 13 * zoom;
		float buttonY = bounds.Bottom - 25 * zoom;
		Assert.Equal(IslandHit.Tab, renderer.HitTest(bounds.MidX, tabY).Kind);
		Assert.Equal(IslandHit.CaptureTake, renderer.HitTest(bounds.MidX, buttonY).Kind);
		Assert.Equal(255, bitmap.GetPixel((int)(bounds.MidX * Dpi), (int)(tabY * Dpi)).Alpha);
		Assert.Equal(255, bitmap.GetPixel((int)(bounds.MidX * Dpi), (int)(buttonY * Dpi)).Alpha);
		float cornerX = bounds.Left + 2 * zoom, cornerY = bounds.Top + 2 * zoom;
		Assert.Equal(0, bitmap.GetPixel((int)(cornerX * Dpi), (int)(cornerY * Dpi)).Alpha);
		Assert.Equal(Hit.None, renderer.HitTest(cornerX, cornerY));
	}

	[Theory]
	[InlineData(1, CardPanel.Widgets)]
	[InlineData(-1, CardPanel.Shelf)]
	public void WheelStepsDuringTheFadeAccumulateAndCanReverse(int secondStep, CardPanel expected)
	{
		var controller = Open(CardPanel.Shelf);
		controller.CyclePanel(1);
		controller.AdvanceAnimations(1f / 60);
		controller.CyclePanel(secondStep);
		for (int frame = 0; frame < 90; frame++) controller.AdvanceAnimations(1f / 60);
		Assert.Equal(expected, controller.CurrentPanel);
		Assert.Equal(controller.GetPanelHeight(expected), controller.Height);
		Assert.Equal(1f, controller.ExpandedOpacity);
		Assert.False(controller.IsAnimating);
	}

	[Fact]
	public void ExpiredMediaTabCannotLeaveABlankPanelAtTheEndOfTheFade()
	{
		var controller = Open(CardPanel.Shelf);
		controller.SelectPanel(CardPanel.Media);
		controller.SetMediaSessionAvailable(false);
		controller.SnapToTargets();
		Assert.Equal(CardPanel.Shelf, controller.CurrentPanel);
		Assert.Equal(_metrics.ShelfHeight, controller.Height);
	}

	[Fact]
	public void ExplicitSelectionWinsOverTheTabRememberedDuringCollapse()
	{
		var controller = Open(CardPanel.Shelf);
		controller.SelectPanel(CardPanel.Clipboard);
		controller.SetOpenRequested(false);
		for (int frame = 0; frame < 90; frame++) controller.AdvanceAnimations(1f / 60);
		Assert.Equal(CardPanel.Clipboard, controller.LastPanel);
		Assert.Equal(CardPanel.Media, controller.CurrentPanel);
		controller.SelectPanel(CardPanel.Media);
		controller.SetOpenRequested(true);
		controller.SnapToTargets();
		Assert.Equal(CardPanel.Media, controller.CurrentPanel);
		Assert.Equal(_metrics.MusicHeight, controller.Height);
	}

	[Theory]
	[InlineData(5, 0)]
	[InlineData(6, 1)]
	public void ShelfDoesNotOfferToScrollPastTheLastFile(int count, int scroll)
	{
		var controller = Open(CardPanel.Shelf);
		using var renderer = new IslandRenderer(_metrics) { ReduceMotion = true };
		var content = new PanelContent { Shelf = Folders(count), ShelfScroll = scroll };
		using var bitmap = Draw(renderer, controller, content, 456, 170, $"shelf-{count}.png");
		var bounds = renderer.GetIslandBounds(controller, 456);
		Assert.Equal(5, renderer.VisibleShelfSlots);
		Assert.Equal(new Hit(IslandHit.ShelfItem, count - 1), renderer.HitTest(bounds.Right - 32, bounds.Top + 88));
		Assert.Equal(scroll > 0 ? IslandHit.StripPrevious : IslandHit.ShelfItem,
			renderer.HitTest(bounds.Left + 32, bounds.Top + 88).Kind);
	}

	private static ShelfItem[] Folders(int count) => Enumerable.Range(0, count)
		.Select(i => new ShelfItem($"Folder {i}", $"Folder {i}", "", true)).ToArray();

	[Fact]
	public void CompactClipboardCannotDeleteAnEntryBehindTheLayoutButton()
	{
		var controller = Open(CardPanel.Clipboard);
		const float width = 456, zoom = 0.8f;
		// Most of the first row is scrolled above the clip. Its remove button would cover the layout switch.
		var content = new PanelContent
		{
			Clipboard = Enumerable.Range(0, 10).Select(i => new ClipboardEntry($"Entry {i}", "", Now.AddMinutes(-i))).ToArray(),
			ClipboardScroll = 0.8f
		};
		using var renderer = new IslandRenderer(_metrics) { ClipboardList = true, OpenScale = zoom, ReduceMotion = true };
		var bounds = renderer.GetIslandBounds(controller, width);
		var button = new SKPoint(bounds.Right - 28 * zoom, bounds.Top + 37 * zoom);
		renderer.Pointer = button;
		using var bitmap = Draw(renderer, controller, content, width, 180, "clipboard-toolbar.png");
		Assert.Equal(IslandHit.ClipboardLayout, renderer.HitTest(button.X, button.Y).Kind);
		Assert.Equal(new Hit(IslandHit.ClipboardItem, 3), renderer.HitTest(bounds.Right - 90 * zoom, bounds.Top + 80 * zoom));
	}

	[Fact]
	public void RecordingWithAllTabsKeepsAlbumAndSettingsButtonsDistinct()
	{
		var controller = Open(CardPanel.Media);
		controller.AgentsEnabled = controller.ChatEnabled = true;
		controller.SetTilesEnabled(true);
		var content = new PanelContent { Launcher = new([], true, true), Privacy = new(true, false, true) };
		using var renderer = new IslandRenderer(_metrics) { ReduceMotion = true };
		using var bitmap = Draw(renderer, controller, content, 456, 180, "media-recording.png");
		var bounds = renderer.GetIslandBounds(controller, 456);
		Assert.Equal(IslandHit.AlbumBackground, renderer.HitTest(bounds.Right - 26, bounds.Top + 19).Kind);
		var header = Enumerable.Range(0, 400).Select(x => renderer.HitTest(bounds.Left + x, bounds.Top + 13)).ToArray();
		Assert.Contains(new Hit(IslandHit.StopRecording), header);
		Assert.Contains(new Hit(IslandHit.Settings), header);
		Assert.Contains(new Hit(IslandHit.PrivacyDot), header);
		Assert.Equal(CardPanelController.TabOrder, header.Where(hit => hit.Kind == IslandHit.Tab)
			.Select(hit => (CardPanel)hit.Index).Distinct());
	}

	[Fact]
	public void ExpandingMediaDoesNotInterceptClicksOutsideTheVisibleSurface()
	{
		var controller = new CardPanelController(_metrics);
		controller.SetMediaSessionAvailable(true);
		controller.SnapToTargets();
		controller.SetOpenRequested(true);
		controller.AdvanceAnimations(0.1f);
		using var renderer = new IslandRenderer(_metrics) { OpenScale = 1.3f, ReduceMotion = true };
		using var bitmap = Draw(renderer, controller, CreateWidgetContent(), 576, 244, "opening-media.png");
		var bounds = renderer.GetIslandBounds(controller, 576);
		float y = _metrics.TopOffset + 126 * (1 + 0.3f * controller.Expansion);
		Assert.True(y > bounds.Bottom);
		Assert.Equal(0, bitmap.GetPixel((int)(bounds.MidX * Dpi), (int)(y * Dpi)).Alpha);
		Assert.Equal(Hit.None, renderer.HitTest(bounds.MidX, y));
	}

	[Fact]
	public void RightDockMediaArtworkDoesNotTriggerTransportDuringReveal()
	{
		var controller = new CardPanelController(_metrics);
		controller.SetSidePlacement(true);
		controller.SetMediaSessionAvailable(true);
		controller.SnapToTargets();
		controller.SetOpenRequested(true);
		controller.AdvanceAnimations(0.08f);
		using var renderer = new IslandRenderer(_metrics) { Side = IslandSide.Right, StageHeight = 260, SideCenterY = 130, ReduceMotion = true };
		using var bitmap = Draw(renderer, controller, CreateWidgetContent(), 470, 260, "opening-right.png");
		var bounds = renderer.GetIslandBounds(controller, 470);
		float x = bounds.Left + controller.ArtworkAnchor.X + controller.ArtworkSize - 5;
		float y = bounds.Top + controller.ArtworkAnchor.Y + controller.ArtworkSize - 5;
		Assert.Equal(IslandHit.MusicSource, renderer.HitTest(x, y).Kind);
	}

	[Fact]
	public void ClosingMediaStopsAcceptingPlaybackClicksWhileTheArtworkFades()
	{
		var controller = Open(CardPanel.Media);
		using var renderer = new IslandRenderer(_metrics) { ReduceMotion = true };
		using var bitmap = new SKBitmap(456, 180);
		using var canvas = new SKCanvas(bitmap);
		var content = CreateWidgetContent();
		var bounds = renderer.GetIslandBounds(controller, bitmap.Width);
		float playX = bounds.Right - 82, playY = bounds.Top + 70;
		renderer.DrawFrame(canvas, 1, bitmap.Width, controller, Playing, null, default, content, Now, 1);
		Assert.Equal(IslandHit.PlayPause, renderer.HitTest(playX, playY).Kind);
		controller.SetOpenRequested(false);
		controller.AdvanceAnimations(0.04f);
		Assert.True(controller.IsFadingOutPanel);
		canvas.Clear(SKColors.Transparent);
		renderer.DrawFrame(canvas, 1, bitmap.Width, controller, Playing, null, default, content, Now, 1.04);
		SavePreview(bitmap, "closing-media.png");
		Assert.Equal(IslandHit.Body, renderer.HitTest(playX, playY).Kind);
	}

	[Fact]
	public void DenseTilesLeaveSpaceBetweenTheLabelAndProgressBar()
	{
		using var renderer = new IslandRenderer(_metrics) { ReduceMotion = true };
		using var bitmap = new SKBitmap((int)_metrics.ExpandedWidth * 2, (int)_metrics.TilesHeight * 2);
		using var canvas = new SKCanvas(bitmap);
		canvas.Clear(SKColors.Black);
		canvas.Scale(2);
		var content = new PanelContent
		{
			Tiles = Enumerable.Range(1, TileBoard.MaximumTiles).Select(i => new Tile($"id{i}", $"Syncing {i}", "100%", "Ready",
				1f, TileState.Good, Now, Now.AddHours(1))).ToArray()
		};
		renderer.DrawTilesPanel(canvas, SKRect.Create(_metrics.ExpandedWidth, _metrics.TilesHeight), 1, content);
		SavePreview(bitmap, "tiles-dense.png");
		// The first card is 33 DIP tall. Sample the white label and the solid track outside the status dot.
		var rows = Enumerable.Range(28 * 2, 33 * 2);
		int labelBottom = rows.Last(y => Enumerable.Range(40 * 2, 55 * 2).Any(x => bitmap.GetPixel(x, y).Red > 150));
		int barTop = rows.First(y => bitmap.GetPixel(110 * 2, y).Green > 150);
		Assert.True(barTop - labelBottom > 4, $"Label ends at pixel {labelBottom}, bar starts at {barTop}.");
	}

	[Fact]
	public void OpeningKeepsTabTargetsAndAudioRowsInPlaceAcrossAllPanels()
	{
		var content = CreateWidgetContent() with
		{
			Shelf = Folders(6), PhoneTabAvailable = true,
			Clipboard = [new("Card A", "", Now), new("Card B", "", Now)],
			Web = new([new(new("sample", "Example", "https://example.org"), null, false)], "", false, false),
			Notices = [new(new(1, "Calendar", "", "Team meeting", "Room A", null), Now, null)],
			Controls = new(new(true, 65), new(0.75f, false), true, true, false, true, true, true, false, true,
				new(true, 73, true, true), "Balanced", "", NightLightStrength: 65),
			Launcher = new([], true, true), InputName = "Studio microphone", OutputName = "Headphones",
			Chat = new(true, false, ["Studio"]), Agents = AgentsPanelState.Empty,
			Tiles = Enumerable.Range(1, 8).Select(i => new Tile($"id{i}", $"Sync {i}", $"{i * 10}%", "Ready", i * 0.1f,
				TileState.Good, Now, Now.AddHours(1))).ToArray(), Privacy = new(true, false, true)
		};
		const int width = 456, height = 246;
		using var sheet = new SKBitmap(3 * width, height * CardPanelController.TabOrder.Length);
		using var canvas = new SKCanvas(sheet);
		canvas.Clear(new SKColor(62, 68, 74));
		var audioTargets = new List<IslandHit>();
		Hit? firstTabHit = null;
		for (int row = 0; row < CardPanelController.TabOrder.Length; row++)
		{
			CardPanel panel = CardPanelController.TabOrder[row];
			using var renderer = new IslandRenderer(_metrics) { ReduceMotion = true };
			var controller = new CardPanelController(_metrics) { AgentsEnabled = true, ChatEnabled = true };
			controller.SetTilesEnabled(true);
			controller.SetMediaSessionAvailable(true);
			controller.SnapToTargets();
			controller.SelectPanel(panel);
			controller.SetOpenRequested(true);
			for (int step = 0; step < 3; step++)
			{
				if (step == 2) controller.SnapToTargets();
				else controller.AdvanceAnimations(step == 0 ? 0.1f : 0.05f);
				canvas.Save();
				canvas.Translate(step * width, row * height);
				renderer.DrawFrame(canvas, 1, width, controller, Playing, null, default, content, Now, step);
				canvas.Restore();
				var tabHit = renderer.HitTest(width / 2, _metrics.TopOffset + 13);
				Assert.Equal(IslandHit.Tab, tabHit.Kind);
				firstTabHit ??= tabHit;
				Assert.Equal(firstTabHit.Value, tabHit);
				if (panel == CardPanel.Call)
				{
					audioTargets.Add(renderer.HitTest(width / 2 + 20, _metrics.TopOffset + 85).Kind);
					if (step > 0) audioTargets.Add(renderer.HitTest(width / 2 + 20, _metrics.TopOffset + 117).Kind);
				}
			}
			Assert.Equal(panel, controller.CurrentPanel);
			Assert.Equal(controller.GetPanelHeight(panel), controller.Height);
		}
		SavePreview(sheet, "panels.png");
		Assert.Equal([IslandHit.CallOutput, IslandHit.CallOutput, IslandHit.CallInput, IslandHit.CallOutput, IslandHit.CallInput], audioTargets);
	}
}
