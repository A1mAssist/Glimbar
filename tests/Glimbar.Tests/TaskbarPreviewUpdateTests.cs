using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.Core.Security;
using Glimbar.Shell.Taskbar;
using Glimbar.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class TaskbarPreviewUpdateTests
{
	private static PreviewRequest Request() => new("mail", new NativeRect { Right = 1920, Bottom = 1080 },
		1f, PreviewSide.Above, 300, 950, 980, [new PreviewWindow(0, "Inbox", true, false)], null, null, false);

	[Fact]
	public void LayoutReuse_RequiresOpenPanelGeometryAndOrderedWindowState()
	{
		var request = Request() with { Windows = [new(1, "A", true, false), new(2, "B", false, true)] };
		bool Reuses(PreviewRequest next) => TaskbarPreviewController.CanReuseLayout(true, request, next);

		Assert.False(TaskbarPreviewController.CanReuseLayout(true, null, request));
		Assert.False(TaskbarPreviewController.CanReuseLayout(false, request, request));
		Assert.False(Reuses(request with { Key = "notes" }));
		Assert.False(Reuses(request with { Scale = 1.25f }));
		Assert.False(Reuses(request with { Side = PreviewSide.LeftOf }));
		Assert.False(Reuses(request with { Centre = 301 }));
		Assert.False(Reuses(request with { Near = 949 }));
		Assert.False(Reuses(request with { RightToLeft = true }));
		Assert.False(Reuses(request with { Screen = request.Screen with { Right = 1600 } }));
		Assert.False(Reuses(request with { Windows = [request.Windows[0]] }));
		Assert.False(Reuses(request with { Windows = [request.Windows[1], request.Windows[0]] }));
		Assert.False(Reuses(request with { Windows = [request.Windows[0], request.Windows[1] with { Minimized = false }] }));
		Assert.True(Reuses(request with { BarEdge = 981, Screen = request.Screen with { Bottom = 1200 } }));
		var vertical = request with { Side = PreviewSide.RightOf };
		Assert.False(TaskbarPreviewController.CanReuseLayout(true, vertical, vertical with
		{
			Screen = vertical.Screen with { Bottom = 1200 }
		}));
	}

	[Fact]
	public void ClosingAnEarlierCard_KeepsTheRemainingWindowThumbnailSession()
	{
		var sessions = new Dictionary<nint, DwmThumbnailSession>();
		var closed = TaskbarPreviewController.GetOrCreateThumbnailSession(sessions, (nint)101);
		var remaining = TaskbarPreviewController.GetOrCreateThumbnailSession(sessions, (nint)202);

		TaskbarPreviewController.ReconcileThumbnailSessions(sessions, [new PreviewWindow((nint)202, "Second", true, false)], 1);

		Assert.DoesNotContain((nint)101, sessions.Keys);
		Assert.Same(remaining, TaskbarPreviewController.GetOrCreateThumbnailSession(sessions, (nint)202));
		Assert.NotSame(closed, remaining);
		Assert.Single(sessions);
	}

	[Fact]
	public void DwmThumbnailProperties_AreOnlyInvalidatedByRenderedStateChanges()
	{
		var destination = new NativeRect { Left = 10, Top = 20, Right = 310, Bottom = 190 };
		var source = new NativeRect { Left = 1, Top = 2, Right = 101, Bottom = 82 };
		var state = new DwmThumbnailSession.ThumbnailUpdateState(destination, source, 255, false);

		Assert.False(DwmThumbnailSession.NeedsPropertyUpdate(state, state));
		Assert.True(DwmThumbnailSession.NeedsPropertyUpdate(state, state with { Opacity = 254 }));
		Assert.True(DwmThumbnailSession.NeedsPropertyUpdate(state, state with
			{ Destination = new NativeRect { Left = 11, Top = 20, Right = 311, Bottom = 190 } }));
		Assert.True(DwmThumbnailSession.NeedsPropertyUpdate(state, state with { SourceMinimized = true, Source = null }));
	}

	[Theory]
	[InlineData(false, false, true)]
	[InlineData(true, false, true)]
	[InlineData(true, true, false)]
	public void MinimizedWindowsUseDwmUntilACachedPictureExists(bool minimizedOffscreen, bool cachedPicture, bool useDwm) =>
		Assert.Equal(useDwm, TaskbarPreviewController.ShouldUseLiveThumbnail(minimizedOffscreen, cachedPicture));

	[Fact]
	public void ClosingOnePreviewWindowKeepsOtherWindowHandlesInTheRequest()
	{
		var request = Request() with { Windows = [new(11, "First", false, false), new(22, "Second", true, false)] };
		var filtered = TaskbarPreviewController.FilterClosingWindows(request, new HashSet<nint> { 11 });

		Assert.Equal(new nint[] { 22 }, filtered.Windows.Select(window => window.Handle));
		Assert.Single(filtered.Windows);
	}

	[Fact]
	public void ClosingEdgeCardKeepsNextCloseButtonReachableOnScaledSecondaryMonitor()
	{
		var request = Request() with { Scale = 1.5f, Screen = new NativeRect { Left = -1920, Top = -300, Right = 0, Bottom = 780 } };
		var panel = SKRectI.Create(-950, 400, 350, 260);
		var previous = SKRectI.Create(-500, 430, 36, 36);
		var next = SKRectI.Create(-650, 430, 36, 36);
		var aligned = TaskbarPreviewController.AlignAfterClose(request, panel, previous, next);
		Assert.Equal(previous.Left, next.Left + aligned.Left - panel.Left);
		Assert.Equal(panel.Top, aligned.Top);
		var edge = TaskbarPreviewController.AlignAfterClose(request, panel, SKRectI.Create(-18, 430, 36, 36), next);
		Assert.Equal(-12, edge.Right);
		var side = TaskbarPreviewController.AlignAfterClose(request with { Side = PreviewSide.LeftOf }, panel,
			SKRectI.Create(-500, -290, 36, 36), next);
		Assert.Equal(-288, side.Top);
		Assert.Equal(panel.Left, side.Left);
	}

	[Fact]
	public void ClosingCardsDoesNotRequestASynchronousSwapChainShrink()
	{
		Assert.False(TaskbarPreviewController.NeedsRendererResize(640, 360, 400, 240));
		Assert.True(TaskbarPreviewController.NeedsRendererResize(640, 360, 800, 240));
		Assert.True(TaskbarPreviewController.NeedsRendererResize(640, 360, 400, 480));
	}

	[Fact]
	public void PreviewRendererProducesVisiblePicturePixelsAndOptionalPngEvidence()
	{
		var sampleColor = new SKColor(30, 126, 222);
		var panel = GridLayout.LayoutWindowGrid([(640f, 360f)], 400f, 900f);
		using var pictureBitmap = new SKBitmap(80, 45);
		pictureBitmap.Erase(sampleColor);
		using var picture = SKImage.FromBitmap(pictureBitmap);
		using var target = new SKBitmap((int)MathF.Ceiling(panel.Width), (int)MathF.Ceiling(panel.Height + 6f));
		using var canvas = new SKCanvas(target);
		using var renderer = new TaskbarPreviewCardRenderer();
		renderer.DrawPreviewPanel(canvas, 1f, panel,
			[new PreviewContent("Chrome", null, null, false, picture)], default);

		var pictureBounds = panel.Cards[0].Picture;
		Assert.Equal(sampleColor, target.GetPixel((int)(pictureBounds.Left + pictureBounds.Width / 2f),
			(int)(pictureBounds.Top + pictureBounds.Height / 2f)));

		if (Environment.GetEnvironmentVariable("GLIMBAR_PREVIEW_ARTIFACT_PATH") is { Length: > 0 } artifactPath)
		{
			Directory.CreateDirectory(Path.GetDirectoryName(artifactPath)!);
			using var png = target.Encode(SKEncodedImageFormat.Png, 100);
			using var stream = File.Create(artifactPath);
			png.SaveTo(stream);
		}
	}

	[Fact]
	public void OffscreenWindows_KeepTheRemainingLiveThumbnailWhenOneWindowCloses() => RunOnSta(() =>
	{
		Window destination = CreateOffscreenWindow(Brushes.Transparent);
		Window first = CreateOffscreenWindow(Brushes.CornflowerBlue);
		Window second = CreateOffscreenWindow(Brushes.DarkOrange);
		var sessions = new Dictionary<nint, DwmThumbnailSession>();
		try
		{
			destination.Show();
			first.Show();
			second.Show();
			nint destinationHandle = new System.Windows.Interop.WindowInteropHelper(destination).Handle;
			nint firstHandle = new System.Windows.Interop.WindowInteropHelper(first).Handle;
			nint secondHandle = new System.Windows.Interop.WindowInteropHelper(second).Handle;
			var bounds = new NativeRect { Right = 300, Bottom = 180 };
			var firstSession = TaskbarPreviewController.GetOrCreateThumbnailSession(sessions, firstHandle);
			var secondSession = TaskbarPreviewController.GetOrCreateThumbnailSession(sessions, secondHandle);

			Assert.True(firstSession.TryUpdateThumbnail(destinationHandle, firstHandle, bounds, 255, false, 1));
			Assert.True(secondSession.TryUpdateThumbnail(destinationHandle, secondHandle, bounds, 255, false, 1));
			Assert.True(firstSession.IsRegistered());
			Assert.True(secondSession.IsRegistered());

			first.Close();
			TaskbarPreviewController.ReconcileThumbnailSessions(sessions,
				[new PreviewWindow(secondHandle, "Remaining", true, false)], 1);

			Assert.False(firstSession.IsRegistered());
			Assert.Same(secondSession, TaskbarPreviewController.GetOrCreateThumbnailSession(sessions, secondHandle));
			Assert.True(secondSession.IsRegistered());
			Assert.True(secondSession.TryUpdateThumbnail(destinationHandle, secondHandle, bounds, 255, false, 1.016));
		}
		finally
		{
			foreach (var session in sessions.Values)
				session.Dispose();
			if (first.IsVisible) first.Close();
			if (second.IsVisible) second.Close();
			if (destination.IsVisible) destination.Close();
		}
	});

	[Theory]
	[InlineData("same", false)]
	[InlineData("title", true)]
	[InlineData("active", true)]
	[InlineData("icon", true)]
	[InlineData("largeIcon", true)]
	[InlineData("retiredPicture", true)]
	public void ExistingLayout_OnlyReplacesChangedCards(string change, bool redraw)
	{
		using var bitmap = new SKBitmap(2, 2);
		using var image = SKImage.FromBitmap(bitmap);
		using var preview = new TaskbarPreviewController();
		var request = Request();
		var updated = change switch
		{
			"title" => request with { Windows = [request.Windows[0] with { Title = "Sent" }] },
			"active" => request with { Windows = [request.Windows[0] with { Active = false }] },
			"icon" => request with { Icon = image },
			"largeIcon" => request with { LargeIcon = image },
			_ => request with { }
		};
		PreviewContent[] original = [new("Inbox", null, null, true, change == "retiredPicture" ? image : null)];
		var panel = GridLayout.LayoutWindowGrid([(800, 600)], 300, 1920);
		Field("_isOpen").SetValue(preview, true);
		Field("_request").SetValue(preview, request);
		Field("_panelLayout").SetValue(preview, panel);
		Field("_contents").SetValue(preview, original);
		Assert.True(TaskbarPreviewController.CanReuseLayout(true, request, updated));

		preview.ShowPreview(updated);

		Assert.Equal(redraw, preview.NeedsRedraw);
		Assert.Same(updated, Field("_request").GetValue(preview));
		Assert.Same(panel, Field("_panelLayout").GetValue(preview));
		var cards = Assert.IsAssignableFrom<IReadOnlyList<PreviewContent>>(Field("_contents").GetValue(preview));
		Assert.Equal(!redraw, ReferenceEquals(original, cards));
		Assert.Equal(new PreviewContent(updated.Windows[0].Title, updated.Icon, updated.LargeIcon, updated.Windows[0].Active), Assert.Single(cards));
	}

	[Fact]
	public void CachedFallbackArrivingOnALiveWindowRefreshesOnlyThePicture()
	{
		using var preview = new TaskbarPreviewController();
		var request = Request();
		var cache = new TaskbarThumbnailCache(action => action());
		preview.ThumbnailCache = cache;
		using var pixels = new SKBitmap(2, 2);
		using var picture = SKImage.FromBitmap(pixels);
		var images = (Dictionary<nint, SKImage>)typeof(TaskbarThumbnailCache)
			.GetField("_imagesByWindow", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(cache)!;
		images.Add(request.Windows[0].Handle, picture);
		var panel = GridLayout.LayoutWindowGrid([(800, 600)], 300, 1920);
		Field("_isOpen").SetValue(preview, true);
		Field("_request").SetValue(preview, request);
		Field("_panelLayout").SetValue(preview, panel);
		Field("_contents").SetValue(preview, new PreviewContent[] { new("Inbox", null, null, true) });
		preview.ShowPreview(request);
		Assert.True(preview.NeedsRedraw);
		Assert.Same(panel, Field("_panelLayout").GetValue(preview));
		Assert.True(Assert.Single((bool[])Field("_liveThumbnailEnabled").GetValue(preview)!));
		var cards = (IReadOnlyList<PreviewContent>)Field("_contents").GetValue(preview)!;
		Assert.Same(picture, Assert.Single(cards).Picture);
	}

	[Fact]
	public void CancelledCloseDoesNotReopenADismissedPanel()
	{
		using var preview = new TaskbarPreviewController();
		Field("_request").SetValue(preview, Request());
		Field("_isOpen").SetValue(preview, true);
		preview.ClosePreviewWindow(0);
		preview.ResolvePreviewWindowClose(0);
		Assert.False(preview.IsOpenOrOnScreen());
	}

	[Fact]
	public void Hide_KeepsTheRequestThroughFadeAndReleasesItWhenHidden()
	{
		using var preview = new TaskbarPreviewController();
		var request = Request();
		Field("_request").SetValue(preview, request);
		Field("_isOpen").SetValue(preview, true);
		Field("_isOnScreen").SetValue(preview, true);
		Field("_fadeProgress").SetValue(preview, 0.6f);
		Field("_pressedHit").SetValue(preview, new PreviewHit(0, true));
		preview.AdvanceFade(0, 42);

		preview.HidePreview();
		Assert.True(preview.IsFading());
		Assert.True(preview.IsOpenOrOnScreen());
		Assert.Null(Field("_pressedHit").GetValue(preview));
		Assert.Same(request, Field("_request").GetValue(preview));
		preview.HidePreview(immediate: true);
		Assert.False(preview.IsOpenOrOnScreen());
		Assert.Equal(0f, Field("_fadeProgress").GetValue(preview));
		Assert.Equal(42d, Field("_lastHiddenAtSeconds").GetValue(preview));
		Assert.Null(Field("_request").GetValue(preview));
	}

	private static FieldInfo Field(string name) => typeof(TaskbarPreviewController)
		.GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!;

	private static Window CreateOffscreenWindow(Brush background) => new()
	{
		Width = 300,
		Height = 180,
		Left = SystemParameters.VirtualScreenLeft - 10000,
		Top = SystemParameters.VirtualScreenTop - 10000,
		WindowStyle = WindowStyle.None,
		ResizeMode = ResizeMode.NoResize,
		ShowInTaskbar = false,
		ShowActivated = false,
		Content = new Border { Background = background }
	};

	private static void RunOnSta(Action action)
	{
		Exception? error = null;
		var finished = new ManualResetEventSlim();
		var thread = new Thread(() =>
		{
			var dispatcher = Dispatcher.CurrentDispatcher;
			dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() =>
			{
				try { action(); }
				catch (Exception exception) { error = exception; }
				finally
				{
					finished.Set();
					dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
				}
			}));
			Dispatcher.Run();
		}) { IsBackground = true };
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		if (!finished.Wait(TimeSpan.FromSeconds(15)))
			throw new TimeoutException("The off-screen DWM preview test did not finish.");
		thread.Join();
		finished.Dispose();
		if (error is not null)
			ExceptionDispatchInfo.Capture(error).Throw();
	}
}
