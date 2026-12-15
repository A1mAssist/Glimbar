using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Platform.Graphics;
using Glimbar.Services.Integrations;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static string GetAppVersion() =>
		Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "0.1";

	private static Grid BuildCrashReportRow()
	{
		Button saveReport = CreateTextButton("Save report");
		var owner = _settingsScrollViewer;
		saveReport.Click += (_, _) =>
		{
			if (saveReport.Tag is DispatcherTimer feedback) StopFeedbackTimer(feedback);
			saveReport.IsEnabled = false;
			saveReport.Content = GlimbarLocalization.Translate("Saving…");
			// Reading, redacting and compressing the logs can take longer than the lifetime of the page.
			RunOnDispatcherAsync(saveReport.Dispatcher, RevealCrashTrail, Complete, "Save report", () => Complete(null));
			void Complete(string? path)
			{
				if (_settingsScrollViewer != owner) return;
				saveReport.IsEnabled = true;
				ShowTemporaryButtonText(saveReport, "Save report", path == null
					? GlimbarLocalization.Translate("Could not save it. Try again.")
					: "✓ " + GlimbarLocalization.Translate("On your Desktop"));
			}
		};
		return BuildSettingRow(Labels.CrashReport, saveReport);
	}

	internal static string? RevealCrashTrail()
	{
		string? text = CrashTrailReader.SaveCrashReport();
		if (text == null)
		{
			return null;
		}
		try
		{
			ShellApplicationLauncher.LaunchWithExplorerFallback(new ProcessStartInfo("explorer.exe", "/select,\"" + text + "\"")
			{
				UseShellExecute = true
			});
		}
		catch (Exception exception)
		{
			AppLogger.Log("Report: could not show it: " + exception.Message);
		}
		return text;
	}

	private static void BuildAboutPage(StackPanel panel)
	{
		string version = GetAppVersion();
		var header = new DockPanel { Margin = new Thickness(0, 18, 0, 4) };
		if (GetWelcomeImage() is { } logo)
		{
			header.Children.Add(new Image { Source = logo, Width = 56, Height = 56, Margin = new Thickness(0, 0, 14, 0) });
		}
		var identity = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
		identity.Children.Add(CreateTextBlock("Glimbar", _primaryTextBrush, 19, FontWeights.SemiBold));
		identity.Children.Add(CreateTextBlock(version, _secondaryTextBrush, 12));
		var copy = CreateTextButton("Copy version");
		copy.Click += (_, _) =>
		{
			try
			{
				Clipboard.SetText("Glimbar " + version);
				ShowTemporaryButtonText(copy, "Copy version", GlimbarLocalization.Translate("Copied"));
			}
			catch (Exception error) when (error is ExternalException or InvalidOperationException)
			{
				ShowTemporaryButtonText(copy, "Copy version", GlimbarLocalization.Translate("The clipboard is busy. Try again."));
			}
		};
		DockPanel.SetDock(copy, Dock.Right);
		header.Children.Add(copy);
		header.Children.Add(identity);
		panel.Children.Add(header);
		RegisterSearchableSettingRow(Labels.Version, header);
	}

	private static void BuildAdvancedPage(StackPanel panel, AppSettings settings, Action<Func<AppSettings, AppSettings>> update)
	{
		string version = GetAppVersion();
		panel.Children.Add(CreateSectionHeading("Diagnostics"));
		panel.Children.Add(BuildSettingsSection(BuildCrashReportRow(), BuildHardwareAccelerationRow(settings, update)));
		panel.Children.Add(CreateSectionHeading("Footprint"));
		var meter = new FootprintMeter();
		FootprintSample? latest = null;
		var copyButton = CreateTextButton("Copy as image");
		ToolTipService.SetShowOnDisabled(copyButton, true);
		Grid footprint = BuildSettingRow(Labels.Footprint, copyButton, true);
		var measurement = (TextBlock)((Panel)footprint.Children[0]).Children[0];
		void BeginMeasurement()
		{
			latest = null;
			if (copyButton.Tag is DispatcherTimer feedback) StopFeedbackTimer(feedback);
			copyButton.Content = GlimbarLocalization.Translate("Copy as image");
			measurement.Text = GlimbarLocalization.Translate("Measuring…");
			copyButton.IsEnabled = false;
			copyButton.ToolTip = GlimbarLocalization.Translate("Copy is available after the first sample.");
			AutomationProperties.SetHelpText(copyButton, (string)copyButton.ToolTip);
			meter.Reset();
		}
		BeginMeasurement();
		copyButton.Click += (_, _) =>
		{
			if (latest is not { } sample)
				return;
			bool copied = FootprintCardRenderer.TryCopyToClipboard(FootprintCardRenderer.RenderPng(version, sample));
			ShowTemporaryButtonText(copyButton, "Copy as image", copied ? "✓ " + GlimbarLocalization.Translate("Copied") : GlimbarLocalization.Translate("The clipboard is busy. Try again."));
		};
		panel.Children.Add(BuildSettingsSection(footprint));
		var timer = new DispatcherTimer { Interval = _footprintRefreshInterval };
		timer.Tick += (_, _) =>
		{
			if (Window.GetWindow(panel)?.WindowState == WindowState.Minimized)
				return;
			var sample = meter.Sample();
			latest = sample;
			measurement.Text = GlimbarLocalization.TranslateFormat("Using {0} MB · {1}% CPU right now", FootprintCardRenderer.FormatMeasurement(sample.MegaBytes), FootprintCardRenderer.FormatMeasurement(sample.CpuPercent));
			if (!copyButton.IsEnabled)
			{
				copyButton.IsEnabled = true;
				copyButton.ToolTip = null;
				AutomationProperties.SetHelpText(copyButton, "");
			}
		};
		panel.IsVisibleChanged += (_, change) =>
		{
			if (change.NewValue is true)
			{
				BeginMeasurement();
				timer.Start();
			}
			else
			{
				timer.Stop();
			}
		};
	}
}
