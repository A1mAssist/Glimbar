using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using Glimbar.App;
using Glimbar.Core.Common;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed partial class GeneralSettingsPage
	{
		private void BuildDesktopVisuals()
		{
			var panel = GetOrCreatePanel("Wallpaper");
			BuildWallpaperSettings(panel, Current, Update, BuildSnowSettings);
		}

		private void BuildSnowSettings(StackPanel panel)
		{
			panel.Children.Add(CreateSectionHeading("Desktop effects"));
			panel.Children.Add(BuildSettingsSection(BuildToggleRow(Labels.DesktopSnow,
				Current.DesktopSnow, Toggle((state, enabled) => state with { DesktopSnow = enabled }))));
			if (Current.Surface != "christmas")
			{
				var choose = CreateTextButton("Choose the Christmas look", () =>
				{
					SelectPage("Appearance");
					if (_surfaceRow != null) ScrollToSetting(_surfaceRow);
				});
				choose.HorizontalAlignment = HorizontalAlignment.Left;
				choose.Margin = new Thickness(0, 10, 0, 0);
				panel.Children.Add(choose);
			}
		}
	}

	internal static string WallpaperStatusText
	{
		get => Volatile.Read(in _wallpaperStatusText);
		set => Volatile.Write(ref _wallpaperStatusText, value);
	}

	private static void BuildWallpaperSettings(StackPanel panel, AppSettings settings, Action<Func<AppSettings, AppSettings>> updateSettings, Action<StackPanel> addEffects)
	{
		panel.Children.Add(CreateSectionHeading("Live wallpaper"));
		TextBlock wallpaperStatus = CreateTextBlock(DescribeWallpaperSource(settings), _secondaryTextBrush, 12.0);
		wallpaperStatus.Margin = new Thickness(4.0, 10.0, 4.0, 0.0);
		TextBlock videoName = CreateTextBlock(GetWallpaperDisplayName(settings.LiveWallpaperFile), _secondaryTextBrush, 12.5);
		videoName.MaxWidth = 220.0;
		videoName.TextWrapping = TextWrapping.NoWrap;
		videoName.TextTrimming = TextTrimming.CharacterEllipsis;
		videoName.ToolTip = settings.LiveWallpaperFile.Length > 0 ? settings.LiveWallpaperFile : null;
		videoName.VerticalAlignment = VerticalAlignment.Center;
		videoName.Margin = new Thickness(0.0, 0.0, 12.0, 0.0);
		Action<WallpaperColour>? refreshAdjustments = null;
		Button element = CreateTextButton("Choose a video…", () =>
		{
			OpenFileDialog openFileDialog = new OpenFileDialog
			{
				Title = GlimbarLocalization.Translate("Choose a video for the live wallpaper"),
				Filter = MediaFileTypes.BuildDialogFilter(GlimbarLocalization.Translate("Videos")),
				CheckFileExists = true
			};
			if (File.Exists(settings.LiveWallpaperFile))
			{
				openFileDialog.InitialDirectory = System.IO.Path.GetDirectoryName(settings.LiveWallpaperFile);
			}
			if (openFileDialog.ShowDialog() == true)
			{
				string selectedFile = openFileDialog.FileName;
				AppSettings appSettings = _pushedSettings ?? settings;
				WallpaperColour videoColor = WallpaperColour.GetForWallpaper(appSettings.LiveWallpaperFile, selectedFile, new WallpaperColour(appSettings.LiveWallpaperHue, appSettings.LiveWallpaperSaturation, appSettings.LiveWallpaperBrightness, appSettings.LiveWallpaperContrast));
				AppSettings SelectVideo(AppSettings current) => current with
				{
					LiveWallpaper = true,
					LiveWallpaperFile = selectedFile,
					LiveWallpaperHue = videoColor.Hue,
					LiveWallpaperSaturation = videoColor.Saturation,
					LiveWallpaperBrightness = videoColor.Brightness,
					LiveWallpaperContrast = videoColor.Contrast
				};
				settings = SelectVideo(settings);
				updateSettings(SelectVideo);
				refreshAdjustments?.Invoke(videoColor);
				videoName.Text = GetWallpaperDisplayName(selectedFile);
				videoName.ToolTip = selectedFile;
				_liveWallpaperToggle?.SetChecked(true, true);
			}
		});
		DockPanel.SetDock(element, Dock.Right);
		var videoControls = new DockPanel
		{
			VerticalAlignment = VerticalAlignment.Center,
			Children = { element, videoName }
		};
		Grid grid = BuildToggleRow(Labels.PlayALiveWallpaper, settings.LiveWallpaper, (bool enabled) =>
		{
			settings = settings with { LiveWallpaper = enabled };
			updateSettings(current => current with { LiveWallpaper = enabled });
			return enabled;
		});
		_liveWallpaperToggle = grid.Children.OfType<ToggleSwitch>().FirstOrDefault();
		panel.Children.Add(BuildSettingsSection(grid, BuildSettingRow(Labels.Video, videoControls, true)));
		panel.Children.Add(wallpaperStatus);
		addEffects(panel);
		refreshAdjustments = BuildVideoColorSettings(panel, settings, updateSettings);
		DispatcherTimer statusTimer = new DispatcherTimer
		{
			Interval = _wallpaperRefreshInterval
		};
		statusTimer.Tick += delegate
		{
			wallpaperStatus.Text = DescribeWallpaperSource(settings);
		};
		wallpaperStatus.Loaded += delegate
		{
			statusTimer.Start();
		};
		wallpaperStatus.Unloaded += delegate
		{
			statusTimer.Stop();
		};
	}

	private static Action<WallpaperColour> BuildVideoColorSettings(StackPanel panel, AppSettings settings, Action<Func<AppSettings, AppSettings>> updateSettings)
	{
		panel.Children.Add(CreateSectionHeading("Colours"));
		var hue = BuildSliderRow(Labels.Hue,
			settings.LiveWallpaperHue, -180, 180, value => updateSettings(current => current with { LiveWallpaperHue = value }), out var showHue, "°");
		var saturation = BuildSliderRow(Labels.Saturation,
			settings.LiveWallpaperSaturation, 0, 200, value => updateSettings(current => current with { LiveWallpaperSaturation = value }), out var showSaturation, "%");
		var brightness = BuildSliderRow(Labels.WallpaperBrightness,
			settings.LiveWallpaperBrightness, -100, 100, value => updateSettings(current => current with { LiveWallpaperBrightness = value }), out var showBrightness);
		var contrast = BuildSliderRow(Labels.Contrast,
			settings.LiveWallpaperContrast, 0, 200, value => updateSettings(current => current with { LiveWallpaperContrast = value }), out var showContrast, "%");

		void RefreshSliders(WallpaperColour color)
		{
			showHue(color.Hue);
			showSaturation(color.Saturation);
			showBrightness(color.Brightness);
			showContrast(color.Contrast);
		}

		var reset = CreateTextButton("Reset colours", () =>
		{
			var defaults = WallpaperColour.Default;
			updateSettings(current => current with
			{
				LiveWallpaperHue = defaults.Hue,
				LiveWallpaperSaturation = defaults.Saturation,
				LiveWallpaperBrightness = defaults.Brightness,
				LiveWallpaperContrast = defaults.Contrast
			});
			RefreshSliders(defaults);
		});
		panel.Children.Add(BuildSettingsSection(hue, saturation, brightness, contrast,
			BuildSettingRow(Labels.AsMade, reset, true)));
		return RefreshSliders;
	}

	private static string GetWallpaperDisplayName(string path)
	{
		if (path.Length != 0)
		{
			return System.IO.Path.GetFileName(path);
		}
		return GlimbarLocalization.Translate("No video chosen");
	}

	private static string DescribeWallpaperSource(AppSettings settings)
	{
		if (!settings.LiveWallpaper)
			return GlimbarLocalization.Translate("Off.");
		if (settings.LiveWallpaperFile.Length == 0)
			return GlimbarLocalization.Translate("Choose a video to play.");

		string status = WallpaperStatusText;
		return GlimbarLocalization.Translate(status.Length == 0 ? "Starting…" : status);
	}
}
