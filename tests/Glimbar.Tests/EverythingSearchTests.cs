using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Glimbar.App;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class EverythingSearchTests
{
	private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;

	private sealed class FakeProvider : IEverythingFileSearchProvider
	{
		public readonly List<string> Queries = [];
		public int LastMaxResults;
		public CancellationToken LastToken;
		public ManualResetEventSlim? Entered;
		public ManualResetEventSlim? Release;
		public Func<string, int, IReadOnlyList<EverythingFileResult>> Result = (_, _) => [];

		public IReadOnlyList<EverythingFileResult> Search(string query, int maxResults, CancellationToken cancellationToken)
		{
			Queries.Add(query);
			LastMaxResults = maxResults;
			LastToken = cancellationToken;
			Entered?.Set();
			if (Release != null)
				WaitHandle.WaitAny([Release.WaitHandle, cancellationToken.WaitHandle], 5000);
			return Result(query, maxResults);
		}
	}

	private static Task OnUi(Func<Task> test) => UiDispatcher.Dispatcher.InvokeAsync(async () =>
	{
		string language = GlimbarLocalization.CurrentLanguage.Code;
		var sink = AppLogger.Sink;
		try
		{
			AppLogger.Sink = _ => { };
			GlimbarLocalization.SetLanguage("en");
			await test();
		}
		finally
		{
			GlimbarLocalization.SetLanguage(language);
			AppLogger.Sink = sink;
		}
	}).Task.Unwrap();

	private static async Task WaitFor(Func<bool> ready, string reason)
	{
		long timeout = Environment.TickCount64 + 4000;
		while (!ready() && Environment.TickCount64 < timeout)
			await Task.Delay(15);
		Assert.True(ready(), reason);
	}

	private static T Field<T>(object target, string name) =>
		(T)target.GetType().GetField(name, PrivateInstance)!.GetValue(target)!;

	private static void SetField(object target, string name, object value) =>
		target.GetType().GetField(name, PrivateInstance)!.SetValue(target, value);

	private static object? Call(object target, string name, params object?[] args) =>
		target.GetType().GetMethod(name, PrivateInstance)!.Invoke(target, args);

	[Fact]
	public Task EverythingResultsJoinSearchWithoutDroppingOriginalGroups() => OnUi(async () =>
	{
		var provider = new FakeProvider
		{
			Result = (_, _) =>
			[
				new(@"C:\Docs\Report.txt", "Report.txt"),
				new(@"C:\Files\Report.pdf", "Report.pdf"),
				new(@"C:\Files\Report-2.pdf", "Report-2.pdf"),
				new(@"C:\Files\Report-3.pdf", "Report-3.pdf"),
				new(@"C:\Files\Report-4.pdf", "Report-4.pdf"),
				new(@"C:\Files\Report-5.pdf", "Report-5.pdf")
			]
		};
		var settings = new AppSettings { EverythingSearch = true };
		var launcher = new IslandWindowHost.AppLauncherPanel("offscreen", settings, provider);
		try
		{
			SetField(launcher, "_apps", new List<InstalledApp> { new("Report Tool", @"C:\Apps\report.exe") });
			SetField(launcher, "_recentFiles", (IReadOnlyList<RecentFile>)
			[
				new RecentFile(@"C:\Docs\Report.txt", "Report.txt", new DateTime(2026, 12, 15))
			]);
			var search = Field<System.Windows.Controls.TextBox>(launcher, "_searchBox");
			search.Text = "report";
			await WaitFor(() => Field<List<IslandWindowHost.AppLauncherPanel.AppLauncherRow>>(launcher, "_rows")
				.Any(row => row.Item?.Path == @"C:\Files\Report.pdf"), "Everything results did not reach the launcher.");

			Assert.Equal(["report"], provider.Queries);
			Assert.Equal(12, provider.LastMaxResults);
			var rows = Field<List<IslandWindowHost.AppLauncherPanel.AppLauncherRow>>(launcher, "_rows");
			var items = rows.Where(row => row.Item != null).Select(row => row.Item!).ToList();
			Assert.Contains(items, item => item.Kind == "App" && item.Name == "Report Tool");
			Assert.Contains(items, item => item.Kind == "Web");
			Assert.Contains(items, item => item.Kind == "File Explorer");
			Assert.Contains(items, item => item.Kind.StartsWith("File") && item.Name == "Report.txt" && item.Path == @"C:\Docs\Report.txt");
			Assert.Equal(1, items.Count(item => item.Path == @"C:\Docs\Report.txt"));
			var everythingItems = items.Where(item => item.Path is not null && item.Path.StartsWith(@"C:\Files\", StringComparison.Ordinal)).ToList();
			Assert.Equal(["Report.pdf", "Report-2.pdf", "Report-3.pdf", "Report-4.pdf"], everythingItems.Select(item => item.Name).ToArray());
			Assert.Equal("App", rows[Field<int>(launcher, "_rowIndex")].Item!.Kind);

			string? launched = null, revealPath = null, revealName = null;
			SetField(launcher, "_startActions", new StartActions(
				target => launched = target, _ => { }, (_, _) => { }, _ => { }, _ => { },
				(path, name) => { revealPath = path; revealName = name; }, _ => { }));
			var file = everythingItems[0];
			file.Open();
			Assert.Equal(@"C:\Files\Report.pdf", launched);
			file.Acts.Single(act => act.Label == "Open file location").Act();
			Assert.Equal(@"C:\Files\Report.pdf", revealPath);
			Assert.Equal("Report.pdf", revealName);
		}
		finally
		{
			launcher.Close();
		}
	});

	[Fact]
	public Task LateEverythingResultsKeepTheCurrentSelection() => OnUi(async () =>
	{
		var provider = new FakeProvider
		{
			Entered = new ManualResetEventSlim(),
			Release = new ManualResetEventSlim(),
			Result = (_, _) => [new(@"C:\Files\alpha-notes.txt", "alpha-notes.txt")]
		};
		var launcher = new IslandWindowHost.AppLauncherPanel("offscreen", new AppSettings { EverythingSearch = true }, provider);
		try
		{
			SetField(launcher, "_apps", new List<InstalledApp> { new("Alpha Studio", @"C:\Apps\alpha.exe") });
			var search = Field<System.Windows.Controls.TextBox>(launcher, "_searchBox");
			search.Text = "alpha";
			await WaitFor(() => provider.Entered!.IsSet, "Everything search did not start.");
			var rows = Field<List<IslandWindowHost.AppLauncherPanel.AppLauncherRow>>(launcher, "_rows");
			Assert.Equal(0, Field<int>(launcher, "_rowIndex"));
			var source = Assert.IsAssignableFrom<HwndSource>(PresentationSource.FromVisual(search));
			var down = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Down)
			{
				RoutedEvent = Keyboard.PreviewKeyDownEvent
			};
			search.RaiseEvent(down);
			Assert.True(down.Handled);
			int webIndex = Field<int>(launcher, "_rowIndex");
			Assert.Equal("Web", rows[webIndex].Item!.Kind);
			var selected = rows[webIndex].Item!;

			provider.Release!.Set();
			await WaitFor(() => Field<List<IslandWindowHost.AppLauncherPanel.AppLauncherRow>>(launcher, "_rows")
				.Any(row => row.Item?.Path == @"C:\Files\alpha-notes.txt"), "Everything result did not arrive.");

			rows = Field<List<IslandWindowHost.AppLauncherPanel.AppLauncherRow>>(launcher, "_rows");
			int index = Field<int>(launcher, "_rowIndex");
			Assert.InRange(index, 0, rows.Count - 1);
			var stillSelected = rows[index].Item!;
			Assert.Equal(selected.Kind, stillSelected.Kind);
			Assert.Equal(selected.Name, stillSelected.Name);
			Assert.Equal(selected.Path, stillSelected.Path);
		}
		finally
		{
			provider.Release?.Set();
			launcher.Close();
		}
	});

	[Fact]
	public Task LateEverythingBestMatchBecomesDefaultUntilTheUserNavigates() => OnUi(async () =>
	{
		var provider = new FakeProvider
		{
			Entered = new ManualResetEventSlim(),
			Release = new ManualResetEventSlim(),
			Result = (_, _) => [new(@"C:\Files\gamma-report.txt", "gamma-report.txt")]
		};
		var launcher = new IslandWindowHost.AppLauncherPanel("offscreen", new AppSettings { EverythingSearch = true }, provider);
		try
		{
			Field<System.Windows.Controls.TextBox>(launcher, "_searchBox").Text = "gamma";
			await WaitFor(() => provider.Entered!.IsSet, "Everything search did not start.");
			var rows = Field<List<IslandWindowHost.AppLauncherPanel.AppLauncherRow>>(launcher, "_rows");
			Assert.Equal("Web", rows[Field<int>(launcher, "_rowIndex")].Item!.Kind);

			provider.Release!.Set();
			await WaitFor(() => Field<List<IslandWindowHost.AppLauncherPanel.AppLauncherRow>>(launcher, "_rows")
				.Any(row => row.Item?.Path == @"C:\Files\gamma-report.txt"), "Everything result did not arrive.");

			rows = Field<List<IslandWindowHost.AppLauncherPanel.AppLauncherRow>>(launcher, "_rows");
			int index = Field<int>(launcher, "_rowIndex");
			Assert.Equal("File", rows[index].Item!.Kind);
			Assert.Equal(@"C:\Files\gamma-report.txt", rows[index].Item!.Path);
		}
		finally
		{
			provider.Release?.Set();
			launcher.Close();
		}
	});

	[Fact]
	public Task DisabledEverythingSwitchKeepsLocalSearchWithoutCallingProvider() => OnUi(async () =>
	{
		var provider = new FakeProvider { Result = (_, _) => [new(@"C:\Files\report-everything.pdf", "report-everything.pdf")] };
		var launcher = new IslandWindowHost.AppLauncherPanel("offscreen", new AppSettings { EverythingSearch = false }, provider);
		try
		{
			SetField(launcher, "_apps", new List<InstalledApp> { new("Report Tool", @"C:\Apps\report.exe") });
			SetField(launcher, "_recentFiles", (IReadOnlyList<RecentFile>)
			[
				new RecentFile(@"C:\Docs\Report.txt", "Report.txt", new DateTime(2026, 12, 15))
			]);
			Field<System.Windows.Controls.TextBox>(launcher, "_searchBox").Text = "report";
			await Task.Delay(180);
			var items = Field<List<IslandWindowHost.AppLauncherPanel.AppLauncherRow>>(launcher, "_rows")
				.Where(row => row.Item != null).Select(row => row.Item!).ToList();
			Assert.Empty(provider.Queries);
			Assert.Contains(items, item => item.Kind == "App" && item.Name == "Report Tool");
			Assert.Contains(items, item => item.Kind.StartsWith("File") && item.Name == "Report.txt" && item.Path == @"C:\Docs\Report.txt");
			Assert.Contains(items, item => item.Kind == "Web");
			Assert.Contains(items, item => item.Kind == "File Explorer");
			Assert.DoesNotContain(items, item => item.Path == @"C:\Files\report-everything.pdf");
		}
		finally
		{
			launcher.Close();
		}
	});

	[Fact]
	public Task ClearingTheQueryCancelsInFlightEverythingSearch() => OnUi(async () =>
	{
		var provider = new FakeProvider
		{
			Entered = new ManualResetEventSlim(),
			Release = new ManualResetEventSlim(),
			Result = (_, _) => [new(@"C:\Files\alpha-stale.txt", "alpha-stale.txt")]
		};
		var launcher = new IslandWindowHost.AppLauncherPanel("offscreen", new AppSettings { EverythingSearch = true }, provider);
		try
		{
			var search = Field<System.Windows.Controls.TextBox>(launcher, "_searchBox");
			search.Text = "alpha";
			await WaitFor(() => provider.Entered!.IsSet, "Everything search did not start.");
			search.Text = "";
			await WaitFor(() => provider.LastToken.IsCancellationRequested, "Clearing the query did not cancel Everything.");
			provider.Release!.Set();
			await Task.Delay(60);
			Assert.Empty(Field<IReadOnlyList<EverythingFileResult>>(launcher, "_everythingFiles"));
			Assert.DoesNotContain(Field<List<IslandWindowHost.AppLauncherPanel.AppLauncherRow>>(launcher, "_rows"),
				row => row.Item?.Path == @"C:\Files\alpha-stale.txt");
		}
		finally
		{
			provider.Release?.Set();
			launcher.Close();
		}
	});

	[Fact]
	public async Task EverythingProviderUsesTheRunningClientOrFallsBackQuietly()
	{
		var provider = EverythingFileSearchProvider.Instance;
		Assert.Empty(provider.Search("", 5, CancellationToken.None));
		Assert.Empty(provider.Search("Everything", 0, CancellationToken.None));
		using var canceled = new CancellationTokenSource();
		canceled.Cancel();
		Assert.Empty(provider.Search("Everything", 5, canceled.Token));

		bool running = Process.GetProcessesByName("Everything").Length > 0;
		var results = await Task.Run(() => provider.Search("Everything", 5, CancellationToken.None));
		if (!running)
		{
			Assert.Empty(results);
			return;
		}
		Assert.NotEmpty(results);
		Assert.All(results, result =>
		{
			Assert.True(Path.IsPathFullyQualified(result.Path));
			Assert.False(string.IsNullOrWhiteSpace(result.Name));
		});
		var concurrent = await Task.WhenAll(Enumerable.Range(0, 4)
			.Select(_ => Task.Run(() => provider.Search("Everything", 3, CancellationToken.None))));
		Assert.All(concurrent, list => Assert.InRange(list.Count, 1, 3));
	}
}
