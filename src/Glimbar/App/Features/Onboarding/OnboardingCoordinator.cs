using System;
using System.Collections.Generic;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Onboarding;

internal sealed class OnboardingCoordinator
{
	private readonly Func<AppSettings> _settings;
	private readonly Func<bool> _openSettingsOnStartup;
	private readonly Func<string?> _demoMode;
	private readonly Action _markWelcomeSeen;
	private readonly Action<Action> _runAfterDelay;
	private readonly Action<Action> _post;
	private readonly Func<SettingsContext> _createSettingsContext;
	private readonly Action<Func<AppSettings, AppSettings>> _queueSettingsEdit;
	private readonly Action _beginTour;
	private readonly Action _endTour;
	private readonly Func<Glimbar.Shell.Taskbar.TaskbarScene?> _taskbarScene;
	private readonly WelcomeTourService _welcomeTour;
	private readonly SettingsWindowService _settingsWindow;
	private bool _cardOpenedDuringOnboarding;

	internal OnboardingCoordinator(
		Func<AppSettings> settings,
		Func<bool> openSettingsOnStartup,
		Func<string?> demoMode,
		Action markWelcomeSeen,
		Action<Action> runAfterDelay,
		Action<Action> post,
		Func<SettingsContext> createSettingsContext,
		Action<Func<AppSettings, AppSettings>> queueSettingsEdit,
		Action beginTour,
		Action endTour,
		Func<Glimbar.Shell.Taskbar.TaskbarScene?> taskbarScene,
		WelcomeTourService welcomeTour,
		SettingsWindowService settingsWindow)
	{
		_settings = settings;
		_openSettingsOnStartup = openSettingsOnStartup;
		_demoMode = demoMode;
		_markWelcomeSeen = markWelcomeSeen;
		_runAfterDelay = runAfterDelay;
		_post = post;
		_createSettingsContext = createSettingsContext;
		_queueSettingsEdit = queueSettingsEdit;
		_beginTour = beginTour;
		_endTour = endTour;
		_taskbarScene = taskbarScene;
		_welcomeTour = welcomeTour;
		_settingsWindow = settingsWindow;
	}

	internal bool TourActive { get; private set; }

	internal void MarkCardOpenedDuringOnboarding() => _cardOpenedDuringOnboarding = true;

	internal static bool ShouldOfferWelcome(bool seen, bool openSettings, string? demoMode) =>
		!seen && !openSettings && demoMode is null;

	internal void InitializeFirstRun()
	{
		AppSettings settings = _settings();
		if (!ShouldOfferWelcome(settings.HasSeenWelcome, _openSettingsOnStartup(), _demoMode()))
			return;
		_markWelcomeSeen();
		_runAfterDelay(ShowWelcome);
	}

	private void ShowWelcome()
	{
		_cardOpenedDuringOnboarding = false;
		_welcomeTour.ShowWelcomeTour(_settings(), _createSettingsContext(), _queueSettingsEdit,
			() => _cardOpenedDuringOnboarding, completed =>
			{
				AppLogger.Log(completed ? "Welcome: completed." : "Welcome: closed.");
				if (completed)
					_post(StartTour);
			});
	}

	internal void StartTour()
	{
		_settingsWindow.CloseSettingsForTour();
		TourActive = true;
		_beginTour();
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
				"To see FPS, CPU and GPU in games, turn on the game strip in Settings > Performance monitoring."),
			new TourStep(TourArtworkKind.TaskbarTray, "Settings live here",
				"Right-click the Glimbar icon next to the clock for settings, and to take this tour again.")
		};
		_welcomeTour.ShowTourOverlay(_settings(), steps, _taskbarScene(), () =>
		{
			TourActive = false;
			_endTour();
			_post(() => AppLogger.Log("Tour: done."));
		});
	}
}
