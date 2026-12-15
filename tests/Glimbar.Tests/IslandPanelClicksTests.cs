using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Glimbar.App;
using Glimbar.Core.Integrations;
using Glimbar.Core.Security;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class IslandPanelClicksTests
{
	// Exercise the same callback used by the window and desktop widgets without starting OS services.
	private readonly IslandController _controller = (IslandController)RuntimeHelpers.GetUninitializedObject(typeof(IslandController));
	private readonly IslandWindow _window = (IslandWindow)RuntimeHelpers.GetUninitializedObject(typeof(IslandWindow));
	private readonly Action<IslandWindow, Hit, float, float> _click;
	private readonly RedrawRequest _redraw = new();
	private readonly ConcurrentQueue<Func<AppSettings, AppSettings>> _updates = new();

	public IslandPanelClicksTests()
	{
		_click = typeof(IslandController).GetMethod("HandleIslandClick", BindingFlags.Instance | BindingFlags.NonPublic)!
			.CreateDelegate<Action<IslandWindow, Hit, float, float>>(_controller);
		Set("_redraw", _redraw);
		Set("_pendingSettingsUpdates", _updates);
		_redraw.Consume();
	}

	private static FieldInfo Field(string name) => typeof(IslandController).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
	private void Set(string name, object value) => Field(name).SetValue(_controller, value);
	private T Get<T>(string name) => (T)Field(name).GetValue(_controller)!;
	private void Click(IslandHit kind, int index = 0) => _click(_window, new Hit(kind, index), 0, 0);

	[Theory]
	[InlineData(IslandHit.None)]
	[InlineData(IslandHit.Body)]
	[InlineData(IslandHit.TodoScroll)]
	[InlineData((IslandHit)int.MaxValue)]
	public void UnhandledClicksStillRequestRedraw(IslandHit kind)
	{
		Click(kind);
		Assert.True(_redraw.Consume());
	}

	[Fact]
	public void TodoClickFollowsTheDisplayedItemThroughAQueuedReorder()
	{
		var done = new TodoItem("a", "Archived", true);
		var open = new TodoItem("b", "Call back");
		var original = new AppSettings { Todos = [done, open] };
		Set("_settings", original);
		Set("_islandWindows", new List<IslandWindow>());
		Click(IslandHit.TodoToggle, -1);
		Click(IslandHit.TodoToggle, 2);
		Assert.Empty(_updates);
		Click(IslandHit.TodoToggle, 0);
		var update = Assert.Single(_updates);
		var added = new TodoItem("c", "New task");
		var reordered = original with { Todos = [added, done, open] };
		Assert.Equal([added, done, open with { Done = true }], update(reordered).Todos);
		Assert.False(open.Done);
		var removed = original with { Todos = [done] };
		Assert.Same(removed.Todos, update(removed).Todos);
	}

	[Fact]
	public void ShelfRemovalTracksTheDisplayedItemAndIgnoresASecondStaleClick()
	{
		using var shelf = new ShelfService();
		shelf.AddPaths([typeof(IslandController).Assembly.Location, typeof(FocusTimer).Assembly.Location]);
		var displayed = shelf.Items.Reverse().ToArray();
		Set("_shelfService", shelf);
		Set("_shelfItems", displayed);

		Click(IslandHit.ShelfRemove, 0);
		Assert.Same(displayed[1], Assert.Single(shelf.Items));
		Assert.True(_redraw.Consume());
		Click(IslandHit.ShelfRemove, 0);
		Assert.Same(displayed[1], Assert.Single(shelf.Items));
		Assert.True(_redraw.Consume());
	}

	[Fact]
	public void LayoutClicksResetScrollImmediatelyAndToggleTheQueuedSettingsInOrder()
	{
		Set("_clipboardScroll", 9f);
		Click(IslandHit.ClipboardLayout);
		Assert.Equal(0f, Get<float>("_clipboardScroll"));
		Click(IslandHit.ClipboardLayout);
		var original = new AppSettings { ClipboardList = true };
		var updates = _updates.ToArray();
		Assert.Equal(2, updates.Length);
		var first = updates[0](original);
		var second = updates[1](first);
		Assert.True(original.ClipboardList);
		Assert.False(first.ClipboardList);
		Assert.True(second.ClipboardList);
	}

	[Fact]
	public void UnpinUsesClickedAddressOrBuiltInKeyAndPreservesLaterChanges()
	{
		var site = new WebSite("video", "Video", "https://example.org/video");
		var pin = new WebPin(site.Name, site.Url);
		var other = new WebPin("Other", "https://example.org/other");
		Set("_webTiles", new[] { new WebTile(site, null, true), new WebTile(site, null, false) });
		Click(IslandHit.WebUnpin, 0);
		Click(IslandHit.WebUnpin, 1);
		site.Url = other.Url;
		site.Key = "other";

		var original = new AppSettings { WebPins = [pin, other, pin], HiddenWebSites = ["video", "other", "video"] };
		var updates = _updates.ToArray();
		Assert.Equal(2, updates.Length);
		var unpinned = updates[0](original);
		Assert.Equal([other], unpinned.WebPins);
		Assert.Equal(original.HiddenWebSites, unpinned.HiddenWebSites);
		var hidden = updates[1](unpinned);
		Assert.Equal(["other", "video"], hidden.HiddenWebSites);
		Assert.Equal([other], hidden.WebPins);
		Assert.Equal([pin, other, pin], original.WebPins);
		Assert.Equal(["video", "other", "video"], original.HiddenWebSites);
	}

	[Theory]
	[InlineData(-1)]
	[InlineData(0)]
	[InlineData(1)]
	public void MissingAndNonRemovableWebTilesSkipSettingsButStillRedraw(int index)
	{
		Set("_webTiles", new[] { new WebTile(BrowserChromeController.AddSite, null, false) });
		Click(IslandHit.WebUnpin, index);
		Assert.Empty(_updates);
		Assert.True(_redraw.Consume());
	}

	[Fact]
	public void NoticeClearResetsSelectionBeforePublishingTheEmptyQueue()
	{
		var queue = new NoticeQueue();
		queue.Enqueue(new NotificationItem(1, "Mail", "", "Inbox", "Message", null));
		Set("_noticeQueue", queue);
		Set("_selectedNotice", Assert.Single(queue.Snapshot));
		bool cleared = false;
		queue.Changed += () => cleared = Get<NoticeEntry?>("_selectedNotice") is null && queue.Snapshot.Count == 0;
		Click(IslandHit.NoticeClear);
		Assert.True(cleared);
	}

	[Fact]
	public void ReleasingTheDraggedScrollbarDoesNotPageAgain()
	{
		Set("_noticePressState", (_window.PressOrigin, 12f));
		Set("_noticeScrollOffset", 72f);
		_click(_window, new Hit(IslandHit.NoticeScrollbar), 20, 150);
		Assert.Equal(72f, Get<float>("_noticeScrollOffset"));
		Assert.Null(Get<(SKPoint, float)?>("_noticePressState"));
		Assert.True(_redraw.Consume());
	}

	[Theory]
	[InlineData(IslandHit.TimerShorter, 55)]
	[InlineData(IslandHit.TimerLonger, 75)]
	public void TimerRoundsOnlyWhileIdleAndQueuesTheClickedDuration(IslandHit kind, int minutes)
	{
		var timer = new FocusTimer { FocusSeconds = 3600 };
		string key = WidgetTiles.Timer.ToString();
		var rendered = new Dictionary<string, double> { [key] = 1, ["Timer@2"] = 1, ["Todo"] = 1 };
		var pending = new ConcurrentQueue<string>();
		Set("_settings", new AppSettings { DesktopWidgets = [new(key, 0, 0), new("Timer@2", 1, 1), new("Todo", 2, 2)] });
		Set("_desktopWidgetInvalidationQueue", pending);
		Set("_focusTimer", timer);
		Set("_widgetLastRenderedAt", rendered);
		Set("_islandWindows", new List<IslandWindow>());

		timer.Start(0);
		Click(kind);
		timer.Pause(1);
		Click(kind);
		Assert.Equal(3600, timer.FocusSeconds);
		Assert.Empty(_updates);
		Assert.Empty(pending);
		Assert.True(rendered.ContainsKey(key));
		Assert.True(_redraw.Consume());

		Click(IslandHit.TimerReset);
		Assert.False(timer.IsActive());
		Assert.Equal([key, "Timer@2"], pending.ToArray());
		Assert.Equal(3, rendered.Count);
		_controller.DrainWidgetInvalidations();
		Assert.Equal("Todo", Assert.Single(rendered).Key);
		rendered[key] = 2;
		Click(kind);
		Assert.Equal(minutes * 60, timer.FocusSeconds);
		Assert.Equal([key, "Timer@2"], pending.ToArray());
		_controller.DrainWidgetInvalidations();
		Assert.Equal("Todo", Assert.Single(rendered).Key);
		timer.FocusSeconds = 60;
		var original = new AppSettings { FocusMinutes = 10 };
		Assert.Equal(minutes, Assert.Single(_updates)(original).FocusMinutes);
		Assert.Equal(10, original.FocusMinutes);
	}
}
