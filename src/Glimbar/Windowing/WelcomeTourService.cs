using System;
using System.Collections.Generic;
using Glimbar.App;
using Glimbar.Shell.Taskbar;

namespace Glimbar.Windowing;

internal sealed class WelcomeTourService
{
	private readonly IWelcomeTourServices _services;
	private WelcomeTourWindow? _welcomeWindow;
	private Action<bool>? _onWelcomeFinished;
	private TourStageRenderer? _tourStage;

	public WelcomeTourService(IWelcomeTourServices services)
	{
		_services = services;
	}

	public void ShowWelcomeTour(AppSettings settings, SettingsContext context,
		Action<Func<AppSettings, AppSettings>> applySettings, Func<bool> isTourCompleted, Action<bool> onFinished) =>
		_services.UiDispatcher.BeginInvoke((Action)(() =>
		{
			if (_welcomeWindow is { IsVisible: true } current)
			{
				_services.ActivateWindow(current.WelcomeWindow);
				return;
			}
			_services.PushedSettings = settings;
			_services.ApplyThemeSettings(settings);
			var window = new WelcomeTourWindow(_services, settings, context, applySettings, isTourCompleted);
			_welcomeWindow = window;
			_onWelcomeFinished = onFinished;
			window.Closed += OnWelcomeClosed;
			_services.ActivateWindow(window.WelcomeWindow);
		}));

	public void ShowTourOverlay(AppSettings settings, IReadOnlyList<TourStep> steps,
		TaskbarScene? taskbarScene, Action onFinished) =>
		_services.UiDispatcher.BeginInvoke((Action)(() =>
		{
			_services.ApplyThemeSettings(settings);
			_tourStage?.Dispose();
			_tourStage = null;
			try
			{
				TourStageRenderer stage = new(settings, steps, taskbarScene);
				_tourStage = stage;
				void OnFinished()
				{
					stage.Finished -= OnFinished;
					if (ReferenceEquals(_tourStage, stage))
					{
						_tourStage = null;
					}
					onFinished();
				}
				stage.Finished += OnFinished;
				stage.Start();
			}
			catch (Exception exception)
			{
				AppLogger.Log("Tour stage: " + exception);
				_tourStage?.Dispose();
				_tourStage = null;
				onFinished();
			}
		}));

	private void OnWelcomeClosed(bool completed)
	{
		WelcomeTourWindow? window = _welcomeWindow;
		_welcomeWindow = null;
		Action<bool>? onFinished = _onWelcomeFinished;
		_onWelcomeFinished = null;
		if (window != null)
		{
			window.Closed -= OnWelcomeClosed;
		}
		onFinished?.Invoke(completed);
	}
}
