using System.IO;
using System.Reflection;
using System.Text.Json;
using Glimbar.App;
using Glimbar.Windowing;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class IslandTaskbarMenuTests
{
	[Fact]
	public void WindowsTaskbarStartMenu_IsOneFlatListWithAllEighteenToolsInApprovedOrder()
	{
		string originalLanguage = GlimbarLocalization.CurrentLanguage.Code;
		try
		{
			GlimbarLocalization.SetLanguage("en");
			var items = IslandController.BuildWindowsTaskbarStartMenuItems();

			Assert.Equal(19, items.Count);
			Assert.True(items[9].IsSeparator);
			Assert.Single(items, item => item.IsSeparator);

			(int Id, string Label)[] expected =
			[
				(1, "Installed apps"),
				(2, "Mobility Center"),
				(3, "Power Options"),
				(4, "Event Viewer"),
				(5, "System"),
				(6, "Device Manager"),
				(7, "Network Connections"),
				(8, "Disk Management"),
				(9, "Computer Management"),
				(10, "Terminal"),
				(11, "Terminal (Admin)"),
				(12, "Task Manager"),
				(13, "Windows Settings"),
				(14, "File Explorer"),
				(15, "Search"),
				(16, "Run"),
				(17, "Shut down or sign out"),
				(18, "Desktop")
			];
			Assert.Equal(expected, items.Where(item => !item.IsSeparator).Select(item => (item.Id, item.Text)).ToArray());
		}
		finally
		{
			GlimbarLocalization.SetLanguage(originalLanguage);
		}
	}

	[Theory]
	[InlineData("en")]
	[InlineData("zh-Hans")]
	public void TrayMenuCatalog_DroppedRemovedMenuEntries(string language)
	{
		using Stream stream = typeof(GlimbarLocalization).Assembly
			.GetManifestResourceStream($"Glimbar.Localization.strings.{language}.json")!;
		using JsonDocument document = JsonDocument.Parse(stream);
		JsonElement catalog = document.RootElement;

		Assert.False(catalog.TryGetProperty("More tools…", out _));
		Assert.False(catalog.TryGetProperty("More options…", out _));
		Assert.False(catalog.TryGetProperty("Getting started…", out _));
		Assert.False(catalog.TryGetProperty("Take the tour", out _));
		Assert.False(catalog.TryGetProperty("Switch audio output", out _));
		Assert.False(catalog.TryGetProperty("OBS: waiting for OBS…", out _));
	}

	[Fact]
	public void TrayMenu_HasNoSecondLevelOptionsMenu()
	{
		const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;
		Assert.Null(typeof(IslandController).GetMethod("ShowOwnTrayMoreMenu", flags));
	}

	[Fact]
	public void WindowsTaskbarStartMenu_RemovedAdminToolsSubmenuAndKeptPowerSubmenu()
	{
		const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;
		Assert.Null(typeof(IslandController).GetMethod("ShowWindowsAdminToolsMenu", flags));
		Assert.NotNull(typeof(IslandController).GetMethod("ShowWindowsPowerMenu", flags));
	}
}
