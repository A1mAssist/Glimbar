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

		Assert.Equal(0x123, TaskbarPreviewController.PickPeekHandle(Panel, Windows, 1f, 1f,
			(int)MidX(picture), nearTop));
		Assert.Equal(0, TaskbarPreviewController.PickPeekHandle(Panel, Windows, 1f, 0f,
			(int)MidX(picture), nearTop));
		Assert.Equal(0x123, TaskbarPreviewController.PickPeekHandle(Panel, Windows, 1f, 0f,
			(int)MidX(picture), nearBottom));
		Assert.Equal(0, TaskbarPreviewController.PickPeekHandle(Panel, Windows, 1f, 1f,
			(int)MidX(picture), nearBottom));
	}

	[Fact]
	public void PeekUsesScaledClientPixelsAndRejectsNonPictureAreas()
	{
		PreviewCard card = Assert.Single(Panel.Cards);
		float scale = 1.5f;
		Assert.Equal(0x123, TaskbarPreviewController.PickPeekHandle(Panel, Windows, scale, 1f,
			(int)MathF.Round(MidX(card.Picture) * scale), (int)MathF.Round(MidY(card.Picture) * scale)));
		Assert.Equal(0, TaskbarPreviewController.PickPeekHandle(Panel, Windows, scale, 1f,
			(int)MathF.Round(MidX(card.Title) * scale), (int)MathF.Round(MidY(card.Title) * scale)));
		Assert.Equal(0, TaskbarPreviewController.PickPeekHandle(Panel, Windows, scale, 1f,
			(int)MathF.Round(MidX(card.PlayPause) * scale), (int)MathF.Round(MidY(card.PlayPause) * scale)));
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
