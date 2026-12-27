using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Glimbar.App;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	internal FrameworkElement BuildGeneralSettingsPage(
		AppSettings settings, SettingsContext context, Action<Func<AppSettings, AppSettings>> updateSettings)
	{
		_settingsCloseTimer?.Stop();
		_settingsCloseTimer = null;
		RunDeferredActions();
		// A close or refresh can flush a draft before the controller publishes its next snapshot.
		if (_settingsWindow != null && _latestSettingsVersion > _renderedSettingsVersion && _pushedSettings != null)
			settings = _pushedSettings;
		ReleaseSettingsPage();
		_pushedSettings = settings;
		ApplyThemeSettings(settings);
		Current = settings;
		Context = context;
		_commit = updateSettings;
		ResetSettingsPageState();
		return BuildNavigation();
	}

		private void ResetSettingsPageState()
		{
			_panels.Clear();
			_appRules = new Border();
			_preview = null;
			_taskbarPreview = null;
			_menuPreview = null;
			_launchpadPreview = null;
			_refreshTaskbarRows = null;
			_refreshMenuRows = null;
			_refreshPlacement = null;
			_updateAgentPort = null;
			ResetSettingsNavigationState();
			_surfaceRow = null;
			_customAccentRow = null;
			_followWeather = null;
			_refreshWidgetToggles = null;
			_clockShelf = null;
			_clockPreviewRevision = 0;
		}

		private Action<Func<AppSettings, AppSettings>> _commit = null!;
		private readonly Dictionary<string, StackPanel> _panels = new(StringComparer.Ordinal);
		private Border _appRules = new();
		private IslandSurfaceHost? _preview;
		private TaskbarSurfaceHost? _taskbarPreview;
		private TaskbarSurfaceHost? _menuPreview;
		private LaunchpadSurfaceHost? _launchpadPreview;
		private Action? _refreshPlacement;
		private Action<int>? _updateAgentPort;
		private SettingsContext Context { get; set; } = null!;
		private AppSettings Current { get; set; } = null!;
		private AppSettings Latest => _pushedSettings ?? Current;

		// User-requested operations can finish after close. Only the controller may publish their result then.
		private void CompleteSettingsChange(Func<AppSettings, AppSettings> transform)
		{
			if (_settingsScrollViewer == _content) Update(transform);
			else _commit(CreateVersionedSettingsUpdate(transform));
		}

		private void Update(Func<AppSettings, AppSettings> transform)
		{
			if (_settingsScrollViewer != _content) return;
			// Other windows can push changes while this page is open. Rebase each edit on the latest snapshot.
			AppSettings previous = Latest;
			Current = transform(previous);
			_pushedSettings = Current;
			_commit(CreateVersionedSettingsUpdate(transform));
			_settingsContextSnapshot = (Current, Context, _commit);
			_preview?.ApplySettings(Current, previous);
			_taskbarPreview?.ApplySettings(Current, previous);
			_menuPreview?.ApplySettings(Current, previous);
			_launchpadPreview?.ApplySettings(Current, previous);
		}

		private Func<bool, bool> Toggle(Func<AppSettings, bool, AppSettings> change) => enabled =>
		{
			Update(current => change(current, enabled));
			return enabled;
		};

		private StackPanel GetOrCreatePanel(string name)
		{
			if (_panels.TryGetValue(name, out var panel))
				return panel;

			panel = new StackPanel
			{
				Margin = new Thickness(36, 4, 36, 28),
				Background = Brushes.Transparent
			};
			var parent = SidebarPage(name);
			Button? back = null;
			if (parent != name)
			{
				back = CreateTextButton(SettingsPageTitleKey(parent), () => ReturnToParent(name));
				back.Content = "‹  " + back.Content;
				System.Windows.Automation.AutomationProperties.SetName(back, GlimbarLocalization.Translate("Back"));
				back.HorizontalAlignment = HorizontalAlignment.Left;
				back.Template = CreateCompactButtonTemplate();
				back.Padding = new Thickness(6, 3, 6, 3);
				back.Foreground = _accentTextBrush;
			}
			panel.Children.Add(CreateSettingsGroupHeader(SettingsPageTitleKey(name), back));
			panel.MouseDown += (_, _) => Keyboard.ClearFocus();
			_panels.Add(name, panel);
			return panel;
		}

		private StackPanel EnsurePage(string name)
		{
			if (_panels.TryGetValue(name, out var panel)) return panel;
			Current = Latest;
			_settingsSearchPageId = name;
			try
			{
				switch (name)
				{
					case "General": BuildGeneralSettings(); break;
					case "Accessibility": BuildAccessibilitySettings(GetOrCreatePanel(name), Current, Update, RefreshSettingsWindow); break;
					case "Appearance":
						BuildAppearanceSettings();
						BuildMusicCardSettings();
						break;
					case "Island": _refreshPlacement = BuildPlacementSettings(); break;
					case "Activities": BuildActivitySettings(); break;
					case "MenuBar": BuildMenuBarSettings(); break;
					case "MenuBarIcons": BuildMenuBarIcons(); break;
					case "MenuBarClock": BuildMenuBarClock(); break;
					case "Windowing": BuildWindowingSettings(); break;
					case "Taskbar": BuildTaskbarSettings(() => _refreshPlacement?.Invoke()); break;
					case "Launchpad": BuildLaunchpadSettings(); break;
					case "Notifications": BuildNotificationSettings(); break;
					case "Panels":
						BuildClipboardSettings();
						BuildControlsSettings();
						BuildProxySettings();
						BuildLauncherSettings();
						BuildCallSettings();
						break;
					case "Widgets": BuildWidgetSettings(); break;
					case "Wallpaper": BuildDesktopVisuals(); break;
					case "Online widgets": BuildOnlineWidgets(); break;
					case "Capture center": BuildCaptureCenter(); break;
					case "Gaming":
						BuildGamingSettings();
						BuildHardwareSettings();
						BuildRulesSettings();
						break;
					case "AI agents": _updateAgentPort = BuildAgentSettings(GetOrCreatePanel(name), Current, CompleteSettingsChange); break;
					case "Tools": BuildToolSettings(port => _updateAgentPort?.Invoke(port)); break;
					case "Keys": BuildHotkeySettings(); break;
					case "Advanced":
						BuildAdvancedPage(GetOrCreatePanel(name), Current, Update);
						BuildSettingsTransfer(GetOrCreatePanel(name));
						break;
					case "About": BuildAboutPage(GetOrCreatePanel(name), () => Latest, Update, Context); break;
					default: throw new ArgumentOutOfRangeException(nameof(name));
				}
				return _panels[name];
			}
			finally { _settingsSearchPageId = null; }
		}

		private void BuildGeneralSettings()
		{
			var general = GetOrCreatePanel("General");
			general.Children.Add(CreateSectionHeading("Language"));
			var languages = GlimbarLocalization.GetLanguageOptions();
			general.Children.Add(BuildSettingsSection(BuildComboBoxRow(Labels.Language, languages, Current.Language, choice =>
				{
					Update(current => current with { Language = choice });
					GlimbarLocalization.SetLanguage(choice);
					RefreshSettingsWindow();
				})));

			general.Children.Add(CreateSectionHeading("General"));
			general.Children.Add(BuildSettingsSection(
				BuildStartupToggleRow(Context),
				BuildSettingRow(Labels.AppRulesLink,
					CreateTextButton("Open", () => GoToSetting("Gaming", _appRules)), true),
				BuildSettingRow(Labels.Tour,
					CreateTextButton("Open", () => Context.StartTour?.Invoke()), Context.StartTour != null)));
		}
}
