using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Glimbar.App;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	public sealed class CustomAgentSettings
	{
		internal required SettingsWindowService Owner;

		public required StackPanel AgentRowsPanel;
		public required IReadOnlyList<string> AgentNames;
		public int NotifyPort;
		public required Action<Func<AppSettings, AppSettings>> UpdateSettings;
		public required Action EnableConnectedAgents;
		public required TextBox AgentNameBox;
		public required TextBlock NameErrorLabel;
		public required Button AddButton;

		internal void RebuildAgentRows(string? expandedAgent = null) =>
			Owner.RebuildSearchableRows(AgentRowsPanel, AgentNameBox, () => PopulateAgentRows(expandedAgent));

		private void PopulateAgentRows(string? expandedAgent)
		{
			foreach (string name in AgentNames)
			{
				AgentRowsPanel.Children.Add(Owner.BuildAgentInstructionsRow(name, NotifyPort, name == expandedAgent,
					() => RemoveAgent(name), EnableConnectedAgents));
			}
			if (AgentNames.Count == 0)
			{
				AgentRowsPanel.Children.Add(new TextBlock
				{
					Text = GlimbarLocalization.Translate("None yet."),
					Foreground = Owner._secondaryTextBrush,
					FontFamily = Owner._bodyFontFamily,
					FontSize = 12.0,
					Margin = new Thickness(0.0, 12.0, 0.0, 12.0)
				});
			}
		}

		private void RemoveAgent(string name)
		{
			IReadOnlyList<string> Remove(IReadOnlyList<string> names) => names.Where(agent => agent != name).ToList().AsReadOnly();
			AgentNames = Remove(AgentNames);
			UpdateSettings(settings => settings with { CustomAgents = Remove(settings.CustomAgents) });
			RebuildAgentRows(expandedAgent: null);
		}

		internal void AddCustomAgent()
		{
			string name = AgentNameBox.Text.Trim();
			if (name.Length == 0)
				return;

			NameErrorLabel.Text = GetNameError(name);
			if (NameErrorLabel.Text.Length > 0)
				return;

			IReadOnlyList<string> Add(IReadOnlyList<string> names) => names.Count >= AgentNotifier.MaxNameCount || AgentNotifier.FindName(names, name) != null
				? names : Array.AsReadOnly<string>([.. names, name]);
			AgentNames = Add(AgentNames);
			UpdateSettings(settings => settings with { CustomAgents = Add(settings.CustomAgents) });
			EnableConnectedAgents();
			AgentNameBox.Text = "";
			Owner.ShowSaveButtonConfirmation(AddButton, "Added");
			RebuildAgentRows(name);
		}

		private string GetNameError(string name)
		{
			if (!AgentNotifier.IsValidName(name))
				return GlimbarLocalization.TranslateFormat("Up to {0} letters, digits, spaces, dots and dashes.", AgentNotifier.MaxNameLength);
			if (AgentNotifier.FindName(AgentNames, name) is not null)
				return GlimbarLocalization.Translate("There is one by that name already.");
			return AgentNames.Count >= AgentNotifier.MaxNameCount ? GlimbarLocalization.TranslateFormat("{0} is the most.", AgentNotifier.MaxNameCount) : "";
		}

		internal void OnAgentNameChanged(object sender, TextChangedEventArgs e)
		{
			Owner.SetSaveButtonEnabled(AddButton, AgentNameBox.Text.Trim().Length > 0);
			NameErrorLabel.Text = "";
		}

		internal void OnAgentNameKeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Return)
				AddCustomAgent();
		}

		internal void OnAddAgentClick(object sender, RoutedEventArgs e) => AddCustomAgent();
	}
}
