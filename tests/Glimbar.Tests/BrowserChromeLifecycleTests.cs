using WebViewSession = Glimbar.Rendering.BrowserChromeController.WebViewSession;

namespace Glimbar.Tests;

public sealed class BrowserChromeLifecycleTests
{
	[Fact]
	public void FirstNavigation_DetachesTheSubscribedHandlerBeforeRestoringExactlyOnce()
	{
		var session = new WebViewSession("https://example.org/");
		EventHandler<EventArgs>? subscribed = null;
		var calls = new List<string>();
		session.PendingUrl = "https://example.org/last";
		session.StartFirstNavigation<EventArgs>(calls.Add,
			handler =>
			{
				subscribed = handler;
				calls.Add("subscribe");
			},
			handler =>
			{
				Assert.Same(subscribed, handler);
				subscribed = null;
				calls.Add("unsubscribe");
			},
			() =>
			{
				Assert.Null(subscribed);
				calls.Add("restore");
			});

		Assert.NotNull(subscribed);
		var queued = subscribed;
		queued(this, EventArgs.Empty);
		queued(this, EventArgs.Empty);
		session.Close();
		Assert.Equal(["https://example.org/last", "subscribe", "unsubscribe", "restore"], calls);
	}

	[Fact]
	public void ClosingDuringInitialNavigation_DoesNotSubscribeToTheClosedPage()
	{
		var session = new WebViewSession("about:blank");
		session.StartFirstNavigation<EventArgs>(_ => session.Close(),
			_ => Assert.Fail("Subscribed to a closed WebView."),
			_ => Assert.Fail("Detached without subscribing."),
			() => Assert.Fail("Restored without completing navigation."));
		Assert.True(session.IsClosed);
	}

	[Fact]
	public void ClosingBeforeNavigation_DetachesOnlyTheOldSessionAndRejectsItsQueuedEvent()
	{
		var old = new WebViewSession("https://example.org/first");
		var current = new WebViewSession("https://example.org/second");
		EventHandler<EventArgs>? completed = null;
		int oldCalls = 0, currentCalls = 0;
		old.StartFirstNavigation<EventArgs>(_ => { }, handler => completed += handler, handler => completed -= handler, () => oldCalls++);
		var queued = completed;
		current.StartFirstNavigation<EventArgs>(_ => { }, handler => completed += handler, handler => completed -= handler, () => currentCalls++);
		old.Close();
		old.Close();
		Assert.NotNull(queued);
		queued(this, EventArgs.Empty);
		Assert.NotNull(completed);
		Assert.Single(completed.GetInvocationList());
		completed(this, EventArgs.Empty);
		Assert.Equal(0, oldCalls);
		Assert.Equal(1, currentCalls);
		Assert.Null(completed);
	}

	[Fact]
	public void ClosingDuringUnsubscribe_SuppressesReentrantEventsAndRestore()
	{
		var session = new WebViewSession("about:blank");
		EventHandler<EventArgs>? completed = null;
		int detachCount = 0;
		session.StartFirstNavigation<EventArgs>(_ => { }, handler => completed = handler, handler =>
		{
			Assert.Equal(1, ++detachCount);
			handler(this, EventArgs.Empty);
			session.Close();
		}, () => Assert.Fail("A closed WebView restored its extensions."));
		Assert.NotNull(completed);
		completed(this, EventArgs.Empty);
		Assert.Equal(1, detachCount);
		Assert.True(session.IsClosed);
	}

	[Fact]
	public async Task ConcurrentChanges_CoalesceIntoOneMorePassUsingTheLatestSettings()
	{
		var session = new WebViewSession("about:blank");
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var passes = new List<int>();
		int revision = 1;
		Task Sync()
		{
			passes.Add(revision);
			return gate.Task;
		}

		var initial = session.RestoreExtensionsAsync(Sync);
		revision++;
		await session.RestoreExtensionsAsync(Sync);
		revision++;
		await session.RestoreExtensionsAsync(Sync);
		Assert.Equal([1], passes);
		gate.SetResult();
		await initial;
		Assert.Equal([1, 3], passes);
	}

	[Fact]
	public async Task ReplacingWebView_DoesNotBlockTheNewRestoreOrReplayTheOldRequest()
	{
		var old = new WebViewSession("about:blank");
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		int oldCalls = 0, newCalls = 0;
		Task OldPass()
		{
			oldCalls++;
			return gate.Task;
		}
		var inProgress = old.RestoreExtensionsAsync(OldPass);
		await old.RestoreExtensionsAsync(OldPass);
		old.Close();
		var current = new WebViewSession("about:blank");
		await current.RestoreExtensionsAsync(() =>
		{
			newCalls++;
			return Task.CompletedTask;
		});
		Assert.Equal(1, newCalls);
		gate.SetResult();
		await inProgress;
		await old.RestoreExtensionsAsync(OldPass);
		Assert.Equal(1, oldCalls);
	}
}
