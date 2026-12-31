using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Glimbar.App;
using Glimbar.Core.Protocol;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Microsoft.Win32;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private static readonly SettingText ExportPreferences = new("Export settings",
		"Save appearance, accessibility, timing and display preferences. Keys, permissions, paths and personal content stay on this PC.");
	private static readonly SettingText ImportPreferences = new("Import settings",
		"Review changes before applying them. Settings not in the file stay as they are.");
	private const string TransferFilter = "Glimbar (*.json)|*.json";
	private const string ImportFailed = "Could not apply the settings. Your settings are unchanged. Reopen the file and try again.";

	private void BuildSettingsTransfer(StackPanel panel)
	{
		var viewer = _content;
		var export = CreateTextButton("Export…");
		var import = CreateTextButton("Choose file…");
		var status = CreateTextBlock("", _secondaryTextBrush, 12.5);
		status.Visibility = Visibility.Collapsed;
		status.Margin = new Thickness(0, 8, 0, 0);
		AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
		var review = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
		panel.Children.Add(CreateSectionHeading("Transfer settings"));
		panel.Children.Add(BuildSettingsSection(BuildSettingRow(ExportPreferences, export),
			BuildSettingRow(ImportPreferences, import, Context.CommitImport != null)));
		panel.Children.Add(status);
		panel.Children.Add(review);

		void Feedback(string message, bool busy = false)
		{
			export.IsEnabled = import.IsEnabled = !busy;
			status.Text = GlimbarLocalization.Translate(message);
			status.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
			review.Children.Clear();
		}

		export.Click += async (_, _) =>
		{
			var dialog = new SaveFileDialog { Title = GlimbarLocalization.Translate(ExportPreferences.Title),
				Filter = TransferFilter, FileName = "Glimbar.preferences.json", DefaultExt = ".json", OverwritePrompt = true };
			if (dialog.ShowDialog(_settingsWindow) != true || viewer != _settingsScrollViewer) return;
			RunDeferredActions();
			var settings = Latest;
			string path = dialog.FileName;
			Feedback("Saving…", busy: true);
			try
			{
				await Task.Run(() => SettingsStore.Export(path, settings));
				Feedback("Settings exported.");
			}
			catch (Exception error) when (TransferError(error)) { Feedback("Could not export settings. Choose another JSON file."); }
		};

		import.Click += async (_, _) =>
		{
			var dialog = new OpenFileDialog { Title = GlimbarLocalization.Translate(ImportPreferences.Title), Filter = TransferFilter };
			if (dialog.ShowDialog(_settingsWindow) != true || viewer != _settingsScrollViewer) return;
			RunDeferredActions();
			var settings = Latest;
			string path = dialog.FileName;
			Feedback("Reading settings…", busy: true);
			try
			{
				var preview = await Task.Run(() =>
				{
					using var input = File.OpenRead(path);
					return AppSettings.Transfer.Preview(settings, input);
				});
				if (viewer != _settingsScrollViewer) return;
				Feedback(preview.Changes.Count == 0 ? "These settings already match." : "");
				if (preview.Changes.Count == 0) return;
				review.Children.Add(BuildImportReview(preview, () => Apply(preview), () => Feedback("")));
				ScrollToSetting(review);
			}
			catch (Exception error) when (TransferError(error))
			{
				Feedback("Cannot read this file. Choose a settings file exported by Glimbar.");
			}
		};

		async void Apply(AppSettings.ImportPreview preview)
		{
			if (Context.CommitImport is not { } commit || viewer != _settingsScrollViewer) return;
			if (SurfaceRollout.IsKnownSurface(preview.Updated.SafetySurface) && !SurfaceRollout.IsKnownSurface(preview.Original.SafetySurface)
				&& !ConfirmSeeThroughSurface()) return;
			Feedback("Saving…", busy: true);
			SettingsStore.StagedImport stage;
			try { stage = await Task.Run(() => AppSettings.StageImport(preview)); }
			catch (Exception error) when (TransferError(error)) { Feedback(ImportFailed); return; }
			if (viewer != _settingsScrollViewer) { stage.Dispose(); return; }

			// Unlike a toggle, an import must reach disk before it can change the live window.
			bool saved = false;
			_commit(CreateVersionedSettingsUpdate(current =>
			{
				using (stage)
				{
					if (commit(current, stage) is not { } imported) return current;
					saved = true;
					SurfaceSafetyGuard.TrackChange(current, imported);
					return imported;
				}
			}));
			RunWhenSettingsVersionAtLeast(() =>
			{
				if (viewer != _settingsScrollViewer) return;
				if (!saved) { Feedback(ImportFailed); return; }
				RefreshSettingsWindow();
				ShowInformationDialog(preview.Updated, "Import settings", "Settings imported.");
			});
		}
	}

	private static bool TransferError(Exception error) => error is IOException or UnauthorizedAccessException
		or InvalidDataException or JsonException or NotSupportedException or ArgumentException;

	internal StackPanel BuildImportReview(AppSettings.ImportPreview preview, Action apply, Action cancel)
	{
		var list = new StackPanel();
		foreach (var change in preview.Changes)
		{
			string title = GlimbarLocalization.Translate(change.Title == "Glass blur" ? Labels.GlassBlur.Title : change.Title);
			var row = new Grid { Margin = new Thickness(0, 5, 8, 5) };
			row.ColumnDefinitions.Add(new() { Width = new GridLength(2, GridUnitType.Star) });
			row.ColumnDefinitions.Add(new() { Width = new GridLength(3, GridUnitType.Star) });
			var label = CreateTextBlock(title, _secondaryTextBrush, 12.5);
			label.Margin = new Thickness(0, 0, 12, 0);
			var values = CreateTextBlock($"{Value(change.Title, change.Before)} → {Value(change.Title, change.After)}", _primaryTextBrush, 12.5);
			Grid.SetColumn(values, 1);
			row.Children.Add(label);
			row.Children.Add(values);
			list.Children.Add(row);
		}
		if (preview.Updated.MenuBarAutoHidesWindowsTaskbar && !preview.Original.MenuBarAutoHidesWindowsTaskbar)
			list.Children.Insert(0, CreateSettingNote(Labels.MenuCoexistenceHelp("smart")));
		var scroll = new ScrollViewer { Content = list, MaxHeight = 210, Margin = new Thickness(0, 8, 0, 12),
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
		scroll.Resources[typeof(ScrollBar)] = CreateScrollBarStyle();
		var confirm = CreateTextButton("Apply changes", apply);
		confirm.Background = _rowSelectedBackgroundBrush;
		confirm.Foreground = _accentTextBrush;
		confirm.Margin = new Thickness(0, 0, 8, 0);
		return new StackPanel
		{
			Children =
			{
				CreateTextBlock(GlimbarLocalization.TranslateFormat("Review changes ({0})", preview.Changes.Count),
					_primaryTextBrush, 14, FontWeights.SemiBold),
				scroll,
				new WrapPanel { Children = { confirm, CreateTextButton("Cancel", cancel) } }
			}
		};

		static string Value(string title, object? value) => GlimbarLocalization.Translate(value switch
		{
			"auto" when title is "Dropdown appearance" or "Battery percentage" => "Automatic",
			int n when title == "Tray icon limit" => n < 0 ? "No limit" : n.ToString(),
			null or "auto" or 0d => "Same as Windows",
			double scale => $"{scale:0%}",
			int n when title is "Distance from top" => $"{n} px",
			int n when title is "Open delay" or "Slim strip delay" or "Overlay delay" => $"{n} ms",
			int n when title is not ("Focus minutes" or "Break minutes") => $"{n}%",
			true => "On",
			false => "Off",
			"zh-Hans" => "简体中文",
			"en" => "English",
			"" => "—",
			string key when title == "Pet" => PetCatalog.Get(IdleFaceCatalog.ParsePetKind(key)).DisplayName,
			string key when title == "Pet colour" => PetCatalog.GetColor(key).Label,
			"empty" => "Nothing, just the island",
			"timeweather" => "Time and weather",
			"computer" => "CPU and temperature",
			"event" => "Next event",
			"pet" => "A pet",
			"saver" => "Battery saver",
			"album" => "Album colours",
			"shape" => "Song shape",
			"theme" => "Theme colour",
			"cover" => "Cover colour",
			"world" => "World clock",
			"analog" => "Analog clock",
			"date" when title == "Clock style" => "Date clock",
			"12h" => "12-hour",
			"24h" => "24-hour",
			"inherit" when title == "Taskbar background" => "Follow appearance",
			string key when title == "Surface style" => ThemePalette.SurfaceOptions.FirstOrDefault(option => option.Key == key).Label ?? "—",
			string key when title == "Accent" => ThemePalette.AccentOptions.FirstOrDefault(option => option.Key == key).Label ?? "—",
			string key => char.ToUpperInvariant(key[0]) + key[1..],
			_ => value.ToString()!
		});
	}
}
