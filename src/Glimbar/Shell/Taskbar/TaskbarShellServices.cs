using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Reflection;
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
	private TasksService? _taskSource;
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

	internal Tasks InitializeShellIntegration(bool nativeTaskbar)
	{
		// TasksService registers a WPF dependency property in its constructor. Reuse it
		// across mode changes, but never install its shell hooks for the menu alone.
		_tasks ??= new Tasks(_taskSource ??= new TasksService());
		if (nativeTaskbar) return _tasks;

		_tasks.Initialize();
		_taskbandRelay ??= TaskbandCallRelay.Create();
		if (_taskbandRelay != null) _taskbandRelay.Enabled = true;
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

	internal void SetMenuForeground(nint hwnd)
	{
		if (_tasks?.GroupedWindows.SourceCollection is not ObservableCollection<ApplicationWindow> windows) return;
		windows.Clear();
		if (hwnd != 0)
			windows.Add(new ApplicationWindow(_taskSource!, hwnd) { State = ApplicationWindow.WindowState.Active });
	}

	internal void ReleaseShellIntegration(bool nativeTaskbar)
	{
		if (nativeTaskbar)
		{
			SetMenuForeground(0);
			return;
		}
		if (_taskbandRelay != null) _taskbandRelay.Enabled = false;
		_minimizeAnimationHook?.Dispose();
		_minimizeAnimationHook = null;
		_tasks?.Dispose();
		// ManagedShell 0.0.374 unhooks both callbacks on Dispose, but leaves their
		// handles nonzero. Initialize would silently skip them when the Dock returns.
		const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
		typeof(TasksService).GetField("cloakEventHook", flags)?.SetValue(null, nint.Zero);
		typeof(TasksService).GetField("moveEventHook", flags)?.SetValue(null, nint.Zero);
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
