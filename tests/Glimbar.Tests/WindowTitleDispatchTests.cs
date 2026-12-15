using System.Text;
using System.Windows.Interop;
using System.Windows.Threading;
using Glimbar.Core.Security;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Shell.Taskbar;

namespace Glimbar.Tests;

public sealed class WindowTitleDispatchTests
{
	[Fact]
	public void OnlyTheLivelyMessageWindowIsExcludedFromTrayRecovery()
	{
		const string lively = "HwndWrapper[Lively;thread;id]";
		Assert.True(TrayLookPolicy.IsLivelyMessageWindow(lively, "Lively WndProc"));
		Assert.False(TrayLookPolicy.IsLivelyMessageWindow(lively, "Lively Wallpaper"));
		Assert.False(TrayLookPolicy.IsLivelyMessageWindow("HwndWrapper[Glimbar;thread;id]", "Lively WndProc"));
	}

	[Theory]
	[InlineData("Glimbar 标题 🎵", false)]
	[InlineData("Minecraft 1.21", true)]
	public async Task ShellAndPlatformScansNeverSendTextMessagesToAnotherThread(string caption, bool minecraft)
	{
		var ready = new TaskCompletionSource<HwndSource>(TaskCreationOptions.RunContinuationsAsynchronously);
		int titleRequests = 0;
		var thread = new Thread(() =>
		{
			using var source = new HwndSource(new HwndSourceParameters(caption, 1, 1)
			{
				WindowStyle = 0, ExtendedWindowStyle = 0x40000 // WS_EX_APPWINDOW, hidden for the test
			});
			source.AddHook((nint hwnd, int message, nint wParam, nint lParam, ref bool handled) =>
			{
				if (message is 0x000D or 0x000E) // WM_GETTEXT, WM_GETTEXTLENGTH
					Interlocked.Increment(ref titleRequests);
				return 0;
			});
			ready.SetResult(source);
			Dispatcher.Run();
		}) { IsBackground = true };
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		var ownWindow = await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
		try
		{
			nint hwnd = ownWindow.Handle;
			var probe = new char[2];
			Assert.Equal(1, WindowTitleReader.Read(hwnd, probe));
			Assert.Equal(caption[0], probe[0]);
			var title = new StringBuilder(512);
			Assert.Equal(caption.Length, WindowTitleReader.Read(hwnd, title));
			Assert.Equal(caption, title.ToString());
			_ = TaskbarMessageWindow.HasLivelyWindow();
			Assert.Equal(0, Interlocked.Exchange(ref titleRequests, 0));
			Assert.Contains(hwnd, TaskbarMessageWindow.GetBroadcastRecipients());
			int broadcast = Interlocked.Exchange(ref titleRequests, 0);
			Assert.True(TaskbarMessageWindow.NotifyWindowIfTray(hwnd));
			int single = Interlocked.Exchange(ref titleRequests, 0);
			var facts = AltTabRingController.ReadWindowFacts(hwnd, new char[512]);
			Assert.Equal(caption, facts.Title);
			Assert.True(GameWindowPredicate.IsGameWindow(facts with { Visible = true, Cloaked = false }));
			int altTab = Interlocked.Exchange(ref titleRequests, 0);
			Assert.Equal(minecraft, GameProcessDetector.IsGameProcess(Environment.ProcessId, "javaw", hwnd));
			int game = Interlocked.Exchange(ref titleRequests, 0);
			Assert.EndsWith(caption, WindowBackdropCapture.GetWindowSignature([(hwnd, default)]));
			int wallpaper = Interlocked.Exchange(ref titleRequests, 0);
			Assert.Equal((0, 0, 0, 0, 0), (broadcast, single, altTab, game, wallpaper));
		}
		finally
		{
			ownWindow.Dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
			Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
		}
	}
}
