using System;
using System.Collections.Generic;
using Glimbar.App.Features.Demo;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Lifecycle;
using Glimbar.App.Features.Settings;
using Glimbar.App.Features.Taskbar;
using Glimbar.App.Runtime;
using Glimbar.Services.Updates;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Onboarding;

internal sealed class OnboardingCoordinator
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly SettingsCoordinator _settingsCoordinator;
	private readonly HudCoordinator _hud;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly TaskbarLayoutCoordinator _taskbarLayout;
	private readonly TaskbarSceneCoordinator _taskbarScenes;
	private readonly WelcomeTourService _welcomeTour;
	private readonly SettingsWindowService _settingsWindow;
	// Built after this coordinator; onboarding only runs once the lifecycle starts.
	private DemoCoordinator _demo = null!;
	private DisplayCoordinator _display = null!;
	private LifecycleCoordinator _lifecycle = null!;
	private bool _cardOpenedDuringOnboarding;

	internal OnboardingCoordinator(
		RuntimeSettingsStore settingsStore,
		SettingsCoordinator settingsCoordinator,
		HudCoordinator hud,
		IReadOnlyList<IslandWindow> islandWindows,
		TaskbarLayoutCoordinator taskbarLayout,
		TaskbarSceneCoordinator taskbarScenes,
		WelcomeTourService welcomeTour,
		SettingsWindowService settingsWindow)
	{
		_settingsStore = settingsStore;
		_settingsCoordinator = settingsCoordinator;
		_hud = hud;
		_islandWindows = islandWindows;
		_taskbarLayout = taskbarLayout;
		_taskbarScenes = taskbarScenes;
		_welcomeTour = welcomeTour;
		_settingsWindow = settingsWindow;
	}

	internal void AttachCollaborators(DemoCoordinator demo, DisplayCoordinator display, LifecycleCoordinator lifecycle)
	{
		_demo = demo;
		_display = display;
		_lifecycle = lifecycle;
	}

	internal bool TourActive { get; private set; }

	internal void MarkCardOpenedDuringOnboarding() => _cardOpenedDuringOnboarding = true;

	internal static bool ShouldOfferWelcome(bool seen, bool openSettings, string? demoMode) =>
		!seen && !openSettings && demoMode is null;

	internal void InitializeFirstRun()
	{
		AppSettings settings = _settingsStore.Current;
		// Capture a fresh install before the welcome flag changes, even if Settings opens much later.
		bool welcome = ShouldOfferWelcome(settings.HasSeenWelcome, _lifecycle.OpenSettingsOnStartup, _demo.Mode);
		if (_demo.Mode is null && ReleaseNotes.NeedsBaseline(settings.LastSeenRelease, settings.HasSeenWelcome) && GlimbarUpdateService.IsManagedCopy)
			settings = settings with { LastSeenRelease = ReleaseNotes.Version };
		if (welcome) settings = settings with { HasSeenWelcome = true };
		if (!ReferenceEquals(settings, _settingsStore.Current)) _settingsStore.Replace(settings);
		if (welcome) _hud.RunAfterDelay(1500, ShowWelcome);
	}

	private void ShowWelcome()
	{
		_cardOpenedDuringOnboarding = false;
		_welcomeTour.ShowWelcomeTour(_settingsStore.Current, _settingsCoordinator.CreateSettingsContext(), _settingsCoordinator.QueueSettingsEdit,
			() => _cardOpenedDuringOnboarding, completed =>
			{
				AppLogger.Log(completed ? "Welcome: completed." : "Welcome: closed.");
				if (completed)
					_lifecycle.PostToMainThread(StartTour);
			});
	}

	internal void StartTour()
	{
		_settingsWindow.CloseSettingsForTour();
		TourActive = true;
		foreach (IslandWindow window in _islandWindows)
			window.SetHidden(true);
		SetTaskbarTourHidden(true);
		_hud.Hide();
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
			new TourStep(TourArtworkKind.Launchpad, "Launchpad, one shortcut away",
				"Press Ctrl+Alt+Space to browse every app in full screen. Search by name or pinyin initials, or drag one app onto another to make a folder."),
			new TourStep(TourArtworkKind.TaskView, "Task view, your windows at a glance",
				"Turn on Win+Tab in Settings > Windows & gestures to see windows on every display and switch virtual desktops. Touchpad gestures are separate switches there too."),
			new TourStep(TourArtworkKind.GameStrip, "In games, it gets out of the way",
				"To see FPS, CPU and GPU in games, turn on the game strip in Settings > Performance monitoring."),
			new TourStep(TourArtworkKind.TaskbarTray, "Settings live here",
				"Right-click the Glimbar icon next to the clock for settings, and to take this tour again.")
		};
		_welcomeTour.ShowTourOverlay(_settingsStore.Current, steps, _taskbarScenes.PrimaryScene, () =>
		{
			TourActive = false;
			SetTaskbarTourHidden(false);
			_display.InvalidateIsland();
			_lifecycle.PostToMainThread(() => AppLogger.Log("Tour: done."));
		});
	}

	private void SetTaskbarTourHidden(bool hidden)
	{
		foreach (TaskbarOverlayController bar in _taskbarLayout.GetTaskbarOverlays())
			bar.SetTourHidden(hidden);
	}
}
