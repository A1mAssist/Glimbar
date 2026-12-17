using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Glimbar.Services.Integrations;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed partial class GeneralSettingsPage
	{
		private void BuildToolSettings(Action<int> updateAgentPort)
		{
			var tools = GetOrCreatePanel("Tools");
			tools.Children.Add(CreateSectionHeading("Video and photo"));
			tools.Children.Add(BuildSettingsSection(
				BuildTextFieldRow(Labels.ExportFolders,
					Current.ExportFolders.Replace("\n", "; "), value => Update(current => current with { ExportFolders = value.Replace(";", "\n") }), 260, "Save"),
				BuildToggleRow(Labels.NightLightWarning,
					Current.ColorWorkWarning, Toggle((state, enabled) => state with { ColorWorkWarning = enabled })),
				BuildToggleRow(Labels.MediaInfoOnDrop,
					Current.MediaInfoOnDrop, Toggle((state, enabled) => state with { MediaInfoOnDrop = enabled }))));
			tools.Children.Add(CreateTextBlock("The colour picker is on Ctrl+Alt+C; change the shortcut under Keys.", _secondaryTextBrush, 11.5));

			tools.Children.Add(CreateSectionHeading("File search"));
			tools.Children.Add(BuildSettingsSection(
				BuildToggleRow(Labels.EverythingSearch,
					Current.EverythingSearch, Toggle((state, enabled) => state with { EverythingSearch = enabled }))));

			tools = GetOrCreatePanel("Tools");
			tools.Children.Add(CreateSectionHeading("Scripts and builds"));
			static string Examples(int port) => string.Join(Environment.NewLine,
				$"curl \"http://127.0.0.1:{port}/notify?title=Build&body=failed\"",
				$"curl \"http://127.0.0.1:{port}/tile?id=ci&title=main&value=passing&state=ok\"",
				"Glimbar.exe --tile ci main passing",
				@"Glimbar.exe --shelf C:\renders\final.mp4");
			var examples = CreateReadOnlyTextBox(Examples(Current.NotifyPort));
			tools.Children.Add(BuildSettingsSection(
				BuildToggleRow(Labels.NotifyEndpoint,
					Current.NotifyEndpoint, Toggle((state, enabled) => state with { NotifyEndpoint = enabled })),
				BuildNumberFieldRow(Labels.NotifyPort, Current.NotifyPort, 1024, 65535,
					port =>
					{
						Update(current => current with { NotifyPort = port });
						((TextBox)examples.Child).Text = Examples(port);
						updateAgentPort(port);
					})));
			tools.Children.Add(examples);
		}

		private void BuildRulesSettings()
		{
			var gaming = GetOrCreatePanel("Gaming");
			gaming.Children.Add(CreateSectionHeading("Per-app rules"));
			_appRules.Child = BuildAppRulesEditor(() => Latest.AppRules, rules => Update(current => current with { AppRules = rules }));
			gaming.Children.Add(_appRules);
			RegisterSearchableSettingRow(Labels.PerAppRules, _appRules);

		}

		private void BuildHotkeySettings()
		{
			var keys = GetOrCreatePanel("Keys");
			keys.Children.Add(CreateSectionHeading("Hotkeys"));
			var instructions = CreateTextBlock(
				"Click a box or press Enter or Space to start. Press the combination, then Save or Enter. Backspace clears it. Esc cancels. A shortcut used by another app or another Glimbar action is not registered, and that row says why. Launcher slots have no shortcut until you set one, and theirs work in fullscreen games too. If your keyboard types characters with AltGr and a digit, avoid Ctrl+Alt with a digit.",
				_secondaryTextBrush, 11.5);
			instructions.Margin = new Thickness(0, 0, 0, 10);
			keys.Children.Add(instructions);
			IReadOnlyDictionary<string, HotkeyRegistrationResult>? registrations = Context.HotkeyRegistrations?.Invoke();
			UIElement[] rows = IslandActionCatalog.HotkeyActions.Select(action =>
			{
				HotkeyRegistrationState state = registrations != null
					&& registrations.TryGetValue(action.Key, out HotkeyRegistrationResult? registration)
					&& registration is not null
					? registration.State
					: HotkeyRegistrationState.Unset;
				return BuildHotkeyEditorRow(action.Key, action.Label,
					Current.Hotkeys.FirstOrDefault(binding => binding.Action == action.Key)?.Gesture ?? "",
					state,
					gesture => Update(current => current with { Hotkeys = UpsertHotkeyBinding(current.Hotkeys, action.Key, gesture) }));
			}).ToArray();
			keys.Children.Add(BuildSettingsSection(rows));
		}
	}
}
