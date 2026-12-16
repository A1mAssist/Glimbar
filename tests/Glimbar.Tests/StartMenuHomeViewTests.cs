using System.Reflection;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class StartMenuHomeViewTests
{
	private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;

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

	private static T Field<T>(object target, string name) =>
		(T)target.GetType().GetField(name, PrivateInstance)!.GetValue(target)!;

	private static void SetField(object target, string name, object value) =>
		target.GetType().GetField(name, PrivateInstance)!.SetValue(target, value);

	private static object? Call(object target, string name, params object?[] args) =>
		target.GetType().GetMethod(name, PrivateInstance)!.Invoke(target, args);

	private static KeyEventArgs KeyPress(Visual source, Key key) =>
		new(Keyboard.PrimaryDevice, PresentationSource.FromVisual(source)!, Environment.TickCount, key)
		{
			RoutedEvent = Keyboard.PreviewKeyDownEvent
		};

	private static IEnumerable<DependencyObject> LogicalDescendants(DependencyObject root)
	{
		foreach (object child in LogicalTreeHelper.GetChildren(root))
		{
			if (child is not DependencyObject descendant)
				continue;
			yield return descendant;
			foreach (var nested in LogicalDescendants(descendant))
				yield return nested;
		}
	}

	private static async Task WaitFor(Func<bool> ready, string reason)
	{
		long timeout = Environment.TickCount64 + 4000;
		while (!ready() && Environment.TickCount64 < timeout)
			await Task.Delay(15);
		Assert.True(ready(), reason);
	}

	private static IslandWindowHost.AppLauncherPanel CreateLauncher(
		IReadOnlyList<InstalledApp> pinned, IReadOnlyList<InstalledApp> apps)
	{
		var launcher = new IslandWindowHost.AppLauncherPanel("offscreen", new AppSettings());
		SetField(launcher, "_windowsStartPinnedApps", pinned);
		SetField(launcher, "_apps", apps.ToList());
		Call(launcher, "BuildHomeView", new object?[] { null });
		return launcher;
	}

	[Fact]
	public Task HomeListsPinnedAppsThenEveryAppWithoutAnAllAppsButton() => OnUi(async () =>
	{
		var pinned = new List<InstalledApp>
		{
			new("Zulu Tile", @"C:\Pinned\Zulu.lnk"),
			new("Alpha Tile", @"C:\Pinned\Alpha.lnk")
		};
		var apps = new List<InstalledApp>
		{
			new("Bravo", @"C:\Apps\bravo.exe"),
			new("Alpha", @"C:\Apps\alpha.exe"),
			new("Zulu App", @"C:\Apps\zulu.exe")
		};
		var launcher = CreateLauncher(pinned, apps);
		try
		{
			await Task.Yield();
			Assert.Equal("Home", Field<IslandWindowHost.AppLauncherPanel.AppLauncherView>(launcher, "_view").ToString());
			var rows = Field<List<IslandWindowHost.AppLauncherPanel.AppLauncherRow>>(launcher, "_rows");
			Assert.Equal(
				["Zulu Tile", "Alpha Tile", "Alpha", "Bravo", "Zulu App"],
				rows.Select(row => row.Row.ToolTip as string ?? "").ToArray());

			var contentHost = Field<ContentControl>(launcher, "_contentHost");
			var buttonLabels = LogicalDescendants(contentHost)
				.OfType<Button>()
				.Select(button => button.Content switch
				{
					string text => text,
					TextBlock textBlock => textBlock.Text,
					_ => null
				})
				.Where(label => label is not null)
				.ToArray();
			Assert.DoesNotContain("All apps", buttonLabels);
		}
		finally
		{
			launcher.Close();
		}
	});

	[Fact]
	public Task PinnedTilesHaveTheirIconsBeforeTheFirstFrame() => OnUi(async () =>
	{
		string folder = Path.Combine(Path.GetTempPath(), "Glimbar-pinned-icon-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(folder);
		string exe = Path.Combine(folder, "PinnedIcon.exe");
		File.Copy(Path.Combine(Environment.SystemDirectory, "notepad.exe"), exe);
		var launcher = CreateLauncher([new InstalledApp("Pinned App", exe)], []);
		try
		{
			var rows = Field<List<IslandWindowHost.AppLauncherPanel.AppLauncherRow>>(launcher, "_rows");
			var image = LogicalDescendants(rows[0].Row).OfType<Image>().Single();
			Assert.NotNull(image.Source);
			Assert.False(Field<bool>(launcher, "_appIconLoadQueued"));
			await Task.CompletedTask;
		}
		finally
		{
			launcher.Close();
			Directory.Delete(folder, true);
		}
	});

	[Fact]
	public Task HomeShowsWindowsStartFoldersAndOpensTheirApps() => OnUi(async () =>
	{
		var pinned = new List<InstalledApp>();
		var apps = new List<InstalledApp>
		{
			new("Word", @"shell:AppsFolder\Word"),
			new("Vivado 2019.2", @"shell:AppsFolder\Vivado")
		};
		var shortcuts = new List<StartFolderShortcut>
		{
			new("Vivado 2019.2", @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Xilinx Design Tools\Vivado.lnk",
				@"C:\Xilinx\vvgl.exe", false, "Xilinx Design Tools", "Xilinx Design Tools")
		};
		var launcher = CreateLauncher(pinned, apps);
		SetField(launcher, "_folderShortcuts", shortcuts);
		try
		{
			Call(launcher, "BuildHomeView", new object?[] { null });
			var rows = Field<List<IslandWindowHost.AppLauncherPanel.AppLauncherRow>>(launcher, "_rows");
			string[] labels = rows.Select(row => (string)row.Row.ToolTip).ToArray();
			Assert.Contains("Xilinx Design Tools", labels);
			Assert.Contains("Word", labels);
			Assert.DoesNotContain("Vivado 2019.2", labels);
			var folderRow = rows.Single(row => (string)row.Row.ToolTip == "Xilinx Design Tools");
			Assert.True(LogicalDescendants(folderRow.Row)
				.OfType<StackPanel>()
				.Any(panel => panel.Orientation == Orientation.Horizontal &&
					panel.Children.OfType<TextBlock>().Any(textBlock => textBlock.Text == "Xilinx Design Tools")),
				"Expected the folder row to show its name next to the folder glyph.");

			rows.Single(row => (string)row.Row.ToolTip == "Xilinx Design Tools").Open();
			Assert.Equal("Home", Field<IslandWindowHost.AppLauncherPanel.AppLauncherView>(launcher, "_view").ToString());
			rows = Field<List<IslandWindowHost.AppLauncherPanel.AppLauncherRow>>(launcher, "_rows");
			int reopenedIndex = rows.FindIndex(row => (string)row.Row.ToolTip == "Xilinx Design Tools");
			Assert.True(reopenedIndex >= 0);
			Assert.Equal(["Vivado 2019.2"], rows.Skip(reopenedIndex + 1).Take(1).Select(row => (string)row.Row.ToolTip).ToArray());
			var contentHost = Field<ContentControl>(launcher, "_contentHost");
			StackPanel folderList = LogicalDescendants(contentHost)
				.OfType<StackPanel>()
				.First(list => list.Children.OfType<Border>()
					.Any(child => child.ToolTip is "Xilinx Design Tools"));
			int listIndex = folderList.Children.IndexOf(folderRow.Row);
			Assert.True(listIndex >= 0);
			Assert.Equal(
				["Vivado 2019.2"],
			folderList.Children.Cast<object>().Skip(listIndex + 1).Take(1)
					.OfType<Border>()
				.Select(border => border.ToolTip as string ?? "")
					.ToArray());
			Assert.True(folderRow.Row.Parent == folderList, "Folder row should stay in the real app list.");
			await Task.CompletedTask;
		}
		finally
		{
			launcher.Close();
		}
	});

	[Fact]
	public Task HomeKeyboardNavigationMovesBetweenPinnedTilesAndTheAppList() => OnUi(async () =>
	{
		var pinned = new List<InstalledApp>
		{
			new("Zulu Tile", @"C:\Pinned\Zulu.lnk"),
			new("Alpha Tile", @"C:\Pinned\Alpha.lnk")
		};
		var apps = new List<InstalledApp>
		{
			new("Bravo", @"C:\Apps\bravo.exe"),
			new("Alpha", @"C:\Apps\alpha.exe"),
			new("Zulu App", @"C:\Apps\zulu.exe")
		};
		var launcher = CreateLauncher(pinned, apps);
		try
		{
			var search = Field<TextBox>(launcher, "_searchBox");
			var rows = Field<List<IslandWindowHost.AppLauncherPanel.AppLauncherRow>>(launcher, "_rows");
			int Index() => Field<int>(launcher, "_rowIndex");
			string Selected() => (string)rows[Index()].Row.ToolTip;

			search.RaiseEvent(KeyPress(search, Key.Down));
			Assert.Equal("Zulu Tile", Selected());
			search.RaiseEvent(KeyPress(search, Key.Right));
			Assert.Equal("Alpha Tile", Selected());
			search.RaiseEvent(KeyPress(search, Key.Down));
			Assert.Equal("Alpha", Selected());

			var rightInsideAppList = KeyPress(search, Key.Right);
			search.RaiseEvent(rightInsideAppList);
			Assert.False(rightInsideAppList.Handled);
			Assert.Equal("Alpha", Selected());

			search.RaiseEvent(KeyPress(search, Key.Down));
			Assert.Equal("Bravo", Selected());
			search.RaiseEvent(KeyPress(search, Key.Up));
			search.RaiseEvent(KeyPress(search, Key.Up));
			Assert.Equal("Alpha Tile", Selected());
			await Task.CompletedTask;
		}
		finally
		{
			launcher.Close();
		}
	});

	[Fact]
	public Task LetterJumpRebuildsTheMergedHomeAndScrollsToThatGroup() => OnUi(async () =>
	{
		var pinned = new List<InstalledApp> { new("Pinned Tile", @"C:\Pinned\tile.lnk") };
		var apps = Enumerable.Range(0, 28)
			.Select(index => new InstalledApp(((char)('A' + index % 26)).ToString() + $" App {index:00}", $@"C:\Apps\app{index:00}.exe"))
			.ToList();
		var launcher = CreateLauncher(pinned, apps);
		try
		{
			Call(launcher, "BuildAllAppsLetterPicker");
			var contentHost = Field<ContentControl>(launcher, "_contentHost");
			Assert.IsType<System.Windows.Controls.Primitives.UniformGrid>(contentHost.Content);
			var letter = LogicalDescendants(contentHost)
				.OfType<Button>()
				.Single(button => button.Content is TextBlock { Text: "Z" });
			Assert.True(letter.IsEnabled);

			letter.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
			Assert.Equal("Home", Field<IslandWindowHost.AppLauncherPanel.AppLauncherView>(launcher, "_view").ToString());
			Assert.False(Field<bool>(launcher, "_showingLetterPicker"));

			var window = Field<Window>(launcher, "_window");
			ScrollViewer? scroll = null;
			await WaitFor(() =>
			{
				window.UpdateLayout();
				scroll = LogicalDescendants(contentHost).OfType<ScrollViewer>().FirstOrDefault();
				return scroll is { VerticalOffset: > 200.0 };
			}, "Jumping to Z did not scroll the merged home.");
			Assert.NotNull(scroll);
			Assert.True(scroll!.ScrollableHeight > 200.0);
		}
		finally
		{
			launcher.Close();
		}
	});
}
