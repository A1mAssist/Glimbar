using System.Globalization;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Tests;

public sealed class CoreTaskbarModelTests
{
	[Fact]
	public void AppSearchRanksPrefixExecutableAndAcronymBeforeWordAndSubstring()
	{
		string[] apps = ["DebugBox", "Other GBTool", "GB Lab", "Game Box", "Editor", "None"];
		var results = AppNameMatcher.SearchByRelevance(apps, app => app, " gb ", app => app == "Editor" ? @"C:\gb.exe" : null);
		Assert.Equal(["Editor", "Game Box", "GB Lab", "Other GBTool", "DebugBox"], results.ToArray());
		Assert.Equal(["GB Lab"], AppNameMatcher.SearchByRelevance(apps, app => app, "gb lab").ToArray());
		Assert.Empty(AppNameMatcher.SearchByRelevance(apps, app => app, " "));
	}

	[Fact]
	public void LaunchMapKeepsExistingAliasesAndIgnoresUnresolvedAndAmbiguousTargets()
	{
		var original = new Dictionary<string, string> { ["alias"] = "pin", ["existing"] = "other" };
		var unchanged = StartMenuLaunchMap.AddRunningAppAliases(["pin"], original,
			[("unknown", "missing", ""), ("existing", "pin", ""), ("running", "alias", "ALIAS")]);
		Assert.Same(original, unchanged);
		var mapped = StartMenuLaunchMap.AddRunningAppAliases(["pin"], original,
			[("Running", @"shell:AppsFolder\PIN", ""), ("second", "alias", ""), ("third", "second", "")]);
		Assert.Equal("pin", mapped["running"]);
		Assert.Equal("pin", mapped["second"]);
		Assert.False(mapped.ContainsKey("third"));
		Assert.Equal(2, original.Count);
	}

	[Fact]
	public void WindowLookupPrefersActiveThenLastMatchingAndHandlesMissingApps()
	{
		TaskWindow[] windows = [new(1, "app", "active", true, false, false), new(2, "app", "other", false, false, false)];
		Assert.Equal((nint)1, TrayAppResolver.FindPreferredWindowHandle(windows, _ => true));
		Assert.Equal((nint)2, TrayAppResolver.FindPreferredWindowHandle(windows, handle => handle == 2));
		Assert.Null(TrayAppResolver.FindPreferredWindowHandle(windows, _ => false));
		var pinned = new TaskbarApp("app", "Pinned", null, [], true);
		var running = new TaskbarApp("alias", "Running", null, windows, false);
		var aliases = new Dictionary<string, string> { ["app"] = "alias" };
		Assert.Same(running, WindowsAppsFilter.FindMatchingApp([pinned, running], "App", aliases));
		Assert.Same(pinned, WindowsAppsFilter.FindMatchingApp([pinned], "app", aliases));
		Assert.Null(TaskbarNumberKeyNavigation.GetSlotAction([pinned], 1));
	}

	[Fact]
	public void LaunchTargetsUseAppIdOrFrameHostBeforeCheckingAppsFolderMembership()
	{
		const string host = @"C:\Windows\ApplicationFrameHost.exe";
		Assert.Null(TrayAppResolver.ResolveLaunchPath(null, null, null));
		Assert.Equal(host, TrayAppResolver.ResolveLaunchPath(null, " ", host));
		Assert.Equal(@"shell:AppsFolder\App", TrayAppResolver.ResolveLaunchPath("App", null, null));
		Assert.Equal(@"shell:AppsFolder\Target", TrayAppResolver.ResolveLaunchPath(null, " Target ", host, _ => false));
		Assert.Equal("fallback", TrayAppResolver.ResolveLaunchPath(null, "App._crx_x", "fallback", _ => false));
		Assert.Equal(@"shell:AppsFolder\App._crx_x", TrayAppResolver.ResolveLaunchPath(null, "App._crx_x", "fallback", _ => true));
		Assert.Empty(TrayAppResolver.GetAppKeysFromAutomationId(null, ""));
		Assert.Null(TrayAppResolver.GetAppKeyFromAutomationId("Appid:  "));
		Assert.Equal(["com.squirrel.foo.bar", @"c:\apps\foo\bar.exe"],
			TrayAppResolver.GetAppKeysFromAutomationId("Appid: com.squirrel.Foo.Bar ", @"C:\Apps"));
	}

	[Fact]
	public void FolderActionsKeepNonFoldersAndCollapseSingleRemainingApps()
	{
		string[] pins = ["a", "b", "c"];
		Assert.Same(pins, PinnedFolderLayout.UngroupFolder(pins, 0));
		var grouped = PinnedFolderLayout.DropAppOntoPin(pins, 1, 0, "Group");
		Assert.Equal(["folder:Group|a|b", "c"], grouped);
		Assert.Equal(pins, PinnedFolderLayout.UngroupFolder(grouped, 0));
		Assert.Equal(["a", "c"], PinnedFolderLayout.RemoveApp(grouped, "B"));
	}

	[Fact]
	public void TrayClickSettingsPreserveEmbeddedSeparatorsAndInvariantNumbers()
	{
		var previous = CultureInfo.CurrentCulture;
		try
		{
			CultureInfo.CurrentCulture = new CultureInfo("ar-EG");
			var click = new TrayClick(49151, 4);
			var lines = TrayIconCache.SerializeClickSettings([KeyValuePair.Create("file:App.exe|7", click)]);
			Assert.Equal("file:App.exe|7|49151|4", Assert.Single(lines));
			Assert.Equal(click, TrayIconCache.ParseClickSettings(lines)["file:app.exe|7"]);
		}
		finally
		{
			CultureInfo.CurrentCulture = previous;
		}
	}
}
