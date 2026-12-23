using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Glimbar.App;
using Glimbar.Core.Input;
using Glimbar.Windowing;
using Xunit;

namespace Glimbar.Tests;

public sealed class TaskViewSettingsSurfaceTests
{
	[Fact]
	public void GestureControlsSwitchFingerGroupsWithoutChangingWinTabOrLosingEdits() => RunSta(CheckControls);

	[Fact]
	public void LaunchpadHasItsOwnPageAndLinksToTheExistingEditors() => RunSta(() =>
	{
		var settings = new AppSettings { CustomTaskbar = false, LauncherPanel = false, ReduceMotion = true };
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
		Click(open);
		Assert.Equal(1, opens);
		Assert.False(Named<ToggleSwitch>("Show Launchpad on the taskbar").IsEnabled);
		Named<ToggleSwitch>("Enable Launchpad").IsChecked = false;
		Assert.False(settings.LaunchpadEnabled);
		Assert.False(settings.LauncherPanel);
		Assert.False(open.IsEnabled);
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
		service.PendingSettingsTarget = ("Taskbar", "Task view & gestures");
		var root = service.BuildGeneralSettingsPage(settings, context, edit => settings = edit(settings));
		var index = service.BuildSettingsIndex(settings, context);
		Assert.Contains(service.FindSettings(index, "Win+Tab", default).Rows, row => row.Page == "Taskbar");
		Assert.Contains(service.FindSettings(index, "Task view", default).Rows, row => row.Page == "Keys");
		Assert.Contains(service.FindSettings(index, "Four fingers", default).Rows, row => row.Page == "Taskbar");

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
