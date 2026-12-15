using System;
using Glimbar.Core.Widgets.Data;
using Glimbar.Windowing;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private const int DemoWindowDelayMs = 1500;

	private void RunDemoScenario()
	{
		string? mode = DemoMode;
		switch (mode)
		{
			case null:
			case "strip": // Window placement handles the game strip on each frame.
				return;
			case "tour":
				PlayDemoHudTour();
				return;
			case "settings":
			case string name when name.StartsWith("settings@", StringComparison.Ordinal):
				var (target, delayMs) = ParseDemoSettings(mode, Environment.GetEnvironmentVariable("GLIMBAR_DEMO_PAGE"));
				ScheduleDemoSettings(target, delayMs);
				return;
			case "spotlight":
				PostDemoActionAfterDelay(DemoWindowDelayMs, StartOnboardingTour);
				return;
			case "reminder":
				RunAfterDelay(DemoWindowDelayMs, () => ShowNewReminderInput("Call the framer about the prints"));
				return;
			case "chat":
			case "chat-popups":
				PlayDemoChatSequence(openDrawer: mode == "chat");
				return;
			case "chat-look":
				PlayDemoChatSequence(openDrawer: true);
				ScheduleDemoSettings(("Streaming", "Stream chat"), 3000);
				return;
			case "customagent":
				PostDemoActionAfterDelay(800, EnableDemoAgent);
				return;
			case "desktopwidgets":
				PostDemoActionAfterDelay(DemoWindowDelayMs, ShowDemoDesktopWidgets);
				return;
			case "newreminder":
				PostDemoActionAfterDelay(DemoWindowDelayMs, () => ShowNewReminderInput("Call the dentist"));
				return;
			case "reminderfire":
				PostDemoActionAfterDelay(DemoWindowDelayMs, () =>
					AddReminder(new Reminder("", "Stand-up with the design team", DateTimeOffset.Now.AddSeconds(3))));
				return;
		}

		if (GetDemoCardPanel(mode) is { } panel)
			RunDemoCard(mode, panel);
		else
			ShowDemoHud(GetDemoHudKind(mode));
	}

	// Some demos enqueue a second UI action after the timer callback, behind pending input.
	private void PostDemoActionAfterDelay(int delayMs, Action action) =>
		RunAfterDelay(delayMs, () => PostToMainThread(action));

	internal static ((string Page, string Section)? Target, int DelayMs) ParseDemoSettings(string mode, string? page)
	{
		if (mode == "settings")
			return (string.IsNullOrEmpty(page) ? null : (page, page), DemoWindowDelayMs);

		// settings@page@section_name[@seconds] takes precedence over GLIMBAR_DEMO_PAGE.
		string[] parts = mode.Split('@');
		(string, string)? target = parts.Length >= 3 ? (parts[1], parts[2].Replace('_', ' ')) : null;
		int delayMs = parts.Length >= 4 && int.TryParse(parts[3], out int seconds)
			? seconds * 1000
			: DemoWindowDelayMs;
		return (target, delayMs);
	}

	private void ScheduleDemoSettings((string Page, string Section)? target, int delayMs)
	{
		if (target.HasValue)
			IslandWindowHost.PendingSettingsTarget = target;
		RunAfterDelay(delayMs, OpenSettingsWindow);
	}

	private void EnableDemoAgent()
	{
		var previous = _settings;
		_settings = previous with { AgentsEnabled = true, CustomAgents = ["Scout"] };
		ApplySettings(_settings, previous);
	}

	private void ShowDemoDesktopWidgets()
	{
		IslandWindowHost.UseWpfTopmostForWidgets = true;
		_settings = _settings with
		{
			DesktopWidgets = [new DesktopWidget("Clock", 160, 330), new DesktopWidget("Battery", 760, 330)]
		};
		RestoreDesktopWidgets();
	}
}
