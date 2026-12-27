using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class StartMenuCatalogTests
{
	[Fact]
	public void CatalogProvidesContiguousLetterGroupsAndSortedFolderChildren()
	{
		var catalog = WindowsStartMenuCatalog.Build(
			[new("Zulu", "z.exe"), new("Éclair", "e.exe"), new("Alpha", "a.exe"),
			 new("1Password", "one.exe"), new("Editor", "edit.exe"), new("微信", "w.exe")],
			[new("Zoom", "Zoom.lnk", "zoom.exe", false, "Tools"),
			 new("Archive", "Archive.lnk", "archive.exe", false, "Tools")]);

		Assert.Equal(StartMenuAppAlphabet.Sort(catalog, item => item.Name), catalog);
		var initials = catalog.Select(item => StartMenuAppAlphabet.GetInitial(item.Name)).ToArray();
		Assert.Equal("#", initials[0]);
		Assert.Equal(2, initials.Count(initial => initial == "E"));
		Assert.Equal(initials.Order(StringComparer.Ordinal), initials);
		var folder = Assert.Single(catalog, item => item.IsFolder);
		Assert.Equal(new[] { "Archive", "Zoom" }, folder.Apps!.Select(app => app.Name));
	}
}
