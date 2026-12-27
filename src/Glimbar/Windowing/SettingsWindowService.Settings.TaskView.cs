using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Glimbar.App;
using Glimbar.Core.Input;
using Glimbar.Core.Security;
using Glimbar.Platform.Windows;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private volatile bool _touchpadFailed;
	private EventHandler? _refreshTouchpad;

	internal void ReportTouchpadFailure(bool failed)
	{
		_touchpadFailed = failed;
		_uiThreadService.ExistingDispatcher?.BeginInvoke(() => _refreshTouchpad?.Invoke(this, EventArgs.Empty));
	}

	private void BuildWindowingSettings()
	{
		var page = GetOrCreatePanel("Windowing");
		page.Children.Add(CreateSectionHeading("Alt+Tab"));
		var style = BuildOptionRow(Labels.AltTabStyle,
			[("ring", "Ring"), ("fan", "Fan"), ("flip", "Flip 3D")], SwitcherLayout.NormalizeStyle(Current.AltTabStyle),
			choice => Update(current => current with { AltTabStyle = choice }), optionHelp: Labels.AltTabStyleOptionHelp);
		SetElementEnabled(style, Current.AltTabAnimation);
		var animation = BuildToggleRow(Labels.CustomAltTabAnimation, Current.AltTabAnimation, enabled =>
		{
			Update(current => current with { AltTabAnimation = enabled });
			SetElementEnabled(style, enabled);
			return enabled;
		});
		page.Children.Add(BuildSettingsSection(animation, style));
		BuildTaskViewSettings(page);
	}

	private void BuildTaskViewSettings(StackPanel page)
	{
		var windows = BuildSettingRow(Labels.WindowsTouchpad,
			CreateTextButton("Open Windows settings", () => OpenUrl("ms-settings:devices-touchpad")));
		var mappings = new Border();
		void ShowMappings(bool enabled)
		{
			SetSettingNoteVisible(windows, !enabled);
			if (enabled) mappings.Child ??= BuildGestureEditor();
			SetSectionExpanded(mappings, enabled);
		}

		page.Children.Add(CreateSectionHeading("Task view & gestures"));
		page.Children.Add(BuildSettingsSection(
			BuildToggleRow(Labels.TaskView, Current.TaskViewEnabled, Toggle((state, enabled) => state with { TaskViewEnabled = enabled })),
			BuildToggleRow(Labels.TouchpadGestures, Current.TouchpadGestures, enabled =>
			{
				Update(current => current with { TouchpadGestures = enabled });
				ShowMappings(enabled);
				return enabled;
			}), windows));
		page.Children.Add(AddSectionSpacing(mappings));
		ShowMappings(Current.TouchpadGestures);
	}

	private Border BuildGestureEditor()
	{
		var three = BuildGestureRows(3);
		var four = BuildGestureRows(4);
		int fingers = 3;
		TextBlock? status = null;
		void Refresh(object? sender = null, EventArgs? args = null)
		{
			if (status == null) return;
			string Owner(bool tap) => PrecisionTouchpadSource.WindowsActionOff(fingers, tap) ? "Glimbar" : "Windows";
			status.Text = _touchpadFailed
				? GlimbarLocalization.Translate("Touchpad input unavailable. Turn gestures off and on to retry.")
				: GlimbarLocalization.TranslateFormat("Swipes: {0} · Taps: {1}", Owner(false), Owner(true));
		}
		void SelectFingers(string count)
		{
			fingers = count == "3" ? 3 : 4;
			foreach (var row in three) row.Visibility = count == "3" ? Visibility.Visible : Visibility.Collapsed;
			foreach (var row in four) row.Visibility = count == "4" ? Visibility.Visible : Visibility.Collapsed;
			Refresh();
		}

		var selector = BuildOptionRow(new("Gesture actions"), [("3", "Three fingers"), ("4", "Four fingers")], "3", SelectFingers);
		status = AddRowNote(selector, "", true);
		var launchpadNote = AddRowNote(selector, "Turn on Launchpad to use it with gestures.", !Latest.LaunchpadEnabled);
		Window? owner = null;
		selector.IsVisibleChanged += (_, _) =>
		{
			if (owner != null) owner.Activated -= Refresh;
			_refreshTouchpad -= Refresh;
			owner = selector.IsVisible ? Window.GetWindow(selector) : null;
			if (owner == null) return;
			_refreshTouchpad += Refresh;
			owner.Activated += Refresh;
			launchpadNote.Visibility = Latest.LaunchpadEnabled ? Visibility.Collapsed : Visibility.Visible;
			Refresh();
		};
		SelectFingers("3");
		return BuildSettingsSection([selector, .. three, .. four]);
	}

	private Grid[] BuildGestureRows(int fingers)
	{
		(TouchpadAction Action, string Label)[] actions =
		[
			(TouchpadAction.None, "None"),
			(TouchpadAction.Overview, "Task view"),
			(TouchpadAction.ShowDesktop, "Show desktop"),
			(TouchpadAction.SwitchWindows, "Switch windows"),
			(TouchpadAction.SwitchDesktops, "Switch desktops"),
			(TouchpadAction.Search, "Search"),
			(TouchpadAction.Notifications, "Notifications"),
			(TouchpadAction.Launchpad, "Launchpad")
		];

		Grid Row(TouchpadDirection direction, string title)
		{
			var options = actions.Where(item => AppSettings.SupportsGesture(direction, item.Action))
				.Select(item => (item.Action.ToString(), GlimbarLocalization.Translate(item.Label))).ToArray();
			return BuildComboBoxRow(new(title), options, Current.GestureAction(fingers, direction).ToString(),
				key => Update(current => current.WithGestureAction(fingers, direction, Enum.Parse<TouchpadAction>(key))));
		}

		return [Row(TouchpadDirection.Up, "Swipe up"), Row(TouchpadDirection.Down, "Swipe down"),
			Row(TouchpadDirection.Left, "Swipe left"), Row(TouchpadDirection.Right, "Swipe right"), Row(TouchpadDirection.Tap, "Tap")];
	}
}
