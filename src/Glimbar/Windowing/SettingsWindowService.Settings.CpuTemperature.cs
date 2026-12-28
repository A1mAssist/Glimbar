using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Glimbar.Platform.Windows;
using static Glimbar.Platform.Windows.CpuTemperatureStatus;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private Grid BuildCpuTemperatureRow()
	{
		var monitor = Context.CpuTemperature;
		var status = CreateTextBlock("", _secondaryTextBrush, 12);
		AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
		var controls = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
		string mode = Current.CpuTemperatureMode;
		bool changing = false;
		Action<string>? apply = null;
		var choices = BuildOptionButtons([("off", "Off"), ("prompt", "Ask each time"), ("automatic", "Automatic")],
			mode, choice => { if (!changing && choice != mode) apply?.Invoke(choice); });
		var install = CreateTextButton("Install PawnIO…", () => OpenUrl("https://pawnio.eu/"));
		var retry = CreateTextButton("Try again");
		controls.Children.Add(choices);
		controls.Children.Add(install);
		controls.Children.Add(retry);
		var row = BuildSettingRow(Labels.CpuTemperature.Title, "", controls, feedback: status);
		apply = Change;
		retry.Click += (_, _) => Change(mode);
		Window? owner = null;
		row.IsVisibleChanged += (_, _) =>
		{
			if (monitor != null)
			{
				if (row.IsVisible) monitor.StatusChanged += StatusChanged;
				else monitor.StatusChanged -= StatusChanged;
			}
			if (owner != null) owner.Activated -= Activated;
			owner = row.IsVisible ? Window.GetWindow(row) : null;
			if (owner != null) owner.Activated += Activated;
			Refresh();
		};
		Refresh();
		return row;

		void Activated(object? sender, EventArgs args) => Refresh();
		void StatusChanged() => row.Dispatcher.InvokeAsync(() =>
		{
			if (row.IsVisible && !changing) Refresh();
		});

		void Refresh(CpuTemperatureStatus? result = null)
		{
			bool installed = monitor?.DriverInstalled() == true;
			var state = result ?? monitor?.Status ?? Off;
			if (!installed && state != Starting) state = MissingDriver;
			controls.IsEnabled = !changing && state != Starting;
			choices.Visibility = installed || mode != "off" ? Visibility.Visible : Visibility.Collapsed;
			install.Visibility = installed ? Visibility.Collapsed : Visibility.Visible;
			retry.Visibility = installed && mode != "off" && state is not (Ready or Starting) ? Visibility.Visible : Visibility.Collapsed;
			string message = state switch
			{
				MissingDriver => "Install the official PawnIO driver, then return here to enable temperature readings.",
				Starting => "Waiting for Windows…",
				Ready => "Connected to PawnIO.",
				Canceled => "Permission canceled. Your setting hasn't changed.",
				NeedsAdmin => "Use a Windows administrator account and approve with the same account.",
				NeedsSetup => "The helper task is unavailable. Try again to set it up.",
				NoSensor => "No supported CPU temperature sensor reported a reading.",
				Failed when monitor?.RetryPending == true => "Helper disconnected. Glimbar will retry when a temperature reading is needed.",
				Failed => "Couldn't read the CPU temperature. Check PawnIO and try again.",
				_ => Labels.CpuTemperature.Description
			};
			status.Text = GlimbarLocalization.Translate(message);
		}

		async void Change(string choice)
		{
			if (monitor == null || changing) return;
			changing = true;
			Refresh(Starting);
			var result = await monitor.ChangeAsync(mode, choice);
			if (result.Applied && mode != choice)
			{
				mode = choice;
				CompleteSettingsChange(settings => settings with { CpuTemperatureMode = choice });
			}
			else SelectToggleByTag(choices, mode);
			changing = false;
			Refresh(result.Status);
		}
	}
}
