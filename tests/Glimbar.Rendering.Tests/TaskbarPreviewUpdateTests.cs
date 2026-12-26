using Glimbar.App.Features.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using Glimbar.Taskbar;
using Glimbar.Windowing;
using Xunit;

namespace Glimbar.Tests;

public sealed class TaskbarPreviewUpdateTests
{
	private static PreviewRequest Request(IReadOnlyList<PreviewWindow> windows) => new("mail",
		new NativeRect { Right = 1920, Bottom = 1080 }, 1f, PreviewSide.Above, 800, 1000, 1010,
		windows, null, null, false);

	[Fact]
	public void StaticHoverReusesMeasurementsAndSnapshotsUntilAnEventDragOrSilentResize()
	{
		var app = new TaskbarApp("mail", "Mail", null,
			[new TaskWindow(1, "mail", "", true, false, false), new TaskWindow(2, "mail", "Draft", false, false, false)], true);
		int reads = 0, width = 960;
		bool minimized = false;
		var list = new PreviewWindowList((handle, title, active) =>
		{
			reads++;
			return new PreviewWindow(handle, title, active, handle == 2 && minimized, width, 720);
		});
		var initial = list.Update(app, 0, false);
		Assert.Equal("Mail", initial[0].Title);
		for (int frame = 1; frame <= 20; frame++)
			Assert.Same(initial, list.Update(app, frame * 0.01, false));
		Assert.Equal(2, reads);
		Assert.Same(initial, list.Update(app, 0.3, false));
		Assert.Equal(4, reads);

		minimized = true;
		list.Invalidate();
		var changed = list.Update(app, 0.31, false);
		Assert.True(changed[1].Minimized);
		Assert.False(initial[1].Minimized);
		Assert.False(TaskbarPreviewController.CanReuseLayout(true, Request(initial), Request(changed)));
		width = 900;
		Assert.Equal(900, list.Update(app, 0.32, true)[0].WorkAreaWidth);
		width = 880;
		Assert.Equal(880, list.Update(app, 0.33, false)[0].WorkAreaWidth);
		width = 850;
		Assert.Equal(850, list.Update(app, 0.65, false)[0].WorkAreaWidth);
	}

	[Fact]
	public void CardChangesStayLiveAndCancelledCloseRestoresTheUnfilteredSnapshot()
	{
		var app = new TaskbarApp("mail", "Mail", null,
			[new TaskWindow(1, "mail", "Inbox", true, false, false), new TaskWindow(2, "mail", "Draft", false, false, false)], true);
		var list = new PreviewWindowList((handle, title, active) => new PreviewWindow(handle, title, active, false, 900, 600));
		var original = Request(list.Update(app, 0, false));
		app.Windows[0].Title = "Unread";
		app.Windows[0].IsActive = false;
		var changed = Request(list.Update(app, 0.01, false));
		Assert.Equal("Unread", changed.Windows[0].Title);
		Assert.False(changed.Windows[0].Active);
		Assert.True(TaskbarPreviewController.CanReuseLayout(true, original, changed));
		Assert.False(TaskbarPreviewController.HasSameCardDetails(original, changed));
		Assert.False(TaskbarPreviewController.CanReuseLayout(true, changed, changed with { Centre = 810 }));
		Assert.False(TaskbarPreviewController.CanReuseLayout(true, changed, changed with { Near = 990 }));

		var closing = new HashSet<nint> { 1 };
		var remaining = TaskbarPreviewController.FilterClosingWindows(changed, closing);
		Assert.Equal(2, Assert.Single(remaining.Windows).Handle);
		closing.Clear();
		var restored = TaskbarPreviewController.FilterClosingWindows(changed, closing);
		Assert.Same(changed.Windows, restored.Windows);
		Assert.False(TaskbarPreviewController.CanReuseLayout(true, remaining, restored));
		Assert.False(TaskbarPreviewController.CanReuseLayout(false, restored, restored));
	}

	[Fact]
	public void MediaIdentityCanBeReusedWithoutFreezingControlsOrToolbarVisibility()
	{
		using var bar = new TaskbarOverlayController();
		var target = new PreviewTarget("monitor|player", bar, "player.exe");
		var media = MediaSnapshot.Empty with { HasSession = true, AppId = "Player", CanSkipNext = true };
		var plain = Request([new PreviewWindow(1, "Player", true, false, 900, 600)]);
		var paused = plain with { MediaControls = target.GetMediaControls(media) };
		Assert.False(TaskbarPreviewController.CanReuseLayout(true, plain, paused));
		var playing = plain with { MediaControls = target.GetMediaControls(media with { IsPlaying = true, CanSkipNext = false }) };
		Assert.Equal(new PreviewMediaControls(true, false, false), playing.MediaControls);
		Assert.True(TaskbarPreviewController.CanReuseLayout(true, paused, playing));
		Assert.False(TaskbarPreviewController.HasSameCardDetails(paused, playing));
		Assert.Null(target.GetMediaControls(media with { AppId = "other" }));
		Assert.Null(target.GetMediaControls(MediaSnapshot.Empty));
	}
}
