using System.IO;
using System.Windows.Media.Imaging;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;
using Xunit;

namespace Glimbar.Tests;

public sealed class LaunchpadCatalogTests
{
	[Fact]
	public async Task WarmCatalogKeepsDistinctLaunchTargetsAndShortcutArguments()
	{
		const string editor = @"shell:AppsFolder\C:\Tools\editor.exe";
		var start = new AppLauncherCatalog
		{
			Apps = [new("Editor", editor), new("Duplicate", editor.ToUpperInvariant()), new("Zip", @"shell:AppsFolder\Pack!Zip")],
			Shortcuts =
			[
				new("Editor Alias", "alias.lnk", @"C:\Tools\editor.exe", false),
				new("Editor Preview", "preview.lnk", @"C:\Tools\editor.exe", true),
				new("Zip", "zip.lnk", "zipper.exe", false),
				new("Console", "console.lnk", "console.msc", false),
				new("Uninstall Editor", "uninstall.lnk", "remove.exe", false),
				new("Website", "site.url", "https://example.org", false)
			],
			AppsRefreshedAt = Environment.TickCount64,
			ShortcutsRefreshedAt = Environment.TickCount64
		};
		var catalog = new LaunchpadCatalog(start);
		var pending = catalog.GetAppsAsync();
		Assert.Same(pending, catalog.GetAppsAsync());
		var apps = await pending;
		// The user's Start pins can change the order, not the launch targets.
		Assert.Equal([("Console", "console.lnk"), ("Editor", editor), ("Editor Preview", "preview.lnk"), ("Zip", @"shell:AppsFolder\Pack!Zip")],
			apps.OrderBy(app => app.Name, StringComparer.Ordinal).Select(app => (app.Name, app.ShellPath)));
		Assert.Same(apps, await catalog.GetAppsAsync());
	}

	[Fact]
	public async Task OpeningDuringStartWarmupIncludesShortcutsOnTheFirstPage()
	{
		var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var start = new AppLauncherCatalog
		{
			Apps = [new("Editor", @"shell:AppsFolder\Editor!App")],
			AppsRefreshedAt = Environment.TickCount64,
			InventoryReady = ready.Task
		};
		var catalog = new LaunchpadCatalog(start);
		var opening = catalog.GetAppsAsync();
		start.Shortcuts = [new("Console", "console.lnk", "console.msc", false)];
		start.ShortcutsRefreshedAt = Environment.TickCount64;
		ready.SetResult();
		var apps = await opening;
		Assert.Equal(2, apps.Count);
		Assert.Contains(apps, app => app.ShellPath == "console.lnk");
		Assert.Same(apps, await catalog.GetAppsAsync());
	}

	[Fact]
	public async Task NewStartSnapshotReplacesRemovedAppsBeforeCooldownExpires()
	{
		var start = new AppLauncherCatalog
		{
			Apps = [new("Old", @"shell:AppsFolder\Old!App")],
			AppsRefreshedAt = Environment.TickCount64 - 100,
			ShortcutsRefreshedAt = Environment.TickCount64 - 100
		};
		var catalog = new LaunchpadCatalog(start);
		var original = await catalog.GetAppsAsync();
		start.Apps = [new("New", @"shell:AppsFolder\New!App")];
		start.AppsRefreshedAt = start.ShortcutsRefreshedAt = Environment.TickCount64;
		Assert.Equal("New", Assert.Single(await catalog.GetAppsAsync()).Name);
		Assert.Equal("Old", Assert.Single(original).Name);
	}

	[Fact]
	public async Task RapidPagingDoesNotTurnOutstandingIconRequestsIntoMissingIcons()
	{
		var catalog = new LaunchpadCatalog(new AppLauncherCatalog());
		string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
		// Four 40-tile pages before the shell has finished the first one.
		var icons = await Task.WhenAll(Enumerable.Range(16, 160).Select(size => catalog.GetIconAsync(explorer, size)));
		Assert.Equal(0, icons.Count(icon => icon is null));
	}

	[Fact]
	public async Task ShellIconsAreFrozenAndSharedPerPixelSize()
	{
		var catalog = new LaunchpadCatalog(new AppLauncherCatalog());
		string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
		var first = catalog.GetIconAsync(explorer, 96);
		Assert.Same(first, catalog.GetIconAsync(explorer, 96));
		var bitmap = Assert.IsAssignableFrom<BitmapSource>(await first);
		Assert.True(bitmap.IsFrozen);
		Assert.Equal(96, bitmap.PixelWidth);
		Assert.Equal(96, bitmap.PixelHeight);
		Assert.Same(bitmap, await catalog.GetIconAsync(explorer, 96));
		var smaller = Assert.IsAssignableFrom<BitmapSource>(await catalog.GetIconAsync(explorer, 64));
		Assert.Equal(64, smaller.PixelWidth);
		Assert.Null(await catalog.GetIconAsync("", 96));
	}
}
