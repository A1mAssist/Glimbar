using System;
using System.Windows.Controls;
using Glimbar.Core.Agents;
using Glimbar.Shell.Taskbar;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private sealed class AgentConnectionCard
	{
		internal required SettingsWindowService Owner;

		public required Button ConnectionButton;

		public required TextBlock ConnectionStatusLabel;

		public AgentKind Kind;

		public int NotifyPort;

		public required Action OnConnected;

		internal void UpdateConnectionStatus(bool connected, bool configDirectoryPresent)
		{
			ConnectionButton.Content = GlimbarLocalization.Translate(connected ? "Disconnect" : "Connect");
			ConnectionButton.IsEnabled = true;
			string status = connected ? "Connected" : configDirectoryPresent ? "Not connected" : "Not found on this PC";
			ConnectionStatusLabel.Text = GlimbarLocalization.Translate(status);
		}

		internal void RefreshConnectionStatus()
		{
			Owner.RunOnDispatcherAsync(ConnectionStatusLabel.Dispatcher,
				() => (Connected: AgentHookConfigurator.HasConfiguredHooks(Kind), Present: AgentHookConfigurator.HasAgentConfigDirectory(Kind)),
				status => UpdateConnectionStatus(status.Connected, status.Present),
				"Agent hooks", () => ConnectionButton.IsEnabled = true);
		}
	}
}
