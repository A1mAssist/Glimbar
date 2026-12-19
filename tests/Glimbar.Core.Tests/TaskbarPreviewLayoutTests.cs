using Glimbar.Core.Security;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class TaskbarPreviewLayoutTests
{
	[Fact]
	public void PeekOnlyTriggersOverThePicturePreview()
	{
		PreviewPanel panel = GridLayout.LayoutWindowGrid([(1600f, 900f)], 0f, 800f, hasMediaToolbar: true);
		PreviewCard card = Assert.Single(panel.Cards);
		PreviewRect picture = card.Picture;

		Assert.True(IsOverPicture(panel, MidX(picture), MidY(picture)));
		Assert.False(IsOverPicture(panel, MidX(card.Title), MidY(card.Title)));
		Assert.False(IsOverPicture(panel, MidX(card.PlayPause), MidY(card.PlayPause)));
		Assert.False(IsOverPicture(panel, MidX(card.Card), card.Card.Bottom - 1f));
		Assert.False(IsOverPicture(panel, card.Card.Left - 1f, MidY(picture)));
	}

	private static bool IsOverPicture(PreviewPanel panel, float x, float y) =>
		GridLayout.IsOverPicture(panel, GridLayout.HitTest(panel, x, y), x, y);

	private static float MidX(PreviewRect rect) => rect.Left + rect.Width / 2f;

	private static float MidY(PreviewRect rect) => rect.Top + rect.Height / 2f;
}
