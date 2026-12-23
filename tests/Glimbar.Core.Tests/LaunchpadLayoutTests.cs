using Glimbar.Core.Taskbar.Model;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class LaunchpadLayoutTests
{
	[Fact]
	public void MergeKeepsTheFirstPlacementAndAppendsNewAppsInCatalogOrder()
	{
		string[] saved = ["B", "folder:Tools|b|D|a|d|gone", "a", "folder:Old|GONE|C", "folder:Empty|gone", "folder:", " "];
		string[] available = ["New 2", "A", "b", "B", "C", "d", "New 1", "New 2", ""];
		var merged = LaunchpadLayout.Merge(saved, available);

		Assert.Equal(["b", "folder:Tools|d|A", "C", "New 2", "New 1"], merged);
		Assert.Equal(merged, LaunchpadLayout.Merge(merged, available));
	}

	[Fact]
	public void DragUsesTheFinalGlobalIndexAndLeavesTheOriginalLayoutAlone()
	{
		var items = PinnedFolderLayout.DropAppOntoPin(["A", "B", "C", "D"], 2, 1, "Tools");
		var moved = LaunchpadLayout.Move(items, 1, 2);

		Assert.Equal(["A", "D", "folder:Tools|B|C"], moved);
		Assert.Equal(["A", "folder:Tools|B|C", "D"], items);
		Assert.Equal(items, LaunchpadLayout.Move(moved, 2, 1));
		Assert.Same(items, LaunchpadLayout.Move(items, -1, 0));
		Assert.Same(items, LaunchpadLayout.Move(items, 0, items.Count));
	}

	[Theory]
	[InlineData("WX", "chat")]
	[InlineData("信", "chat")]
	[InlineData("wy y", "music")]
	[InlineData("vsc", "editor")]
	[InlineData("STU—Co", "editor")]
	[InlineData("co\tvis", "editor")]
	[InlineData(" paint ", @"C:\Tools\Paint.exe")]
	[InlineData("++", "notepad")]
	public void SearchFindsAppsAcrossFolders(string query, string expected)
	{
		string[] items = ["folder:Work|editor|chat", @"C:\Tools\Paint.exe", "music", "notepad"];
		var names = new Dictionary<string, string>
		{
			["chat"] = "微信", ["music"] = "网易云音乐", ["editor"] = "Visual Studio Code",
			[@"C:\Tools\Paint.exe"] = "画图", ["notepad"] = "Notepad++"
		};

		Assert.Equal([expected], LaunchpadLayout.Search(items, names, query));
	}

	[Fact]
	public void ExactInitialsBeatExecutablePrefixWithoutRepeatingTheSameApp()
	{
		var names = new Dictionary<string, string> { ["WXWork.exe"] = "企业微信", ["chat"] = "微信" };
		Assert.Equal(["chat", "WXWork.exe"], LaunchpadLayout.Search(["WXWork.exe", "chat"], names, "wx"));
	}

	[Fact]
	public void SearchPreservesPrefixTokenSubstringOrderAndSettingsKeywordMatches()
	{
		string[] names = ["Decode", "Editor Code", "Code Studio", "Cobalt"];
		Assert.Equal(["Code Studio", "Editor Code", "Decode"], AppNameMatcher.SearchByRelevance(names, name => name, "code"));
		Assert.Empty(AppNameMatcher.SearchByRelevance(names, name => name, "   "));
		var page = new SettingsPage("Input devices", "devices", ["keyboard"]);
		Assert.Equal([page], SettingsPageIndex.FindPages([page], "key inp"));
		Assert.Empty(SettingsPageIndex.FindPages([page], "key out"));
	}
}
