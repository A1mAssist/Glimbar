using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Glimbar.App;
using Glimbar.Core.Input;
using Glimbar.Core.Notifications;
using Glimbar.Platform.Windows;
using Glimbar.Windowing;
using Xunit;

namespace Glimbar.Tests;

public sealed class TaskViewSettingsSurfaceTests
{
	[Fact]
	public void GestureControlsSwitchFingerGroupsWithoutChangingWinTabOrLosingEdits() => RunSta(CheckControls);

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void CpuTemperatureOffersTheOfficialInstallerOrPermissionChoices(bool installed) => RunSta(() =>
	{
		using var services = new WindowServiceComposition();
		using var monitor = new CpuTemperatureMonitor { DriverInstalled = () => installed };
		var context = new SettingsContext(false, () => false, _ => default, 1, () => false, () => false, () => false)
		{
			CpuTemperature = monitor
		};
		var settings = new AppSettings { ReduceMotion = true };
		var service = services.Settings;
		service.PendingSettingsTarget = ("Gaming", "CPU temperature");
		var root = service.BuildGeneralSettingsPage(settings, context, edit => settings = edit(settings));
		var install = Assert.Single(Children<Button>(root), b => b.Content as string == GlimbarLocalization.Translate("Install PawnIO…"));
		var controls = Assert.IsType<StackPanel>(install.Parent);
		Assert.Equal(!installed, install.Visibility == Visibility.Visible);
		Assert.Equal(installed, controls.Children[0].Visibility == Visibility.Visible);
		var choices = Children<ToggleButton>(controls).ToArray();
		Assert.Equal(["off", "prompt", "automatic"], choices.Select(button => button.Tag as string));
		Assert.True(choices[0].IsChecked);
		Assert.Contains(service.FindSettings(service.BuildSettingsIndex(settings, context), "PawnIO", default).Rows,
			entry => entry.Page == "Gaming");
	});

	[Theory]
	[InlineData(true, true, false)]
	[InlineData(true, false, false)]
	[InlineData(false, true, false)]
	[InlineData(true, true, true)]
	[InlineData(false, true, true)]
	public void NotificationTakeoverDimsOnlyWhenDisabled(bool allowed, bool focusAvailable, bool menuBar) => RunSta(() =>
	{
		var settings = new AppSettings
		{
			WindowsNotificationMirror = !allowed, ReduceMotion = true,
			CustomTaskbar = menuBar, MacMenuBar = menuBar, TaskbarPosition = "left"
		};
		using var services = new WindowServiceComposition();
		var context = new SettingsContext(false, () => false, _ => default, 1, () => false, () => false, () => false)
		{
			WindowsNotificationAccess = () => allowed ? SystemNotificationAccessStatus.Allowed : SystemNotificationAccessStatus.Denied,
			IsFocusAssistAvailable = () => focusAvailable
		};
		services.Settings.PendingSettingsTarget = ("Notifications", "");
		var root = services.Settings.BuildGeneralSettingsPage(settings, context, edit => settings = edit(settings));
		ToggleSwitch Switch(string name) => Assert.Single(Children<ToggleSwitch>(root),
			item => AutomationProperties.GetName(item) == GlimbarLocalization.Translate(name));
		var takeover = Switch("Take over Windows notifications");
		var hideBody = Switch("Hide notification text");
		var row = Assert.IsType<Grid>(takeover.Parent);
		void Check(bool enabled)
		{
			Assert.Equal(enabled, takeover.IsEnabled);
			Assert.Equal(enabled, row.Opacity == 1);
			Assert.Equal(enabled, row.IsEnabled);
		}

		Check(false);
		Assert.Equal(allowed && menuBar, hideBody.IsEnabled);
		Assert.True(Switch("New message alerts").IsEnabled);
		if (!allowed) return;
		var mirror = Switch("Show Windows notifications on the island");
		mirror.IsChecked = true;
		Check(focusAvailable);
		Assert.True(hideBody.IsEnabled);
		hideBody.IsChecked = true;
		if (focusAvailable) takeover.IsChecked = true;
		Assert.Equal(focusAvailable, settings.WindowsNotificationTakeover);
		mirror.IsChecked = false;
		Check(false);
		Assert.Equal(menuBar, hideBody.IsEnabled);
		Assert.True(settings.WindowsNotificationHideBody);
		Assert.False(takeover.IsOn);
		Assert.False(settings.WindowsNotificationTakeover);
		mirror.IsChecked = true;
		Check(focusAvailable);
		Assert.False(takeover.IsOn);
	});

	[Fact]
	public void NotificationScreenChoiceFollowsMonitorCountAndKeepsThePreference() => RunSta(() =>
	{
		using var services = new WindowServiceComposition();
		var settings = new AppSettings { SmartNotificationScreens = true };
		string title = GlimbarLocalization.Translate("Use free screens for notifications");
		foreach (int count in new[] { 2, 1, 2 })
		{
			var context = new SettingsContext(false, () => false, _ => default, count, () => false, () => false, () => false);
			services.Settings.PendingSettingsTarget = ("Notifications", "");
			var root = services.Settings.BuildGeneralSettingsPage(settings, context, _ => Assert.Fail());
			var toggle = Children<ToggleSwitch>(root).SingleOrDefault(item => AutomationProperties.GetName(item) == title);
			Assert.Equal(count > 1, toggle != null);
			Assert.Equal(count > 1, services.Settings.BuildSettingsIndex(settings, context).Any(row => row.Title == title));
			if (toggle != null) Assert.True(toggle.IsOn);
		}
	});

	[Fact]
	public void NotificationOptionsAreIndependentAndRoundTripFromThePage() => RunSta(() =>
	{
		var legacy = AppSettings.ParseStoredJson("{}")!;
		Assert.False(legacy.NotificationsInGames);
		Assert.False(legacy.SmartNotificationScreens);
		Assert.False(legacy.FullscreenNotificationSummary);
		Assert.True(legacy.NotificationMuteMenu);
		Assert.True(legacy.WindowsNotificationEvents);
		var settings = legacy;
		using var services = new WindowServiceComposition();
		var context = new SettingsContext(false, () => false, _ => default, 2, () => false, () => false, () => false)
		{
			WindowsNotificationAccess = () => SystemNotificationAccessStatus.Allowed
		};
		services.Settings.PendingSettingsTarget = ("Notifications", "");
		var root = services.Settings.BuildGeneralSettingsPage(settings, context, edit => settings = edit(settings));
		ToggleSwitch Switch(string name) => Assert.Single(Children<ToggleSwitch>(root),
			item => AutomationProperties.GetName(item) == GlimbarLocalization.Translate(name));
		var games = Switch("Show notifications in games");
		var fullscreen = Switch("Show notifications in full screen");
		fullscreen.IsChecked = true;
		Assert.False(games.IsOn);
		games.IsChecked = true;
		fullscreen.IsChecked = false;
		Assert.True(games.IsOn);
		Switch("Use free screens for notifications").IsChecked = true;
		Switch("Summarize missed alerts after full screen").IsChecked = true;
		Switch("Right-click the bell to mute").IsChecked = false;
		Switch("Listen for Windows notification changes").IsChecked = false;
		var saved = AppSettings.ParseStoredJson(System.Text.Json.JsonSerializer.Serialize(settings, AppJsonSerializerContext.Default.AppSettings))!;
		Assert.True(saved.SmartNotificationScreens);
		Assert.True(saved.FullscreenNotificationSummary);
		Assert.Empty(saved.WindowWorkspace);
		Assert.False(saved.NotificationMuteMenu);
		Assert.False(saved.WindowsNotificationEvents);
		Assert.False(saved.NotificationsInFullscreen);
		Assert.True(saved.NotificationsInGames);
		Assert.False(saved.WindowsNotificationMirror);
	});

	[Fact]
	public void NotificationAppsRequireInstalledOrRunningEvidenceEvenForSavedBlocks()
	{
		string[] blocked = ["dingtalk", "feishu", "wecom", "Gone!App", "Mail!App"];
		var apps = SettingsWindowService.AvailableNotificationApps(
			[new("old", "Removed"), new("QQ", "QQ"), new("opaque", "Portable")], blocked,
			[new("微信", @"shell:AppsFolder\{KnownFolder}\Tencent\Weixin\Weixin.exe"), new("QQ", @"shell:AppsFolder\QQ"),
			 new("Mail", @"shell:AppsFolder\mail!app")], ["PORTABLE.exe", "Weixin.exe"]);
		Assert.Equal(["Mail!App", "QQ", "opaque", "wechat"], apps.Select(app => app.AppUserModelId).Order(StringComparer.Ordinal));
		Assert.Contains(apps, app => app.DisplayName == "Mail");
		Assert.Empty(SettingsWindowService.AvailableNotificationApps([], blocked, [], []));
		var reinstalled = Assert.Single(SettingsWindowService.AvailableNotificationApps([], blocked, [], ["WXWork.exe"]));
		Assert.True(SystemNotificationApps.IsBlocked(blocked, reinstalled.AppUserModelId));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void LaunchpadHasItsOwnPageAndLinksToTheExistingEditors(bool menu) => RunSta(() =>
	{
		var settings = new AppSettings { CustomTaskbar = false, MacMenuBar = menu, LauncherPanel = false, ReduceMotion = true };
		using var services = new WindowServiceComposition();
		var service = services.Settings;
		int opens = 0;
		var context = new SettingsContext(false, () => false, _ => default, 1, () => false, () => false, () => false)
		{
			OpenLaunchpad = () => opens++
		};
		service.PendingSettingsTarget = ("Launchpad", "");
		var root = service.BuildGeneralSettingsPage(settings, context, edit => settings = edit(settings));
		var results = service.FindSettings(service.BuildSettingsIndex(settings, context), "Launchpad", default).Rows;
		Assert.Equal("Launchpad", results.First().Page);
		Assert.DoesNotContain(results, row => row.Page == "Panels");
		T Named<T>(string name) where T : DependencyObject => Assert.Single(Children<T>(root),
			item => AutomationProperties.GetName(item) == GlimbarLocalization.Translate(name));
		Button ActionButton(string label) => Assert.Single(Children<Button>(root),
			item => item.Content as string == GlimbarLocalization.Translate(label));
		static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

		var open = ActionButton("Open Launchpad");
		Assert.True(open.IsEnabled);
		var iconSize = Named<CompactSlider>("Icon size");
		Assert.Equal(100, iconSize.Value);
		Assert.True(iconSize.IsEnabled);
		Click(open);
		Assert.Equal(1, opens);
		var shortcut = Named<ToggleSwitch>("Show Launchpad on the taskbar or menu bar");
		Assert.Equal(menu, shortcut.IsEnabled);
		Named<ToggleSwitch>("Enable Launchpad").IsChecked = false;
		Assert.False(shortcut.IsEnabled);
		Assert.False(settings.LaunchpadEnabled);
		Assert.False(settings.LauncherPanel);
		Assert.False(open.IsEnabled);
		Assert.False(iconSize.IsEnabled);
		Click(ActionButton("Change shortcut"));
		Assert.Equal("Ctrl+Alt+Space", Named<TextBox>("Open or close Launchpad").Text);
		Click(Named<Button>("Launchpad"));
		Click(ActionButton("Set up gestures"));
		Assert.False(Named<ToggleSwitch>("Touchpad gestures").IsOn);
	});

	private static void RunSta(Action check)
	{
		Exception? failure = null;
		Thread thread = new(() =>
		{
			try { check(); }
			catch (Exception error) { failure = error; }
		});
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		Assert.True(thread.Join(10000));
		Assert.Null(failure);
	}

	private static void CheckControls()
	{
		var settings = new AppSettings { LaunchpadEnabled = false, ReduceMotion = true };
		var icons = new WindowIconService();
		var theme = new ThemeService(icons);
		using var chrome = new WindowChromeService(theme);
		using var service = new SettingsWindowService(new UiThreadService(), theme, icons, chrome, new(theme, icons),
			null!, null!, null!, null!, null!, new WindowRenderingService(), null!);
		var context = new SettingsContext(false, () => false, _ => default, 1, () => false, () => false, () => false);
		service.PendingSettingsTarget = ("Windowing", "Task view & gestures");
		var root = service.BuildGeneralSettingsPage(settings, context, edit => settings = edit(settings));
		var index = service.BuildSettingsIndex(settings, context);
		Assert.Contains(service.FindSettings(index, "Win+Tab", default).Rows, row => row.Page == "Windowing");
		Assert.Contains(service.FindSettings(index, "Task view", default).Rows, row => row.Page == "Keys");
		Assert.Contains(service.FindSettings(index, "Four fingers", default).Rows, row => row.Page == "Windowing");

		var toggle = Assert.Single(Children<ToggleSwitch>(root),
			item => AutomationProperties.GetName(item) == GlimbarLocalization.Translate("Touchpad gestures"));
		Assert.True(toggle.IsEnabled);
		toggle.IsChecked = true;
		Assert.True(settings.TouchpadGestures);
		Assert.False(settings.TaskViewEnabled);
		ComboBox Menu(string title) => Assert.Single(Children<ComboBox>(root), item =>
			item.Parent is Grid { Visibility: Visibility.Visible } && AutomationProperties.GetName(item) == GlimbarLocalization.Translate(title));
		static ComboBoxItem Option(ComboBox menu, string key) => Assert.Single(menu.Items.OfType<ComboBoxItem>(), item => item.Tag as string == key);

		var threeUp = Menu("Swipe up");
		Assert.DoesNotContain(threeUp.Items.OfType<ComboBoxItem>(), item => item.Tag is "SwitchWindows" or "SwitchDesktops");
		Assert.Equal(Option(Menu("Swipe left"), "SwitchWindows"), Menu("Swipe left").SelectedItem);
		threeUp.SelectedItem = Option(threeUp, "None");
		var four = Assert.Single(Children<ToggleButton>(root),
			item => item.Content as string == GlimbarLocalization.Translate("Four fingers"));
		four.IsChecked = true;
		Assert.Equal(Option(Menu("Swipe right"), "SwitchDesktops"), Menu("Swipe right").SelectedItem);
		var fourUp = Menu("Swipe up");
		fourUp.SelectedItem = Option(fourUp, "Search");
		toggle.IsChecked = false;
		Assert.False(settings.TouchpadGestures);
		Assert.Equal(TouchpadAction.None, settings.GestureAction(3, TouchpadDirection.Up));
		Assert.Equal(TouchpadAction.Search, settings.GestureAction(4, TouchpadDirection.Up));
	}

	private static IEnumerable<T> Children<T>(DependencyObject root)
	{
		foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
		{
			if (child is T match) yield return match;
			foreach (var descendant in Children<T>(child)) yield return descendant;
		}
	}
}
