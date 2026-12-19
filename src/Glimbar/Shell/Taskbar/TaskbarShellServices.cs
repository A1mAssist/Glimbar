using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using ManagedShell.WindowsTasks;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Shell.Taskbar;

internal sealed class TaskbarShellServices
{
	private readonly object _dispatcherLock = new object();
	private readonly object _announcementLock = new object();
	private Dispatcher? _dispatcher;
	private Tasks? _tasks;
	private TaskbandCallRelay? _taskbandRelay;
	private TaskbarMinimizeAnimationHook? _minimizeAnimationHook;
	private double? _lastAnnouncementSeconds;
	private bool _announcementLoaded;

	internal BarPlacementCalculator MinimizePlacement { get; } = new();

	internal Dispatcher Dispatcher
	{
		get
		{
			lock (_dispatcherLock)
			{
				if (_dispatcher != null)
				{
					return _dispatcher;
				}
				var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
				Thread thread = new Thread(() =>
				{
					Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
					dispatcher.UnhandledException += static (_, unhandledException) =>
					{
						AppLogger.Log("Shell thread: " + unhandledException.Exception);
						unhandledException.Handled = true;
					};
					ready.SetResult(dispatcher);
					Dispatcher.Run();
				});
				thread.IsBackground = true;
				thread.Name = "Glimbar shell";
				thread.SetApartmentState(ApartmentState.STA);
				thread.Start();
				return _dispatcher = ready.Task.GetAwaiter().GetResult();
			}
		}
	}

	internal Tasks? Tasks => _tasks;

	internal TaskbandCallRelay? TaskbandRelay => _taskbandRelay;

	internal Tasks InitializeShellIntegration()
	{
		if (_tasks == null)
		{
			Tasks tasks = new Tasks(new TasksService());
			tasks.Initialize();
			_tasks = tasks;
		}
		if (_taskbandRelay == null)
		{
			_taskbandRelay = TaskbandCallRelay.Create();
		}
		if (_minimizeAnimationHook == null)
		{
			_minimizeAnimationHook = new TaskbarMinimizeAnimationHook(MinimizePlacement);
		}
		else
		{
			_minimizeAnimationHook.AnswerLast();
		}
		_taskbandRelay?.RefreshTaskband();
		return _tasks;
	}

	internal void RefreshTaskband() => _taskbandRelay?.RefreshTaskband();

	internal double GetTrayStartDelay()
	{
		lock (_announcementLock)
		{
			if (!_announcementLoaded)
			{
				_announcementLoaded = true;
				try
				{
					string path = GetTrayAnnouncementPath();
					if (File.Exists(path) && double.TryParse(File.ReadAllText(path), NumberStyles.Float, CultureInfo.InvariantCulture, out double result))
					{
						_lastAnnouncementSeconds = result;
					}
				}
				catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
				{
					AppLogger.Log("Taskbar: " + exception.Message);
				}
			}
			return TrayLookPolicy.GetRemainingCooldownSeconds(GetUnixTimeSeconds(), _lastAnnouncementSeconds, TaskbarMessageWindow.HasLivelyWindow());
		}
	}

	internal void RecordTrayAnnouncement()
	{
		double announcedAt = GetUnixTimeSeconds();
		lock (_announcementLock)
		{
			_lastAnnouncementSeconds = announcedAt;
			_announcementLoaded = true;
		}
		try
		{
			File.WriteAllText(GetTrayAnnouncementPath(), announcedAt.ToString("R", CultureInfo.InvariantCulture));
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			AppLogger.Log("Taskbar: " + exception.Message);
		}
	}

	private static string GetTrayAnnouncementPath()
	{
		return Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "tray-announced");
	}

	private static double GetUnixTimeSeconds()
	{
		return (double)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
	}
}
