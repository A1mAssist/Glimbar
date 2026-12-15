using Glimbar.Core.Security;
using Glimbar.Shell.Taskbar;
using Glimbar.Taskbar;
using Glimbar.Widgets;
using SkiaSharp;
using ActionKind = Glimbar.Widgets.PhoneDrawerWidget.ClickAction;
using Part = Glimbar.Widgets.PhoneDrawerWidget.PhoneDrawerPart;

namespace Glimbar.Tests;

public sealed class ShellWidgetBoundaryTests
{
	private static PreviewRequest Request(PreviewSide side) => new("mail", default, 1.1f, side, 300,
		side == PreviewSide.RightOf ? 980 : 950, side == PreviewSide.RightOf ? 950 : 980, [], null, null, false);

	[Fact]
	public void PreviewPaddingRoundsUpAndKeepsRightAndBottomExclusive()
	{
		var request = Request(PreviewSide.Above);
		var panel = new SKRectI(-120, -100, -20, -10);
		bool Hits(int x, int y) => TaskbarPreviewController.IsOverPanelOrAnchor(request, panel, request.Scale, x, y);

		Assert.True(Hits(-125, -105));
		Assert.True(Hits(-16, -6));
		Assert.False(Hits(-126, -100));
		Assert.False(Hits(-120, -106));
		Assert.False(Hits(-15, -10));
		Assert.False(Hits(-20, -5));
	}

	[Fact]
	public void PreviewAnchorBridgesTheBarAndPanelOnEachSide()
	{
		foreach (PreviewSide side in new[] { PreviewSide.Above, PreviewSide.LeftOf, PreviewSide.RightOf })
		{
			var request = Request(side);
			bool Hits(int along, int across) => TaskbarPreviewController.IsOverPanelOrAnchor(request, default, request.Scale,
				side == PreviewSide.Above ? along : across, side == PreviewSide.Above ? across : along);

			// At 110% scaling the 48-pixel margin expands to 53 pixels.
			Assert.True(Hits(247, 950));
			Assert.True(Hits(352, 979));
			Assert.False(Hits(246, 950));
			Assert.False(Hits(353, 950));
			Assert.False(Hits(300, 949));
			Assert.False(Hits(300, 980));
		}
	}

	[Fact]
	public void PreviewCardsUsePictureThenLargeIconAndRestoreCanvasDuringFade()
	{
		var layout = GridLayout.LayoutWindowGrid([(160f, 90f), (160f, 90f)], 300f, 600f);
		using var source = new SKBitmap(32, 32);
		source.Erase(SKColors.Blue);
		using var picture = SKImage.FromBitmap(source);
		source.Erase(SKColors.Lime);
		using var icon = SKImage.FromBitmap(source);
		PreviewContent[] cards = [new("First", null, icon, false, picture), new("Second", null, icon, false)];
		using var renderer = new TaskbarPreviewCardRenderer();
		using var target = new SKBitmap((int)layout.Width, (int)layout.Height + 6);
		using var canvas = new SKCanvas(target);
		int initialSaves = canvas.SaveCount;
		var pointer = new PreviewPointer(new PreviewHit(1, true), false);
		SKColor Centre(PreviewRect rect) => target.GetPixel((int)(rect.Left + rect.Width / 2), (int)(rect.Top + rect.Height / 2));

		renderer.DrawPreviewPanel(canvas, 1, layout, cards, pointer);
		Assert.Equal(SKColors.Blue, Centre(layout.Cards[0].Picture));
		Assert.Equal(SKColors.Lime, Centre(layout.Cards[1].PictureRoom));
		Assert.Equal(initialSaves, canvas.SaveCount);
		renderer.DrawPreviewPanel(canvas, 1, layout, cards, pointer, 0.5f);
		Assert.InRange(Centre(layout.Cards[0].Picture).Alpha, (byte)126, (byte)128);
		Assert.Equal(initialSaves, canvas.SaveCount);
		renderer.DrawPreviewPanel(canvas, 1, layout, cards, pointer, 0);
		Assert.Equal((byte)0, Centre(layout.Cards[0].Picture).Alpha);
	}

	[Fact]
	public void PhoneDrawerRequiresConfirmationAndKeepsSettingsActionsDistinct()
	{
		Assert.Equal(ActionKind.AskToClose, PhoneDrawerWidget.ResolveClick(Part.Close, false));
		Assert.Equal(ActionKind.AskToClose, PhoneDrawerWidget.ResolveClick(Part.Done, false));
		Assert.Equal(ActionKind.None, PhoneDrawerWidget.ResolveClick(Part.Done, true));
		Assert.Equal(ActionKind.KeepOpen, PhoneDrawerWidget.ResolveClick(Part.KeepOpen, true));
		Assert.Equal(ActionKind.Disconnect, PhoneDrawerWidget.ResolveClick(Part.Close, true));
		Assert.Equal(ActionKind.Disconnect, PhoneDrawerWidget.ResolveClick(Part.ConfirmClose, true));
		Assert.Equal(ActionKind.OpenNetworkSettings, PhoneDrawerWidget.ResolveClick(Part.Network, false));
		Assert.Equal(ActionKind.ToggleClipboard, PhoneDrawerWidget.ResolveClick(Part.Clipboard, false));
		Assert.Equal(ActionKind.None, PhoneDrawerWidget.ResolveClick(Part.None, false));
	}

	[Theory]
	[InlineData(1919, 1079, true, 1920, 1080)]
	[InlineData(1920, 1079, true, 1920, 1080)]
	[InlineData(1919, 1080, true, 1920, 1080)]
	[InlineData(1920, 1080, true, 1920, 1080)]
	[InlineData(1919, 1079, false, 1919, 1079)]
	public void WallpaperOnlyRoundsOddDimensionsForNv12(int width, int height, bool nv12, int expectedWidth, int expectedHeight)
	{
		Assert.Equal((expectedWidth, expectedHeight), LiveWallpaperPlayer.AlignOutputSize((width, height), nv12));
	}
}
