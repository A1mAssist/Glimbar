using Glimbar.Platform.Interop;

namespace Glimbar.Tests;

public sealed class PlatformInteropMappingTests
{
	public sealed record ShellEntry(string? Name, string? Path);

	[Fact]
	public void ShellEntriesRetainOnlyUsableAppNamesAndPaths()
	{
		ShellEntry[] entries = [
			new(null, "missing-name"), new("Missing Path", null), new("  ", "blank"),
			new("Example Help", "manual"), new("Example", "example.app!main"), new("Other", "other")
		];
		var apps = new List<InstalledApp>();
		InstalledAppCatalog.ReadEntries(entries, apps);

		Assert.Collection(apps,
			app => Assert.Equal(new InstalledApp("Example", @"shell:AppsFolder\example.app!main"), app),
			app => Assert.Equal(new InstalledApp("Other", @"shell:AppsFolder\other"), app));
	}

	[Fact]
	public void ThreadLabelsReplaceGenericWindowsAndKeepDistinctRolesInDiscoveryOrder()
	{
		string label = StallDumpReader.MergeWindowLabel(null, "Unrelated");
		Assert.Equal("other windows", label);
		label = StallDumpReader.MergeWindowLabel(label, "Glimbar.Overlay");
		label = StallDumpReader.MergeWindowLabel(label, "Shell_TrayWnd");
		label = StallDumpReader.MergeWindowLabel(label, "HwndWrapper[one]");
		label = StallDumpReader.MergeWindowLabel(label, "HwndWrapper[two]");
		label = StallDumpReader.MergeWindowLabel(label, "Unrelated");
		Assert.Equal("the island and the bar + the tray + Start, Settings, pop-ups or widgets", label);
	}
}
