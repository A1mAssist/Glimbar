using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Threading;
using Glimbar.App;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	// Feedback can start during the close-time draft flush, even on already unloaded controls.
	private readonly HashSet<DispatcherTimer> _settingsFeedbackTimers = [];

	private void StartFeedbackTimer(DispatcherTimer timer)
	{
		if (_settingsScrollViewer != null) _settingsFeedbackTimers.Add(timer);
		timer.Start();
	}

	private void StopFeedbackTimer(DispatcherTimer timer)
	{
		timer.Stop();
		_settingsFeedbackTimers.Remove(timer);
	}

	private void RunWhenSettingsVersionAtLeast(Action action)
	{
		if (_renderedSettingsVersion >= _latestSettingsVersion)
		{
			action();
		}
		else
		{
			_deferredVersionActions.Add((_latestSettingsVersion, action));
		}
	}

	private void AdvanceSettingsVersion(int version)
	{
		if (version <= _renderedSettingsVersion)
		{
			return;
		}
		_renderedSettingsVersion = version;
		var ready = _deferredVersionActions.Where(pending => pending.Number <= version).ToArray();
		_deferredVersionActions.RemoveAll(pending => pending.Number <= version);
		foreach (var pending in ready)
		{
			try
			{
				pending.Done();
			}
			catch (Exception exception)
			{
				AppLogger.Log("Settings saved: " + exception.Message);
			}
		}
	}

	private void RegisterDeferredAction(Action action)
	{
		_pendingLayoutActions.Add((_settingsSearchPageId, action));
	}

	private void RunDeferredActions(string? page = null)
	{
		// An edit can register another handler. Only flush those present on entry.
		int count = _pendingLayoutActions.Count;
		for (int i = 0; i < count; i++)
		{
			var (owner, action) = _pendingLayoutActions[i];
			if (page != null && owner != null && owner != page) continue;
			try
			{
				action();
			}
			catch (Exception exception)
			{
				AppLogger.Log("Settings unsaved edits: " + exception.Message);
			}
		}
	}

	private void RunButtonActionWithTimeout(Button button, Action beginAction, Action endAction, Func<bool> canRun)
	{
		beginAction();
		button.Content = GlimbarLocalization.Translate("Saving…");
		button.IsEnabled = false;
		button.Opacity = 1.0;
		bool completed = false;
		DispatcherTimer timeout = new DispatcherTimer
		{
			Interval = _layoutActionTimerInterval
		};
		timeout.Tick += delegate
		{
			StopFeedbackTimer(timeout);
			if (!completed)
			{
				SetSaveButtonEnabled(button, true);
			}
		};
		StartFeedbackTimer(timeout);
		RunWhenSettingsVersionAtLeast(() =>
		{
			completed = true;
			StopFeedbackTimer(timeout);
			endAction();
			if (canRun())
			{
				SetSaveButtonEnabled(button, true);
			}
			else
			{
				ShowSaveButtonConfirmation(button, "Saved");
			}
		});
	}
}
