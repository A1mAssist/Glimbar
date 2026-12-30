using Glimbar.App.Features.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Shell.Taskbar;
using ManagedShell.WindowsTasks;
using SkiaSharp;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class TrayIconLiveUpdateTests
{
	private const uint IconFlag = 0x2u;
	private const uint TipFlag = 0x4u;

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void ShellImageOwnsThePremultipliedIconAfterCopy(bool premultiplied)
	{
		var format = premultiplied ? PixelFormats.Pbgra32 : PixelFormats.Bgra32;
		byte[] bytes = [0, 0, premultiplied ? (byte)128 : (byte)255, 128, 250, 3, 1, 255];
		var source = BitmapSource.Create(1, 2, 96, 96, format, null, bytes, 4);
		source.Freeze();
		using var image = TaskbarShellHost.CopyShellBitmap(source);
		Assert.NotNull(image);
		using var pixels = image.PeekPixels();
		Assert.Equal(new SKColor(255, 0, 0, 128), pixels.GetPixelColor(0, 0));
		Assert.Equal(new SKColor(1, 3, 250), pixels.GetPixelColor(0, 1));
	}

	[Fact]
	public async Task StandaloneMenuUsesOnlyTheSuppliedWindowAndNeverInstallsATaskband()
	{
		using var owner = new MessageWindow("Standalone menu test", (_, _, _) => { });
		nint handle = owner.Start();
		Assert.NotEqual(0, handle);
		var services = new TaskbarShellServices();
		var dispatcher = services.Dispatcher;
		ApplicationWindow[] CurrentWindows() => dispatcher.Invoke(
			() => services.Tasks!.GroupedWindows.SourceCollection.Cast<ApplicationWindow>().ToArray(),
			DispatcherPriority.Background);
		try
		{
			using (var menu = new TaskbarShellHost(16, services, nativeTaskbar: true))
			{
				Assert.Empty(CurrentWindows());
				Assert.Null(services.TaskbandRelay);
				Assert.Empty(menu.ShellState.Tray);
				Assert.False(menu.ShellState.AllIconsLoading);
				var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
				var cleared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
				menu.ShellStateChanged += () =>
				{
					if (menu.ShellState.Windows.Count > 0) shown.TrySetResult();
					else if (shown.Task.IsCompleted) cleared.TrySetResult();
				};
				// Treat a hidden test owner as a visible app in the collection view so
				// this test does not have to open or focus a real application.
				dispatcher.Invoke(() =>
				{
					services.Tasks!.GroupedWindows.Filter = _ => true;
					services.SetMenuForeground(handle);
				});
				await shown.Task.WaitAsync(TimeSpan.FromSeconds(3));
				var window = Assert.Single(menu.ShellState.Windows);
				Assert.Equal(handle, window.Handle);
				Assert.True(window.IsActive);

				// The actual frame-loop input must reject windows owned by Glimbar.
				menu.SetForegroundWindow(handle, showTray: false);
				await cleared.Task.WaitAsync(TimeSpan.FromSeconds(3));
				Assert.Empty(CurrentWindows());
				dispatcher.Invoke(() => services.SetMenuForeground(handle));
			}
			Assert.Empty(CurrentWindows());
		}
		finally
		{
			dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
		}
	}

	[Theory]
	[InlineData(0u, IconFlag, true)]
	[InlineData(1u, IconFlag | TipFlag, true)]
	[InlineData(1u, TipFlag, false)]
	[InlineData(1u, 0u, false)]
	[InlineData(2u, IconFlag, false)]
	[InlineData(3u, IconFlag, false)]
	[InlineData(4u, IconFlag, false)]
	public void OnlyIconBearingAddOrModifyPromotesRestoredItem(uint message, uint flags, bool expected)
	{
		Assert.Equal(expected, TaskbarShellHost.IsLiveTrayIconUpdate(message, flags));
	}

	[Fact]
	public void IdentityDependsOnTheCurrentWindowUidGuidAndExecutable()
	{
		const string path = @"C:\Apps\Mail.EXE";
		Guid guid = Guid.NewGuid();
		var entry = new TaskbarShellHost.TrayEntry(0xABC, 7, Guid.Empty, path);
		Assert.True(entry.Matches(0xABC, 7, Guid.Empty, path));
		Assert.False(entry.Matches(0xABD, 7, Guid.Empty, path));
		Assert.False(entry.Matches(0xABC, 8, Guid.Empty, path));
		Assert.False(entry.Matches(0xABC, 7, guid, path));
		Assert.False(entry.Matches(0xABC, 7, Guid.Empty, @"D:\Apps\Mail.EXE"));
		Assert.Equal("abc:7", entry.Id);
		Assert.Equal("file:mail.exe|7", entry.Key);
		Assert.True(entry.Visible(new HashSet<string> { entry.Key }));
		Assert.False(entry.Visible(new HashSet<string> { "file:mail.exe|8" }));
		var byGuid = new TaskbarShellHost.TrayEntry(0xABC, 7, guid, path);
		Assert.Equal(guid.ToString(), byGuid.Id);
		Assert.Equal("id:" + guid, byGuid.Key);
		Assert.True(byGuid.Visible(new HashSet<string> { "program:mail.exe" }));
		Assert.True(byGuid.Visible(new HashSet<string> { "*" }));
	}

	[Fact]
	public void TrayChangesDoNotMutateAlreadyPublishedSnapshots()
	{
		var entry = new TaskbarShellHost.TrayEntry(1, 2, Guid.Empty, "mail.exe");
		var first = entry.State("Mail", null, true, 10);
		Assert.Same(first, entry.State("Mail", null, true, 10));
		using var image = SKImage.Create(new SKImageInfo(16, 16));
		var pictured = entry.State("Mail", image, true, 10);
		Assert.NotSame(first, pictured);
		var renamed = entry.State("Mail (1)", image, true, 10);
		Assert.NotSame(pictured, renamed);
		var hidden = entry.State("Mail (1)", image, false, 10);
		Assert.NotSame(renamed, hidden);
		Assert.NotSame(hidden, entry.State("Mail (1)", image, false, 11));
		Assert.Null(first.Icon);
		Assert.Equal("Mail", pictured.Title);
		Assert.True(renamed.Shown);
		Assert.Equal(10, hidden.ProcessId);
		TrayIconState[] items = [hidden, new("music", "Music", null, true)];
		var visibility = new Dictionary<string, bool> { [entry.Key] = false };
		Assert.Same(items, TaskbarLayoutCoordinator.ArrangeTrayIcons(items, true, [], visibility));
		var arranged = TaskbarLayoutCoordinator.ArrangeTrayIcons(items, true, [], new Dictionary<string, bool>());
		Assert.True(arranged[0].Shown);
		Assert.False(hidden.Shown);
		Assert.Same(items[1], arranged[1]);
	}

	[Fact]
	public void RepeatedHistoryRejectionsAreSummarizedWithoutLosingChangesOrReappearances()
	{
		var log = new HiddenTrayIconResolver.RejectionLog();
		var record = new TrayRecord("mail.exe", Guid.Empty, 7, "Mail", [1]);
		var rejected = new TrayRecoveryRejection(record, "mail.exe", TrayRecoverySkipReason.NotRunning);
		List<string> lines = [];
		void Scan(params TrayRecoveryRejection[] current)
		{
			lines.Clear();
			using var scan = new HiddenTrayIconResolver.RejectionLog.Scan(log, lines.Add, () => false);
			foreach (var rejection in current) scan.Reject(rejection);
		}
		Scan(rejected);
		Assert.Contains("UID=7", Assert.Single(lines));
		using (var obsolete = new HiddenTrayIconResolver.RejectionLog.Scan(log, lines.Add, () => true)) { }
		Scan(rejected, rejected);
		Assert.Contains("2 repeated", Assert.Single(lines));
		Scan(rejected with { Record = record with { Picture = null } });
		Assert.Contains("snapshot=no", Assert.Single(lines));
		Scan(rejected with { Reason = TrayRecoverySkipReason.AlreadyLive });
		Assert.Contains("live tray icon", Assert.Single(lines));
		Scan();
		Scan(rejected with { Reason = TrayRecoverySkipReason.AlreadyLive });
		Assert.Contains("live tray icon", Assert.Single(lines));
	}
}
