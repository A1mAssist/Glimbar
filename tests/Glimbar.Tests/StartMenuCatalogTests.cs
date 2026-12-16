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
	public void CatalogFoldsStartMenuFoldersIntoWindowsStyleAppFolders()
	{
		InstalledApp[] apps =
		[
			new("Word", @"shell:AppsFolder\Word"),
			new("设置", @"shell:AppsFolder\Settings"),
			new("Windows 工具", @"shell:AppsFolder\Microsoft.Windows.AdministrativeTools"),
			new("任务管理器", @"shell:AppsFolder\TaskManager"),
			new("记事本", @"shell:AppsFolder\Notepad"),
			new("讲述人", @"shell:AppsFolder\Narrator"),
			new("Vivado 2019.2", @"shell:AppsFolder\Vivado"),
			new("Xilinx License", @"shell:AppsFolder\XilinxLicense")
		];
		StartFolderShortcut[] shortcuts =
		[
			new("Word", @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Word.lnk", @"C:\Program Files\Word\winword.exe", false),
			new("任务管理器", @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\System Tools\Task Manager.lnk", @"C:\Windows\System32\Taskmgr.exe", false, "System Tools", "Windows 系统工具"),
			new("记事本", @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Accessories\Notepad.lnk", @"C:\Windows\System32\notepad.exe", false, "Accessories", "Windows 附件"),
			new("讲述人", @"C:\Users\A\Start Menu\Programs\Accessibility\Narrator.lnk", @"C:\Windows\System32\Narrator.exe", false, "Accessibility", "辅助功能"),
			new("讲述人", @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Accessibility\Narrator.lnk", @"C:\Windows\System32\Narrator.exe", false, "Accessibility", "Accessibility"),
			new("Vivado 2019.2", @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Xilinx Design Tools\Vivado 2019.2\Vivado.lnk", @"C:\Xilinx\vvgl.exe", false, "Xilinx Design Tools", "Xilinx Design Tools"),
			new("Xilinx License", @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Xilinx Design Tools\Manage Licenses.lnk", @"C:\Xilinx\manage.exe", false, "Xilinx Design Tools", "Xilinx Design Tools"),
			new("DocNav", @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Xilinx Design Tools\DocNav\DocNav.lnk", @"C:\Xilinx\DocNav.exe", false, "Xilinx Design Tools", "Xilinx Design Tools"),
			new("卸载 Vivado", @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Xilinx Design Tools\Uninstall.lnk", @"C:\Xilinx\unins000.exe", false, "Xilinx Design Tools", "Xilinx Design Tools")
		];

		var items = WindowsStartMenuCatalog.Build(apps, shortcuts);

		Assert.Contains(items, item => item.Name == "Word" && !item.IsFolder);
		Assert.Contains(items, item => item.Name == "设置" && !item.IsFolder);
		Assert.DoesNotContain(items, item => item.Name == "Windows 工具" && !item.IsFolder);
		Assert.DoesNotContain(items, item => item.Name == "任务管理器");
		Assert.DoesNotContain(items, item => item.Name == "Vivado 2019.2");
		var windowsTools = Assert.Single(items, item => item.Name == "Windows 工具" && item.IsFolder);
		Assert.Equal(["记事本", "任务管理器"], windowsTools.Apps!.Select(app => app.Name).ToArray());
		var accessibility = Assert.Single(items, item => item.Name == "辅助功能" && item.IsFolder);
		Assert.Equal(["讲述人"], accessibility.Apps!.Select(app => app.Name).ToArray());
		var xilinx = Assert.Single(items, item => item.Name == "Xilinx Design Tools" && item.IsFolder);
		Assert.Equal(["DocNav", "Vivado 2019.2", "Xilinx License"], xilinx.Apps!.Select(app => app.Name).OrderBy(name => name).ToArray());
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
