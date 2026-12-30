using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Updates;
using Glimbar.Platform.Graphics;
using Glimbar.Services.Integrations;
using Glimbar.Services.Updates;
using Velopack;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private const string AboutRepositoryUrl = "https://github.com/A1mAssist/Glimbar";

	private string GetAppVersion() =>
		Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "0.1";

	private Grid BuildCrashReportRow()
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

	internal string? RevealCrashTrail()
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

	private void BuildAboutPage(StackPanel panel, Func<AppSettings> currentSettings,
		Action<Func<AppSettings, AppSettings>> updateSettings, SettingsContext context)
	{
		string version = GetAppVersion();
		bool managed = GlimbarUpdateService.IsManagedCopy;
		AppSettings settings = currentSettings();
		string installKey = !managed ? "Development build" : GlimbarUpdateService.IsPortable ? "Portable" : "Installed";
		panel.Children.Add(BuildAboutHero(version, installKey));
		panel.Children.Add(CreateSectionHeading("Updates"));
		Grid autoCheck = BuildToggleRow(Labels.AutoCheckForUpdates, settings.AutoCheckForUpdates, enabled =>
		{
			updateSettings(current => current with { AutoCheckForUpdates = enabled });
			return enabled;
		}, managed);
		Grid autoUpdate = BuildToggleRow(Labels.AutoUpdate, settings.AutoUpdate, enabled =>
		{
			updateSettings(current => current with { AutoUpdate = enabled });
			return enabled;
		}, managed);
		Grid updateSource = BuildOptionRow(Labels.UpdateSource,
			[(UpdateSourceRules.Auto, "Automatic"), (UpdateSourceRules.GitHub, "GitHub"), (UpdateSourceRules.Gitee, "Gitee")],
			UpdateSourceRules.Normalize(settings.UpdateSource),
			choice =>
			{
				string normalized = UpdateSourceRules.Normalize(choice);
				GlimbarUpdateService.SetUpdateSource(normalized);
				updateSettings(current => current with { UpdateSource = normalized });
				RefreshSettingsWindow();
			},
			optionHelp: Labels.UpdateSourceOptionHelp);
		panel.Children.Add(BuildSettingsSection(autoCheck, autoUpdate, updateSource, BuildUpdateRow(currentSettings, context)));
		panel.Children.Add(CreateSectionHeading("System"));
		panel.Children.Add(BuildSettingsSection(BuildAppDataRow()));
		panel.Children.Add(CreateSectionHeading("Links"));
		panel.Children.Add(BuildSettingsSection(
			BuildAboutLinkRow(Labels.GitHub, "Open GitHub", AboutRepositoryUrl),
			BuildAboutLinkRow(Labels.Changelog, "View changelog", AboutRepositoryUrl + "/blob/main/CHANGELOG.md"),
			BuildAboutLinkRow(Labels.License, "Read license", AboutRepositoryUrl + "/blob/main/LICENSE"),
			BuildAboutLinkRow(Labels.Privacy, "Read privacy note",
				AboutRepositoryUrl + "/blob/main/" + (GlimbarLocalization.CurrentLanguage.Code == "zh-Hans" ? "PRIVACY.zh-CN.md" : "PRIVACY.md"))));
		panel.Children.Add(BuildAboutSignature());
	}

	internal TextBlock BuildAboutSignature() => ColorEmojiText.Apply(new TextBlock
	{
		Text = "Made with ❤ in C# by A1mAssist.",
		Foreground = _mutedTextBrush,
		FontFamily = _bodyFontFamily,
		FontSize = 11.0,
		HorizontalAlignment = HorizontalAlignment.Center,
		Margin = new Thickness(0.0, 24.0, 0.0, 6.0)
	});

	internal Border BuildAboutHero(string version, string installKey)
	{
		var grid = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition { Width = GridLength.Auto },
				new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) }
			},
			RowDefinitions =
			{
				new RowDefinition { Height = GridLength.Auto },
				new RowDefinition { Height = GridLength.Auto }
			}
		};
		var title = CreateTextBlock("Glimbar", _primaryTextBrush, 23.0, FontWeights.Bold);
		title.VerticalAlignment = VerticalAlignment.Center;
		Grid.SetColumn(title, 1);
		grid.Children.Add(title);
		var details = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
		Grid.SetRow(details, 1);
		Grid.SetColumn(details, 1);
		grid.Children.Add(details);
		if (WelcomeTourWindow.GetWelcomeImage() is { } logo)
		{
			var icon = new Image { Source = logo, VerticalAlignment = VerticalAlignment.Top };
			grid.Children.Add(icon);
			FitIcon(0);
			grid.SizeChanged += (_, args) => FitIcon(args.NewSize.Width);

			void FitIcon(double width)
			{
				bool compact = width < 320;
				double size = compact ? 42 : 68;
				if (icon.Width == size) return;
				icon.Width = icon.Height = size;
				icon.Margin = new Thickness(0, 0, compact ? 10 : 16, 0);
				Grid.SetRowSpan(icon, compact ? 1 : 2);
				Grid.SetColumn(details, compact ? 0 : 1);
				Grid.SetColumnSpan(details, compact ? 2 : 1);
			}
		}
		var tagline = CreateTextBlock("Music, notices, files and everyday controls — one island on your Windows desktop.", _secondaryTextBrush, 12.0);
		tagline.LineHeight = 17.0;
		tagline.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
		details.Children.Add(tagline);
		var badges = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
		badges.Children.Add(CreateAboutPill("v" + version, _accentTextBrush, _controlBorderBrush, _rowSelectedBackgroundBrush, mono: true));
		badges.Children.Add(CreateAboutPill(GlimbarLocalization.Translate(installKey), _secondaryTextBrush, _controlBorderBrush, Brushes.Transparent));
		details.Children.Add(badges);

		Button copy = CreateTextButton("Copy version");
		copy.Padding = new Thickness(10, 4, 10, 4);
		copy.Margin = new Thickness(0, 8, 0, 0);
		copy.Click += (_, _) =>
		{
			// Keep the shorter confirmation on the same line as the original action.
			if (copy.MinWidth == 0) copy.MinWidth = copy.ActualWidth;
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
		badges.Children.Add(copy);

		var hero = new Border
		{
			Background = _rowSubtleBackgroundBrush,
			BorderBrush = _controlBorderBrush,
			BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(16.0),
			Padding = new Thickness(16.0),
			Margin = new Thickness(0.0, 16.0, 0.0, 0.0),
			Child = grid
		};
		RegisterSearchableSettingRow(Labels.Version, hero);
		return hero;
	}

	private Border CreateAboutPill(string text, Brush foreground, Brush border, Brush background, bool mono = false)
	{
		return new Border
		{
			Background = background,
			BorderBrush = border,
			BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(9.0),
			Padding = new Thickness(8.0, 2.0, 8.0, 2.0),
			Margin = new Thickness(0, 8, 6, 0),
			VerticalAlignment = VerticalAlignment.Center,
			Child = new TextBlock
			{
				Text = text,
				Foreground = foreground,
				FontFamily = mono ? _monoFontFamily : _bodyFontFamily,
				FontSize = 10.5,
				FontWeight = FontWeights.SemiBold
			}
		};
	}

	private Grid BuildAppDataRow()
	{
		Button open = CreateTextButton("Open folder");
		open.ToolTip = GlimbarAppDataPaths.RoamingDirectory;
		open.Click += (_, _) =>
		{
			try
			{
				string path = GlimbarAppDataPaths.RoamingDirectory;
				Directory.CreateDirectory(path);
				ShellApplicationLauncher.LaunchWithExplorerFallback(new ProcessStartInfo(path) { UseShellExecute = true });
			}
			catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
			{
				ShowTemporaryButtonText(open, "Open folder", GlimbarLocalization.Translate("Could not open folder"));
			}
		};
		return BuildSettingRow(Labels.AppData, open);
	}

	private Grid BuildAboutLinkRow(SettingText setting, string actionLabel, string url)
	{
		return BuildSettingRow(setting, CreateTextButton(actionLabel, () => OpenUrl(url)));
	}

	private void OpenUrl(string url)
	{
		try
		{
			ShellApplicationLauncher.LaunchWithExplorerFallback(new ProcessStartInfo(url)
			{
				UseShellExecute = true
			});
		}
		catch (Exception exception)
		{
			AppLogger.Log("Open " + url + ": " + exception.Message);
		}
	}

	private Grid BuildUpdateRow(Func<AppSettings> currentSettings, SettingsContext context)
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
			string statusKey = currentSettings().AutoUpdate
				? "Glimbar {0} is ready. It will install when you quit."
				: "Glimbar {0} is ready. Restart to finish updating.";
			status.Text = GlimbarLocalization.TranslateFormat(statusKey, release.Version.ToString());
			SetAction("Restart and update", true);
		}

		void Check()
		{
			if (busy) return;
			busy = true;
			SetAction("Checking…", false);
			status.Text = GlimbarLocalization.Translate(CheckingUpdatesText(currentSettings().UpdateSource));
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
				if (currentSettings().AutoUpdate)
				{
					Download();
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
			status.Text = GlimbarLocalization.Translate(UpdateSourceStatusText(currentSettings().UpdateSource));
			SetAction("Check for updates", true);
		}
		return BuildSettingRow(Labels.Updates, action, managed, status);
	}

	private static string CheckingUpdatesText(string? updateSource) => UpdateSourceRules.Parse(updateSource) switch
	{
		UpdateSourceKind.GitHub => "Checking GitHub Releases for updates…",
		UpdateSourceKind.Gitee => "Checking Gitee Releases for updates…",
		_ => "Checking GitHub and Gitee for updates…"
	};

	private static string UpdateSourceStatusText(string? updateSource) => UpdateSourceRules.Parse(updateSource) switch
	{
		UpdateSourceKind.GitHub => "Updates come from GitHub Releases.",
		UpdateSourceKind.Gitee => "Updates come from Gitee Releases.",
		_ => "Updates come from GitHub and Gitee, preferring the newer version."
	};

	private void BuildAdvancedPage(StackPanel panel, AppSettings settings, Action<Func<AppSettings, AppSettings>> update)
	{
		panel.Children.Add(CreateSectionHeading("Diagnostics"));
		var save = Context.SaveFrameTimings;
		Button export = CreateTextButton("Export timings");
		Grid report = BuildSettingRow(Labels.FrameTimings, export, settings.PerformanceDiagnostics && save != null);
		var owner = _settingsScrollViewer;
		export.Click += (_, _) =>
		{
			if (save == null || !export.IsEnabled) return;
			if (export.Tag is DispatcherTimer feedback) StopFeedbackTimer(feedback);
			export.IsEnabled = false;
			export.Content = GlimbarLocalization.Translate("Saving…");
			RunOnDispatcherAsync(export.Dispatcher, save, saved => Complete(saved ? "On your Desktop" : "No frames yet"),
				"Export timings", () => Complete("Could not save it. Try again."));
			void Complete(string message)
			{
				if (_settingsScrollViewer != owner) return;
				export.IsEnabled = true;
				ShowTemporaryButtonText(export, "Export timings", GlimbarLocalization.Translate(message));
			}
		};
		Grid diagnostics = BuildToggleRow(Labels.PerformanceDiagnostics, settings.PerformanceDiagnostics, enabled =>
		{
			update(current => current with { PerformanceDiagnostics = enabled });
			SetElementEnabled(report, enabled && save != null);
			return enabled;
		});
		panel.Children.Add(BuildSettingsSection(diagnostics, report, BuildCrashReportRow(), BuildHardwareAccelerationRow(settings, update)));
	}
}
