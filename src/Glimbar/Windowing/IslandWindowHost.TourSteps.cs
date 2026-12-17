using System;
using System.Collections.Generic;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Shell.Taskbar;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static TourStageRenderer? _tourStage;

	public static void ShowTourOverlay(AppSettings settings, IReadOnlyList<TourStep> steps, TaskbarScene? taskbarScene, Action onFinished)
	{
		GetUiDispatcher().BeginInvoke((Action)(() =>
		{
			ApplyThemeSettings(settings);
			_tourStage?.Dispose();
			_tourStage = null;
			try
			{
				TourStageRenderer stage = new(settings, steps, taskbarScene);
				_tourStage = stage;
				stage.Finished += () =>
				{
					if (ReferenceEquals(_tourStage, stage))
					{
						_tourStage = null;
					}
					onFinished();
				};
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
	}
}
