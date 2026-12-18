using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Glimbar.App;
using Glimbar.Core.Agents;
using Glimbar.Shell.Taskbar;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private sealed class ToggleGroup
	{
		public required List<FrameworkElement> DependentControls;

		public required Action<Func<AppSettings, AppSettings>> UpdateSettings;

		internal void SetEnabled(bool enabled)
		{
			foreach (FrameworkElement item in DependentControls)
			{
				item.IsEnabled = enabled;
				item.Opacity = (enabled ? 1.0 : 0.45);
			}
		}
	}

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

	private Action<int> BuildAgentSettings(StackPanel panel, AppSettings settings, Action<Func<AppSettings, AppSettings>> updateSettings)
	{
		var toggleGroup = new ToggleGroup
		{
			UpdateSettings = updateSettings,
			DependentControls = []
		};
		panel.Children.Add(CreateSectionHeading("On the island"));
		Grid showAgents = BuildToggleRow(Labels.ShowAgents, settings.AgentsEnabled, (bool agentsEnabled) =>
		{
			toggleGroup.UpdateSettings(current => current with { AgentsEnabled = agentsEnabled });
			toggleGroup.SetEnabled(agentsEnabled);
			return agentsEnabled;
		});
		TextBlock agentsDependencyNote = AddRowNote(showAgents,
			"Turn on Show AI agents to connect agents below.", !settings.AgentsEnabled);
		var agentsSwitch = showAgents.Children.OfType<ToggleSwitch>().First();
		agentsSwitch.Toggled += enabled =>
			agentsDependencyNote.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
		Grid notifyDone = BuildToggleRow(Labels.AgentNotifications, settings.AgentsNotifyDone, (bool notifyOnCompletion) =>
		{
			toggleGroup.UpdateSettings(current => current with { AgentsNotifyDone = notifyOnCompletion });
			return notifyOnCompletion;
		});
		panel.Children.Add(BuildSettingsSection(showAgents, notifyDone));
		panel.Children.Add(CreateSectionHeading("Agents"));

		void EnableConnectedAgents()
		{
			if (agentsSwitch.IsOn)
				return;
			agentsSwitch.SetChecked(true, true);
			toggleGroup.UpdateSettings(current => current with { AgentsEnabled = true });
			toggleGroup.SetEnabled(true);
		}

		Grid[] cards =
		[
			BuildAgentConnectionCard(AgentKind.Claude, Labels.ClaudeCode, settings.NotifyPort, EnableConnectedAgents),
			BuildAgentConnectionCard(AgentKind.Codex, Labels.Codex, settings.NotifyPort, EnableConnectedAgents),
			BuildAgentConnectionCard(AgentKind.Antigravity, Labels.Antigravity, settings.NotifyPort, EnableConnectedAgents),
			BuildAgentConnectionCard(AgentKind.Gemini, Labels.Gemini, settings.NotifyPort, EnableConnectedAgents),
			BuildAgentConnectionCard(AgentKind.Copilot, Labels.Copilot, settings.NotifyPort, EnableConnectedAgents),
			BuildAgentConnectionCard(AgentKind.OhMyPi, Labels.OhMyPi, settings.NotifyPort, EnableConnectedAgents),
			BuildAgentConnectionCard(AgentKind.Pi, Labels.Pi, settings.NotifyPort, EnableConnectedAgents),
			BuildAgentConnectionCard(AgentKind.Kiki, Labels.Kiki, settings.NotifyPort, EnableConnectedAgents),
			BuildAgentConnectionCard(AgentKind.KimiCode, Labels.KimiCode, settings.NotifyPort, EnableConnectedAgents),
			BuildAgentConnectionCard(AgentKind.QwenCode, Labels.QwenCode, settings.NotifyPort, EnableConnectedAgents),
			BuildAgentConnectionCard(AgentKind.DeepSeekHarness, Labels.DeepSeekHarness, settings.NotifyPort, EnableConnectedAgents),
			BuildAgentConnectionCard(AgentKind.OpenCode, Labels.OpenCode, settings.NotifyPort, EnableConnectedAgents),
			BuildAgentConnectionCard(AgentKind.ZCode, Labels.ZCode, settings.NotifyPort, EnableConnectedAgents)
		];
		panel.Children.Add(BuildSettingsSection(cards));
		toggleGroup.DependentControls.Add(notifyDone);
		toggleGroup.DependentControls.AddRange(cards);
		toggleGroup.SetEnabled(settings.AgentsEnabled);
		panel.Children.Add(CreateGuidanceList(new Thickness(0.0, 10.0, 0.0, 0.0),
			"Connect writes only Glimbar's entries into the agent's file, after keeping a backup beside it (.glimbar-backup). Disconnect removes exactly those entries.",
			"Hooks report to Glimbar on this PC (127.0.0.1); nothing about your agents leaves it."));
		var custom = BuildCustomAgentSettings(panel, settings, toggleGroup.UpdateSettings, EnableConnectedAgents);
		return port =>
		{
			custom.NotifyPort = port;
			custom.RebuildAgentRows();
		};
	}

	private Grid BuildAgentConnectionCard(AgentKind kind, SettingText setting, int port, Action onAction)
	{
		var connectionCard = new AgentConnectionCard
		{
			Owner = this,
			Kind = kind,
			NotifyPort = port,
			OnConnected = onAction,
			ConnectionStatusLabel = CreateTextBlock("", _secondaryTextBrush, 11.5),
			ConnectionButton = CreateTextButton("Connect")
		};
		connectionCard.ConnectionStatusLabel.Margin = new Thickness(10.0, 0.0, 0.0, 0.0);
		connectionCard.ConnectionStatusLabel.MaxWidth = 230.0;
		connectionCard.ConnectionStatusLabel.VerticalAlignment = VerticalAlignment.Center;
		connectionCard.ConnectionButton.Click += (_, _) =>
		{
			int notifyPort = _pushedSettings?.NotifyPort ?? connectionCard.NotifyPort;
			connectionCard.ConnectionButton.IsEnabled = false;
			RunOnDispatcherAsync(connectionCard.ConnectionStatusLabel.Dispatcher, () =>
			{
				bool wasConnected = AgentHookConfigurator.HasConfiguredHooks(connectionCard.Kind);
				bool succeeded;
				string message;
				if (wasConnected)
				{
					(succeeded, message) = AgentHookConfigurator.RemoveHooks(connectionCard.Kind);
				}
				else
				{
					(succeeded, message) = AgentHookConfigurator.InstallHooks(connectionCard.Kind, notifyPort);
				}
				return (Connected: wasConnected, Ok: succeeded, Message: message, Now: AgentHookConfigurator.HasConfiguredHooks(connectionCard.Kind), Present: AgentHookConfigurator.HasAgentConfigDirectory(connectionCard.Kind));
			}, ((bool Connected, bool Ok, string Message, bool Now, bool Present) done) =>
			{
				connectionCard.UpdateConnectionStatus(done.Now, done.Present);
				if (!done.Ok)
				{
					connectionCard.ConnectionStatusLabel.Text = GlimbarLocalization.Translate(done.Message);
				}
				else if (!done.Connected)
				{
					connectionCard.OnConnected();
					if (connectionCard.Kind == AgentKind.Codex)
					{
						ShowBlockingMessageDialog("One more step in Codex", "Codex only runs hooks you have trusted.\n\n1. Open Codex, or start a new session.\n2. When it says \"Hooks need review\", choose \"Trust all and continue\". Missed it? Type /hooks in Codex and press T.\n3. Give Codex a task: the island shows what it is doing.\n\nCodex asks again whenever Glimbar's hooks change, for example after an update.", "Got it", "");
					}
				}
			}, "Agent hooks", () =>
			{
				connectionCard.ConnectionButton.IsEnabled = true;
			});
		};
		connectionCard.ConnectionButton.IsEnabled = false;
		connectionCard.ConnectionStatusLabel.Text = GlimbarLocalization.Translate("Checking…");
		connectionCard.ConnectionButton.Loaded += CheckConnectionOnce;
		void CheckConnectionOnce(object sender, RoutedEventArgs args)
		{
			connectionCard.ConnectionButton.Loaded -= CheckConnectionOnce;
			connectionCard.RefreshConnectionStatus();
		}
		StackPanel stackPanel = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			VerticalAlignment = VerticalAlignment.Center
		};
		stackPanel.Children.Add(connectionCard.ConnectionButton);
		stackPanel.Children.Add(connectionCard.ConnectionStatusLabel);
		return BuildSettingRow(AgentConnectionText(connectionCard.Kind, setting), stackPanel);
	}

	private CustomAgentSettings BuildCustomAgentSettings(StackPanel panel, AppSettings settings, Action<Func<AppSettings, AppSettings>> updateSettings, Action onChanged)
	{
		var agentSettings = new CustomAgentSettings
		{
			Owner = this,
			UpdateSettings = updateSettings,
			EnableConnectedAgents = onChanged,
			AgentRowsPanel = new StackPanel(),
			AgentNames = settings.CustomAgents,
			NotifyPort = settings.NotifyPort,
			AgentNameBox = CreateTextBox("", 220.0),
			NameErrorLabel = CreateTextBlock("", _accentBrush, 11.5),
			AddButton = CreateSaveButton("Add")
		};
		panel.Children.Add(CreateSectionHeading("Your own agents"));
		TextBlock textBlock = CreateTextBlock("A harness or a script of your own: add it by name, paste its lines into it, and it shows on the island like Claude Code does. Only the names here are heard.", _secondaryTextBrush, 11.5);
		textBlock.Margin = new Thickness(0.0, 0.0, 0.0, 10.0);
		panel.Children.Add(textBlock);
		agentSettings.AgentNameBox.MaxLength = AgentNotifier.MaxNameLength;
		agentSettings.NameErrorLabel.Margin = new Thickness(0.0, 4.0, 0.0, 0.0);
		agentSettings.AgentNameBox.TextChanged += agentSettings.OnAgentNameChanged;
		agentSettings.AgentNameBox.KeyDown += agentSettings.OnAgentNameKeyDown;
		agentSettings.AddButton.Click += agentSettings.OnAddAgentClick;
		RegisterDeferredAction(agentSettings.AddCustomAgent);
		Grid grid = BuildSettingRow(Labels.AddAnAgent, new StackPanel
		{
			Children =
			{
				BuildInlineEditorWithSave(agentSettings.AgentNameBox, agentSettings.AddButton),
				agentSettings.NameErrorLabel
			}
		}, true);
		agentSettings.RebuildAgentRows((string?)null);
		panel.Children.Add(BuildSettingsSection(grid, agentSettings.AgentRowsPanel));
		return agentSettings;
	}

	private StackPanel BuildAgentInstructionsRow(string agentId, int port, bool showInstallStep, Action onCopy, Action onTest)
	{
		TextBlock testStatus = CreateTextBlock("", _secondaryTextBrush, 11.5);
		testStatus.Margin = new Thickness(0.0, 4.0, 0.0, 0.0);
		testStatus.TextAlignment = TextAlignment.Right;
		StackPanel instructions = CreateAgentInstructionsBox(agentId, port);
		instructions.Visibility = ((!showInstallStep) ? Visibility.Collapsed : Visibility.Visible);
		Button setupButton = CreateTextButton(showInstallStep ? "Hide setup" : "Setup");
		setupButton.Click += (_, _) =>
		{
			bool showInstructions = instructions.Visibility != Visibility.Visible;
			instructions.Visibility = ((!showInstructions) ? Visibility.Collapsed : Visibility.Visible);
			setupButton.Content = GlimbarLocalization.Translate(showInstructions ? "Hide setup" : "Setup");
		};
		Button testButton = CreateTextButton("Test", () =>
		{
			onTest();
			testStatus.Text = GlimbarLocalization.Translate("Look at the island…");
			_ = SendTestNotification(agentId, port, testStatus);
		});
		Button removeButton = CreateTextButton("Remove", onCopy);
		Thickness margin = (removeButton.Margin = new Thickness(6.0, 0.0, 0.0, 0.0));
		testButton.Margin = margin;
		StackPanel element = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			HorizontalAlignment = HorizontalAlignment.Right,
			Children =
			{
				setupButton,
				testButton,
				removeButton
			}
		};
		Grid agentRow = BuildSettingRow(CustomAgentText(agentId, port), new StackPanel
		{
			Children =
			{
				element,
				testStatus
			}
		}, true);
		return new StackPanel
		{
			Children =
			{
				agentRow,
				instructions
			}
		};
	}

	private StackPanel CreateAgentInstructionsBox(string agentId, int port)
	{
		string instructionsText = AgentNotifier.BuildInstructions(agentId, port);
		TextBox textBox = CreateTextBox(instructionsText, double.NaN);
		textBox.FontFamily = _monoFontFamily;
		textBox.FontSize = 11.0;
		textBox.IsReadOnly = true;
		ApplyTextContextMenu(textBox);
		textBox.TextWrapping = TextWrapping.NoWrap;
		textBox.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
		textBox.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
		textBox.HorizontalAlignment = HorizontalAlignment.Stretch;
		TextBlock copyStatus = CreateTextBlock("", _secondaryTextBrush, 11.5);
		copyStatus.Margin = new Thickness(10.0, 0.0, 0.0, 0.0);
		copyStatus.VerticalAlignment = VerticalAlignment.Center;
		Button element = CreateTextButton("Copy", () =>
		{
			try
			{
				Clipboard.SetText(instructionsText);
				copyStatus.Text = GlimbarLocalization.Translate("Copied. Paste it into your agent.");
			}
			catch (Exception exception) when (exception is ExternalException or InvalidOperationException)
			{
				copyStatus.Text = GlimbarLocalization.Translate("Couldn't reach the clipboard. Try again.");
			}
		});
		TextBlock textBlock = CreateTextBlock("Run a line from your agent at each moment, or press Test to see how it will look.", _secondaryTextBrush, 11.5);
		textBlock.Margin = new Thickness(0.0, 0.0, 0.0, 6.0);
		StackPanel copyPanel = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Margin = new Thickness(0.0, 8.0, 0.0, 0.0),
			Children =
			{
				element,
				copyStatus
			}
		};
		return new StackPanel
		{
			Margin = new Thickness(0.0, 0.0, 0.0, 14.0),
			Children =
			{
				textBlock,
				textBox,
				copyPanel
			}
		};
	}

	private async Task SendTestNotification(string agentId, int port, TextBlock statusLabel)
	{
		string text = AgentNotifier.BuildNotifyUrl(agentId, port) + "&session=test";
		try
		{
			bool accepted = false;
			for (int attempt = 0; attempt < 5; attempt++)
			{
				if (accepted)
				{
					break;
				}
				await Task.Delay(400);
				using HttpResponseMessage workingResponse = await _httpClient.PostAsync(text + "&event=working&detail=" + Uri.EscapeDataString(GlimbarLocalization.Translate("Testing the connection")), new StringContent(""));
				workingResponse.EnsureSuccessStatusCode();
				accepted = workingResponse.StatusCode == HttpStatusCode.Accepted;
			}
			if (!accepted)
			{
				await statusLabel.Dispatcher.InvokeAsync(() => statusLabel.Text = GlimbarLocalization.Translate("The island isn't listening for this name. Is Show AI agents on?"));
				return;
			}
			await Task.Delay(TimeSpan.FromSeconds(4L));
			using HttpResponseMessage doneResponse = await _httpClient.PostAsync(text + "&event=done", new StringContent(""));
			doneResponse.EnsureSuccessStatusCode();
			await statusLabel.Dispatcher.InvokeAsync(() => statusLabel.Text = GlimbarLocalization.Translate("Sent: it showed as working, then done."));
		}
		catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
		{
			AppLogger.Log("Custom agent test: " + exception.Message);
			await statusLabel.Dispatcher.InvokeAsync(() => statusLabel.Text = GlimbarLocalization.Translate("The island didn't answer. Is the notify endpoint's port in use?"));
		}
	}
}
