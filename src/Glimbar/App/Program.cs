using System;
using System.Threading;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;

namespace Glimbar.App;

internal static class Program
{
	internal const string SingleInstanceMutexName = "Local\\Glimbar.SingleInstance";
	private const int ShutdownWatchdogDelayMilliseconds = 5_000;

	[STAThread]
	internal static int Main(string[] arguments)
	{
		StartupProfiler.RecordCheckpoint("Main");
		Win32NativeApi.SetProcessDpiAwarenessContext(Win32NativeApi.PerMonitorV2DpiAwarenessContext);

		if (StartupCommandLine.TryParseCommand(arguments, out StartupCommand command))
		{
			return ExecuteCommand(command);
		}

		arguments = RestartHandoffService.ConsumeHandoff(arguments);

		using Mutex singleInstanceMutex = new(
			initiallyOwned: true,
			SingleInstanceMutexName,
			out bool createdNew);

		if (!createdNew)
		{
			AppLogger.Log("Another desktop instance is already running; exiting.");
			return 0;
		}

		StartupProfiler.RecordCheckpoint("single instance checked");
		PrepareInteractiveStartup();
		return RunInteractiveApplication(arguments);
	}

	private static void PrepareInteractiveStartup()
	{
		ShortcutCreator.UpdateExistingShortcutAppIds();
		StartupProfiler.RecordCheckpoint("shortcuts");

		CrashTrailReader.RecordStartup();
		StartupProfiler.RecordCheckpoint("crash trail");

		CrashDumpWriter.InstallNativeCrashHandler();
		CrashDumpWriter.ScheduleNativeCrashTest();
	}

	private static int RunInteractiveApplication(string[] arguments)
	{
		using StartupExceptionHandlers exceptionHandlers = new();

		try
		{
			StartupProfiler.RecordCheckpoint("crash capture");

			var controller = new IslandController();
			exceptionHandlers.AttachController(controller);
			StartupProfiler.RecordCheckpoint("App made");

			controller.DemoMode = StartupCommandLine.GetDemoMode(arguments);
			controller.OpenSettingsOnStartup = StartupCommandLine.HasSettingsArgument(arguments);

			int exitCode = controller.Run();
			SurfaceSafetyGuard.ResetRollout();
			WallpaperSafetyGuard.ClearRecovery();
			CrashTrailReader.RemoveRunMarker();

			StartShutdownWatchdog(exitCode);
			controller.Dispose();
			NightLightService.CompleteShutdown(exitCode);
			return exitCode;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Fatal: " + exception);
			exceptionHandlers.TryRestoreShellAfterCrash();
			AppLogger.Flush();
			CrashHandler.ShowCrashDialog(exception);
			return 1;
		}
	}

	private static int ExecuteCommand(StartupCommand command)
	{
		string[] arguments = command.Arguments;

		return command.Kind switch
		{
			StartupCommandKind.ConsoleInput => ConsoleInputInjector.RunHelperCommand(arguments),
			StartupCommandKind.NightLightHelper => NightLightService.RunHelperCommand(arguments),
			StartupCommandKind.WriteDump => CrashDumpWriter.WriteDumpCommand(arguments),
			StartupCommandKind.TaskbarGuard => TaskbarGuard.RunGuardCommand(arguments),
			StartupCommandKind.WallpaperCheck => WallpaperCheckCommand.RunWallpaperCheck(arguments),
			StartupCommandKind.StartMenuCheck => StartMenuController.RunStartMenuCheck(arguments),

			StartupCommandKind.Tile => NotifyEndpointClient.TrySetTile(
				id: arguments[1],
				title: arguments[2],
				value: arguments[3],
				detail: arguments.Length > 4 ? arguments[4] : string.Empty,
				state: arguments.Length > 5 ? arguments[5] : string.Empty) ? 0 : 1,
			StartupCommandKind.Untile => NotifyEndpointClient.TryRemoveTile(arguments[1]) ? 0 : 1,
			StartupCommandKind.OpenWeb => NotifyEndpointClient.TryOpenWebsite(arguments[1]) ? 0 : 1,
			StartupCommandKind.OpenShelf => NotifyEndpointClient.TryAddToShelf(arguments[1]) ? 0 : 1,
			StartupCommandKind.Notify => NotifyEndpointClient.TrySendNotification(
				title: arguments[1],
				body: arguments.Length > 2 ? arguments[2] : string.Empty) ? 0 : 1,

			_ => throw new ArgumentOutOfRangeException(nameof(command), command.Kind, "Unknown startup command.")
		};
	}

	private static void StartShutdownWatchdog(int exitCode)
	{
		var shutdownWatchdog = new Thread(() =>
		{
			Thread.Sleep(ShutdownWatchdogDelayMilliseconds);
			AppLogger.Log("Shutdown did not finish in time; exiting anyway.");
			Environment.Exit(exitCode);
		})
		{
			IsBackground = true,
			Name = "Glimbar shutdown watchdog"
		};

		shutdownWatchdog.Start();
	}
}
