using System.Globalization;
using System.IO;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Tests;

public sealed class StartMenuCatalogTests
{
	private sealed class WindowsStartLayoutFactAttribute : FactAttribute
	{
		public WindowsStartLayoutFactAttribute()
		{
			if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_START_LAYOUT") != "1")
				Skip = "Set GLIMBAR_TEST_START_LAYOUT=1 to read the current Windows 11 Start layout.";
		}
	}

	[WindowsStartLayoutFact]
	public void ExportStartLayoutReturnsARealPinnedListOnThisWindowsMachine()
	{
		WindowsStartMenuPinSnapshot snapshot = WindowsStartMenuLayoutReader.ReadCurrent();

		Assert.True(snapshot.IsAvailable, snapshot.FailureReason);
		Assert.Same(snapshot, WindowsStartMenuLayoutReader.ReadCurrent());
		Assert.Equal(snapshot.Pins.Count, WindowsStartMenuLayoutReader.ResolvePinnedApps(snapshot.Pins, [], []).Count);
	}

	[Fact]
	public void PinLayoutParserPreservesPackagedAndDesktopPinOrder()
	{
		const string json = """
			{"pinnedList":[
			  {"desktopAppLink":"%APPDATA%\\Microsoft\\Windows\\Start Menu\\Programs\\One.lnk"},
			  {"packagedAppId":"Sample.Package_123!App"},
			  {"desktopAppLink":"%ALLUSERSPROFILE%\\Microsoft\\Windows\\Start Menu\\Programs\\Two.lnk"},
			  {"packagedAppId":17},
			  null
			]}
			""";

		var pins = WindowsStartMenuPinLayout.Parse(json);

		Assert.Collection(pins,
			pin => Assert.Equal(new WindowsStartPinReference(WindowsStartPinKind.DesktopAppLink,
				@"%APPDATA%\Microsoft\Windows\Start Menu\Programs\One.lnk"), pin),
			pin => Assert.Equal(new WindowsStartPinReference(WindowsStartPinKind.PackagedApp, "Sample.Package_123!App"), pin),
			pin => Assert.Equal(new WindowsStartPinReference(WindowsStartPinKind.DesktopAppLink,
				@"%ALLUSERSPROFILE%\Microsoft\Windows\Start Menu\Programs\Two.lnk"), pin));
	}

	[Fact]
	public void StartPinsSupportDesktopIdsAndWebTilesWithoutExecutingTileArguments()
	{
		const string json = """
			{"pinnedList":[
					{"desktopAppId":"Microsoft.Windows.Explorer"},
					{"secondaryTile":{"packagedAppId":"Microsoft.MicrosoftEdge.Stable_8wekyb3d8bbwe!App","displayName":"Sample","arguments":"--pin-url=https://example.org/ --other"}},
					{"secondaryTile":{"packagedAppId":"Microsoft.MicrosoftEdge.Stable_8wekyb3d8bbwe!App","arguments":"--pin-url=file:///C:/test"}},
					{"secondaryTile":{"packagedAppId":"Other","arguments":"other"}}
			]}
			""";
		var pins = WindowsStartMenuPinLayout.Parse(json);
		var explorer = new InstalledApp("Explorer", @"shell:AppsFolder\Microsoft.Windows.Explorer");
		var apps = WindowsStartMenuLayoutReader.ResolvePinnedApps(pins, [explorer], []);
		Assert.Equal([explorer, new InstalledApp("Sample", "https://example.org/")], apps);
		Assert.Empty(WindowsStartMenuPinLayout.Parse("""{"pinnedList":[]}"""));
	}

	[Fact]
	public void PinLayoutParserRejectsJsonWithoutTheWindowsPinnedList()
	{
		Assert.Throws<System.Text.Json.JsonException>(() => WindowsStartMenuPinLayout.Parse("{\"apps\":[]}"));
	}

	[Fact]
	public void PinResolutionKeepsWindowsOrderAndUsesStartMenuShortcutNames()
	{
		string linkPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Sample.lnk");
		WindowsStartPinReference[] pins =
		[
			new(WindowsStartPinKind.PackagedApp, "Sample.Package_123!App"),
			new(WindowsStartPinKind.DesktopAppLink, linkPath)
		];
		InstalledApp[] installedApps = [new("Sample Store App", "shell:AppsFolder\\Sample.Package_123!App")];
		StartFolderShortcut[] shortcuts = [new("Shortcut Display Name", linkPath, @"C:\\apps\\sample.exe", false)];

		var resolved = WindowsStartMenuLayoutReader.ResolvePinnedApps(pins, installedApps, shortcuts);

		Assert.Collection(resolved,
			app => { Assert.Equal("Sample Store App", app.Name); Assert.Equal("shell:AppsFolder\\Sample.Package_123!App", app.ShellPath); },
			app => { Assert.Equal("Shortcut Display Name", app.Name); Assert.Equal(linkPath, app.ShellPath); });
	}

	[Fact]
	public void CurrentAccountPictureLookupUsesCurrentUsersSidAndReadableImage()
	{
		if (!OperatingSystem.IsWindows())
			return;

		string? actualPath = WindowsAccountPictureReader.GetCurrentUserPicturePath();
		if (actualPath is not null)
		{
			Assert.True(File.Exists(actualPath));
			var picture = Assert.IsType<System.Windows.Media.Imaging.BitmapImage>(IslandWindowHost.LoadWindowsAccountPicture());
			Assert.True(picture.IsFrozen);
			Assert.Equal(96, picture.PixelWidth);
		}
	}

	[Fact]
	public void ChineseAndLatinNamesUseAtoZPinyinGroupsIndependentOfUserCulture()
	{
		string[] anchors = ["阿", "八", "擦", "搭", "蛾", "发", "噶", "哈", "家", "喀", "垃", "妈", "拿", "哦", "啪", "七", "然", "撒", "他", "挖", "西", "呀", "匝"];
		string[] expectedGroups = "ABCDEFGHJKLMNOPQRSTWXYZ".Select(letter => letter.ToString()).ToArray();
		Assert.Equal(expectedGroups, anchors.Select(StartMenuAppAlphabet.GetInitial));
		Assert.Equal("Z", StartMenuAppAlphabet.GetInitial("中关村"));
		Assert.Equal("W", StartMenuAppAlphabet.GetInitial("微信"));
		Assert.Equal("B", StartMenuAppAlphabet.GetInitial("本地安全策略"));
		Assert.Equal("B", StartMenuAppAlphabet.GetInitial("便笺"));
		Assert.Equal("B", StartMenuAppAlphabet.GetInitial("步骤记录器"));
		Assert.Equal("#", StartMenuAppAlphabet.GetInitial("7-Zip"));

		CultureInfo previousCulture = CultureInfo.CurrentCulture;
		try
		{
			CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
			string[] names = ["Zoom", "支付宝", "Spotify", "阿里", "7-Zip", "Apple"];
			Assert.Equal(["7-Zip", "阿里", "Apple", "Spotify", "支付宝", "Zoom"],
				StartMenuAppAlphabet.Sort(names, name => name));
		}
		finally
		{
			CultureInfo.CurrentCulture = previousCulture;
		}
	}
}
