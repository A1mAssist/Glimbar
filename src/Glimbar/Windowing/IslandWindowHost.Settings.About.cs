using System;
using System.Threading;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Platform.Graphics;
using Glimbar.Services.Integrations;
using Glimbar.Services.Updates;
using Velopack;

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

	private static void BuildAboutPage(StackPanel panel, SettingsContext context)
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
		panel.Children.Add(CreateSectionHeading("Updates"));
		panel.Children.Add(BuildSettingsSection(BuildUpdateRow(context)));
	}

	private static Grid BuildUpdateRow(SettingsContext context)
	{
		TextBlock status = CreateTextBlock("", _secondaryTextBrush, 12.0);
		status.Margin = new Thickness(0.0, 3.0, 0.0, 0.0);
		Button action = CreateTextButton("Check for updates");
		Dispatcher dispatcher = action.Dispatcher;
		UpdateInfo? available = null;
		bool managed = GlimbarUpdateService.IsManagedCopy;
		VelopackAsset? downloaded = managed ? GlimbarUpdateService.PendingRestart : null;
		bool busy = false;

		void SetAction(string label, bool enabled)
		{
			action.Content = GlimbarLocalization.Translate(label);
			action.IsEnabled = enabled;
		}

		void OnUi(Action update)
		{
			if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
			dispatcher.BeginInvoke((Action)update);
		}

		void ShowReady(VelopackAsset release)
		{
			downloaded = release;
			status.Text = GlimbarLocalization.TranslateFormat("Glimbar {0} is ready. Restart to finish updating.", release.Version.ToString());
			SetAction("Restart and update", true);
		}

		void Check()
		{
			if (busy) return;
			busy = true;
			SetAction("Checking…", false);
			status.Text = GlimbarLocalization.Translate("Checking GitHub Releases for updates…");
			RunOnDispatcherAsync(dispatcher, () => GlimbarUpdateService.CheckForUpdatesAsync().GetAwaiter().GetResult(), update =>
			{
				busy = false;
				if (update is null)
				{
					if (downloaded is not null) ShowReady(downloaded);
					else
					{
						status.Text = GlimbarLocalization.Translate("Glimbar is up to date.");
						SetAction("Check again", true);
					}
					return;
				}
				available = update;
				if (downloaded is not null && downloaded.Version >= update.TargetFullRelease.Version)
				{
					ShowReady(downloaded);
					return;
				}
				status.Text = GlimbarLocalization.TranslateFormat("Glimbar {0} is available.", update.TargetFullRelease.Version.ToString());
				SetAction("Download update", true);
			}, "Update check", () =>
			{
				busy = false;
				if (downloaded is not null) ShowReady(downloaded);
				else
				{
					status.Text = GlimbarLocalization.Translate("Could not check for updates. Check your connection and try again.");
					SetAction("Check again", true);
				}
			});
		}

		void Download()
		{
			if (busy || available is null) return;
			UpdateInfo target = available;
			string version = target.TargetFullRelease.Version.ToString();
			int lastPercent = -1;
			busy = true;
			SetAction("Downloading…", false);
			status.Text = GlimbarLocalization.TranslateFormat("Downloading Glimbar {0}…", version);
			RunOnDispatcherAsync(dispatcher, () =>
			{
				GlimbarUpdateService.DownloadAsync(target, percent =>
				{
					percent = Math.Clamp(percent, 0, 100);
					if (percent == lastPercent) return;
					lastPercent = percent;
					OnUi(() =>
					{
						if (!busy) return;
						status.Text = GlimbarLocalization.TranslateFormat("Downloading Glimbar {0}… {1}%", version, percent);
					});
				}, CancellationToken.None).GetAwaiter().GetResult();
				return target.TargetFullRelease;
			}, release =>
			{
				busy = false;
				ShowReady(release);
			}, "Update download", () =>
			{
				busy = false;
				status.Text = GlimbarLocalization.Translate("Could not download the update. Check your connection and try again.");
				SetAction("Download update", true);
			});
		}

		void Restart()
		{
			if (busy || downloaded is null) return;
			if (context.RequestUpdateRestart is not { } requestRestart)
			{
				status.Text = GlimbarLocalization.Translate("Could not start the update. Try again.");
				return;
			}
			busy = true;
			SetAction("Restarting…", false);
			status.Text = GlimbarLocalization.TranslateFormat("Restarting to install Glimbar {0}…", downloaded.Version.ToString());
			GlimbarUpdateService.RequestRestart(downloaded);
			requestRestart();
		}

		action.Click += (_, _) =>
		{
			if (downloaded is not null) Restart();
			else if (available is not null) Download();
			else Check();
		};
		if (!managed)
		{
			status.Text = GlimbarLocalization.Translate("Updates are available in the installed or portable Glimbar package.");
			action.Visibility = Visibility.Collapsed;
		}
		else if (downloaded is not null)
		{
			ShowReady(downloaded);
		}
		else
		{
			status.Text = GlimbarLocalization.Translate("Updates come from GitHub Releases.");
			SetAction("Check for updates", true);
		}
		return BuildSettingRow(Labels.Updates, action, managed, status);
	}

	private static void BuildAdvancedPage(StackPanel panel, AppSettings settings, Action<Func<AppSettings, AppSettings>> update)
	{
		panel.Children.Add(CreateSectionHeading("Diagnostics"));
		panel.Children.Add(BuildSettingsSection(BuildCrashReportRow(), BuildHardwareAccelerationRow(settings, update)));
	}
}
