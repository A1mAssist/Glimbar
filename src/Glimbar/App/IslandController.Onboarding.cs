using System.Collections.Generic;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private bool _tourActive;

	internal static bool ShouldOfferWelcome(bool seen, bool openSettings, string? demoMode) =>
		!seen && !openSettings && demoMode is null;

	private void InitializeFirstRunSettings()
	{
		if (ShouldOfferWelcome(_settings.HasSeenWelcome, OpenSettingsOnStartup, DemoMode))
		{
			_settings = _settings with { HasSeenWelcome = true };
			QueueSettingsSave();
			RunAfterDelay(1500, ShowOnboardingSettings);
		}
	}

	private void ShowOnboardingSettings()
	{
		_cardOpenedDuringOnboarding = false;
		IslandWindowHost.ShowWelcomeTour(_settings, CreateSettingsContext(), QueueSettingsEdit, () => _cardOpenedDuringOnboarding,
			completed =>
			{
				AppLogger.Log(completed ? "Welcome: completed." : "Welcome: closed.");
				if (completed)
					PostToMainThread(StartOnboardingTour);
			});
	}

	private void StartOnboardingTour()
	{
		IslandWindowHost.CloseSettingsForTour();
		_tourActive = true;
		foreach (IslandWindow window in _islandWindows)
		{
			window.SetHidden(true);
		}
		foreach (TaskbarOverlayController bar in GetTaskbarOverlays())
		{
			bar.SetTourHidden(true);
		}
		List<TourStep> steps = new List<TourStep>
		{
			new TourStep(TourArtworkKind.CompactIsland, "This is Glimbar",
				"Rest your pointer on the island for a moment and it opens. Move away and it closes. It never takes your clicks."),
			new TourStep(TourArtworkKind.ExpandedCard, "Everything in one card",
				"The tabs along the top: music, files, clipboard, widgets, calls, controls and your apps. Scroll over the card or click a tab to switch."),
			new TourStep(TourArtworkKind.Shelf, "A shelf for files",
				"Drag any file onto the island. It holds it while you find the right folder, and Phone sends it to your phone over your Wi-Fi."),
			new TourStep(TourArtworkKind.Clipboard, "Copy once, keep it",
				"Turn on clipboard history to reuse copied text. Pin a line to keep it."),
			new TourStep(TourArtworkKind.GameStrip, "In games, it gets out of the way",
				"To see FPS, CPU and GPU in games, turn on the game strip in Settings > Extensions > Performance monitoring."),
			new TourStep(TourArtworkKind.TaskbarTray, "Settings live here",
				"Right-click the Glimbar icon next to the clock for settings, and to take this tour again.")
		};
		_hudVisibleUntil = 0.0;
		IslandWindowHost.ShowTourOverlay(_settings, steps, _taskbarScene, () =>
		{
			_tourActive = false;
			foreach (TaskbarOverlayController bar in GetTaskbarOverlays())
			{
				bar.SetTourHidden(false);
			}
			InvalidateIsland();
			PostToMainThread(() => AppLogger.Log("Tour: done."));
		});
	}
}
