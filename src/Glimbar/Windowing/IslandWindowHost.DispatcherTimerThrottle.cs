using System;
using System.Windows;
using System.Windows.Threading;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed class DispatcherTimerThrottle
	{
		public required DispatcherTimer RefreshTimeoutTimer;

		public int RefreshTicket;

		public required Dispatcher WindowDispatcher;

		internal void CompleteSettingsRefresh()
		{
			RefreshTimeoutTimer.Stop();
			if (_settingsRefreshPending && RefreshTicket == _settingsRefreshTicket)
			{
				_settingsRefreshPending = false;
				Window? settingsWindow = _settingsWindow;
				if (settingsWindow != null)
				{
					ActivateWindow(settingsWindow);
					TrackFirstDraw();
				}
			}
		}

		internal void OnRefreshTimeout(object? _, EventArgs e)
		{
			CompleteSettingsRefresh();
		}

		internal void ScheduleRefreshCompletion()
		{
			WindowDispatcher.BeginInvoke((Action)CompleteSettingsRefresh);
		}
	}
}
