using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Glimbar.App;
using Glimbar.Platform.Graphics;
using Glimbar.Services.Integrations;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed partial class GeneralSettingsPage
	{
		private void BuildCaptureCenter()
		{
			var panel = GetOrCreatePanel("Capture center");
			panel.Children.Add(CreateSectionHeading("Screenshots and recordings"));
			if (Context.RunCaptureAction is { } run)
			{
				Button Capture(string text, string action) => CreateTextButton(text, () =>
				{
					if (_settingsScrollViewer != _content) return;
					RunDeferredActions("Capture center");
					if (Window.GetWindow(panel) is { } window) window.WindowState = WindowState.Minimized;
					run(action);
				});
				panel.Children.Add(BuildSettingsSection(
					BuildSettingRow(Labels.TakeScreenshot, Capture("Take screenshot", IslandActionCatalog.Screenshot)),
					BuildSettingRow(Labels.ScreenRecording, Capture("Start or stop", IslandActionCatalog.ScreenRecord))));
			}
			panel.Children.Add(BuildSettingsSection(
				BuildToggleRow(Labels.RecordYourMicrophone,
					Current.RecordMicrophone, Toggle((state, enabled) => state with { RecordMicrophone = enabled })),
				BuildToggleRow(Labels.RecordPcSound,
					Current.RecordPcSound, Toggle((state, enabled) => state with { RecordPcSound = enabled })),
				BuildScreenshotHideSetting(Current, CompleteSettingsChange)));
			panel.Children.Add(CreateSectionHeading("Capture library"));
			panel.Children.Add(BuildSettingsSection(
				BuildLibraryFolderRow(Labels.ScreenshotLibrary, CaptureLibraryWatcher.GetScreenshotsFolder),
				BuildLibraryFolderRow(Labels.RecordingLibrary, CaptureLibraryWatcher.GetRecordingsFolder),
				BuildToggleRow(Labels.CapturesOnTheShelf,
					Current.CapturesToShelf, Toggle((state, enabled) => state with { CapturesToShelf = enabled }))));
		}

		private static Grid BuildLibraryFolderRow(SettingText label, Func<string> folder)
		{
			var open = CreateTextButton("Open folder");
			open.Click += (_, _) =>
			{
				try
				{
					string path = folder();
					Directory.CreateDirectory(path);
					ShellApplicationLauncher.LaunchWithExplorerFallback(new ProcessStartInfo(path) { UseShellExecute = true });
				}
				catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
				{
					ShowTemporaryButtonText(open, "Open folder", GlimbarLocalization.Translate("Could not open folder"));
				}
			};
			return BuildSettingRow(label, open);
		}
	}

	private static StackPanel BuildScreenshotHideSetting(AppSettings settings, Action<Func<AppSettings, AppSettings>> update)
	{
		ToggleSwitch hideFromCapturesToggle = new ToggleSwitch(settings.HideFromCaptures)
		{
			VerticalAlignment = VerticalAlignment.Center
		};
		_screenshotHideToggles.RemoveAll((WeakReference<ToggleSwitch> weakReference) => !weakReference.TryGetTarget(out _));
		_screenshotHideToggles.Add(new WeakReference<ToggleSwitch>(hideFromCapturesToggle));
		hideFromCapturesToggle.Toggled += (bool hideFromCaptures) =>
		{
			update(current => current with { HideFromCaptures = hideFromCaptures });
			foreach (WeakReference<ToggleSwitch> item in _screenshotHideToggles)
			{
				if (item.TryGetTarget(out var target) && target != hideFromCapturesToggle)
				{
					target.SetChecked(hideFromCaptures, false);
				}
			}
		};
		StackPanel stackPanel = WrapCaptureSettingRow(BuildSettingRow(Labels.HideFromCaptures, hideFromCapturesToggle, true));
		if (BorderlessCapturePermission.IsSupported())
		{
			stackPanel.Children.Add(BuildGlassCaptureSetting(settings, update));
		}
		return stackPanel;
	}

	private static Grid BuildGlassCaptureSetting(AppSettings settings, Action<Func<AppSettings, AppSettings>> updateSettings)
	{
		var captureSetting = new GlassCaptureSetting
		{
			UpdateSettings = updateSettings,
			GlassInRecordingsToggle = new ToggleSwitch(settings.GlassInRecordings && BorderlessCapturePermission.IsAccessGranted())
			{
				VerticalAlignment = VerticalAlignment.Center
			}
		};
		_glassCaptureToggles.RemoveAll((WeakReference<ToggleSwitch> weakReference) => !weakReference.TryGetTarget(out _));
		_glassCaptureToggles.Add(new WeakReference<ToggleSwitch>(captureSetting.GlassInRecordingsToggle));
		captureSetting.GlassInRecordingsToggle.Toggled += captureSetting.OnGlassCaptureToggled;
		return BuildSettingRow(Labels.GlassInRecordings, captureSetting.GlassInRecordingsToggle, true);
	}

	private static StackPanel BuildSurfaceRow(string surface, string accentKey, string? customAccent, Action<string> chooseSurface)
	{
		var captureNote = CreateTextBlock("", _secondaryTextBrush, 12);
		captureNote.Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
		captureNote.LineHeight = 18.0;
		captureNote.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
		captureNote.Visibility = Visibility.Collapsed;
		Grid row = BuildChoiceCardRow(Labels.Surface, ThemePalette.SurfaceOptions, surface, chooseSurface,
			key => new ChoiceSurfacePreview(key, accentKey, customAccent),
			SurfaceChoiceMetrics, Labels.SurfaceOptionHelp, captureNote);
		return WrapCaptureSettingRow(row, captureNote);
	}

	private static StackPanel WrapCaptureSettingRow(Grid row, TextBlock? captureNote = null)
	{
		var group = new StackPanel { Children = { row } };
		if (captureNote == null) return group;
		var owner = _settingsScrollViewer;
		// The first probe initializes WinRT. Only the explanatory text depends on it.
		RunOnDispatcherAsync(row.Dispatcher, WindowCaptureService.IsWindowCaptureEnabled, enabled =>
		{
			if (_settingsScrollViewer != owner) return;
			captureNote.Text = Labels.SurfaceCapture(enabled);
			captureNote.Visibility = Visibility.Visible;
		}, "Settings capture availability");
		return group;
	}
}
