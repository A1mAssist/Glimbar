using Glimbar.Core.Security;
using Glimbar.Shell.Taskbar;
using Xunit;

namespace Glimbar.Tests;

public sealed class TaskbarPreviewPeekGeometryTests
{
	private static readonly PreviewPanel Panel =
		GridLayout.LayoutWindowGrid(new[] { (1600f, 900f) }, 0f, 800f, hasMediaToolbar: true);
	private static readonly PreviewWindow[] Windows = { new(0x123, "Window", true, false) };

	[Fact]
	public void PeekFollowsThePictureAsTheSlideAnimationMovesIt()
	{
		PreviewRect picture = Assert.Single(Panel.Cards).Picture;
		int nearTop = (int)MathF.Floor(picture.Top) + 3;
		int nearBottom = (int)MathF.Floor(picture.Bottom) + 3;

		Assert.Equal(0x123, TaskbarPreviewController.HitTestPointer(Panel, Windows, 1f, 1f,
			(int)MidX(picture), nearTop).Peek);
		Assert.Equal(0, TaskbarPreviewController.HitTestPointer(Panel, Windows, 1f, 0f,
			(int)MidX(picture), nearTop).Peek);
		Assert.Equal(0x123, TaskbarPreviewController.HitTestPointer(Panel, Windows, 1f, 0f,
			(int)MidX(picture), nearBottom).Peek);
		Assert.Equal(0, TaskbarPreviewController.HitTestPointer(Panel, Windows, 1f, 1f,
			(int)MidX(picture), nearBottom).Peek);
	}

	[Theory]
	[InlineData(1.0f)]
	[InlineData(1.25f)]
	[InlineData(1.5f)]
	[InlineData(2.0f)]
	public void PeekUsesScaledClientPixelsAndRejectsNonPictureAreas(float scale)
	{
		PreviewCard card = Assert.Single(Panel.Cards);
		Assert.Equal(0x123, TaskbarPreviewController.HitTestPointer(Panel, Windows, scale, 1f,
			(int)MathF.Round(MidX(card.Picture) * scale), (int)MathF.Round(MidY(card.Picture) * scale)).Peek);
		Assert.Equal(0, TaskbarPreviewController.HitTestPointer(Panel, Windows, scale, 1f,
			(int)MathF.Round(MidX(card.Title) * scale), (int)MathF.Round(MidY(card.Title) * scale)).Peek);
		foreach (var (area, action) in new[] { (card.Close, PreviewAction.Close), (card.Previous, PreviewAction.Previous),
			(card.PlayPause, PreviewAction.PlayPause), (card.Next, PreviewAction.Next) })
		{
			var (hit, peek) = TaskbarPreviewController.HitTestPointer(Panel, Windows, scale, 1f,
				(int)MathF.Round(MidX(area) * scale), (int)MathF.Round(MidY(area) * scale));
			Assert.Equal(action, hit?.Action);
			Assert.Equal(0, peek);
		}
		var border = TaskbarPreviewController.HitTestPointer(Panel, Windows, scale, 1f,
			(int)(MidX(card.Card) * scale), (int)((card.Card.Bottom - 1f) * scale));
		Assert.Equal(PreviewAction.Card, border.Hit?.Action);
		Assert.Equal(0, border.Peek);
	}

	private static float MidX(PreviewRect rect) => rect.Left + rect.Width / 2f;

	private static float MidY(PreviewRect rect) => rect.Top + rect.Height / 2f;

	[Fact]
	public void ClientHitAreaAlsoFollowsTheSlideOffset()
	{
		Assert.False(TaskbarPreviewController.IsInsidePanel(Panel, 1f, 0f, 10, 3));
		Assert.True(TaskbarPreviewController.IsInsidePanel(Panel, 1f, 0f, 10, 6));
		Assert.True(TaskbarPreviewController.IsInsidePanel(Panel, 1f, 0f, 10, (int)Panel.Height + 5));
		Assert.True(TaskbarPreviewController.IsInsidePanel(Panel, 1f, 1f, 10, 3));
		Assert.True(TaskbarPreviewController.IsInsidePanel(Panel, 1f, 1f, 10, 6));
		Assert.False(TaskbarPreviewController.IsInsidePanel(Panel, 1f, 1f, 10, (int)Panel.Height + 5));
	}
}
