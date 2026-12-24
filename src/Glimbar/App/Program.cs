using System;
using System.Diagnostics;
using System.Threading;
using Glimbar.Core.Common;
using Glimbar.Platform;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Services.Integrations;
using Glimbar.Services.Updates;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using Velopack;

namespace Glimbar.App;

internal static class Program
{
	internal const string SingleInstanceMutexName = "Local\\Glimbar.SingleInstance";
	private const int ShutdownWatchdogDelayMilliseconds = 8_000;
	private const string RestartedAfterServicingArgument = "--restarted-after-servicing";
	private const uint RestartNoCrash = 0x1;
	private const uint RestartNoHang = 0x2;
	private const uint RestartNoReboot = 0x8;

	[STAThread]
	internal static int Main(string[] arguments)
	{
		PlatformLog.Sink = AppLogger.Log;
		PlatformLog.FlushSink = AppLogger.Flush;
		StartupProfiler.RecordCheckpoint("Main");
		// Velopack hooks run before normal startup. Keep this before command parsing and the single-instance mutex.
		VelopackApp.Build()
			.SetAutoApplyOnStartup(false)
			.OnAfterInstallFastCallback(_ => StartupRegistration.RepairStartupPath())
			.OnAfterUpdateFastCallback(_ => StartupRegistration.RepairStartupPath())
			.OnBeforeUninstallFastCallback(_ => StartupRegistration.RemoveForCurrentInstall())
			.Run();
		Environment.CurrentDirectory = AppContext.BaseDirectory;
		Win32NativeApi.SetProcessDpiAwarenessContext(Win32NativeApi.PerMonitorV2DpiAwarenessContext);

		if (StartupCommandLine.TryParseCommand(arguments, out StartupCommand command))
		{
			return ExecuteCommand(command);
		}

		bool activateExisting = StartupCommandLine.ShouldActivateExistingInstance(arguments);
		arguments = RestartHandoffService.ConsumeHandoff(arguments);

		using Mutex singleInstanceMutex = new(
			initiallyOwned: true,
			SingleInstanceMutexName,
			out bool createdNew);

		if (!createdNew)
		{
			ExistingInstanceAnswer answer = SingleInstanceActivationService.RequestExistingInstance(activateExisting, 2500);
			if (answer == ExistingInstanceAnswer.Acknowledged)
			{
				AppLogger.Log(activateExisting
					? "Another desktop instance is already running; asked it to open Settings."
					: "Another desktop instance answered; leaving it running.");
				return 0;
			}
			if (!SingleInstanceRecovery.TryTakeOver(singleInstanceMutex, answer))
				return 0;
		}

		StartupProfiler.RecordCheckpoint("single instance checked");
		int exitCode;
		using (SingleInstanceActivationService activation = new())
		{
			PrepareInteractiveStartup();
			exitCode = RunInteractiveApplication(arguments, activation);
		}
		return FinishDesktopShutdown(exitCode);
	}

	private static int FinishDesktopShutdown(int exitCode)
	{
		// Native teardown can hang after Main returns, leaving the guard and updater waiting forever.
		AppLogger.Flush();
		if (!Win32NativeApi.TerminateProcess(Win32NativeApi.GetCurrentProcess(), (uint)exitCode))
			AppLogger.Log("Shutdown: Windows declined direct exit; returning normally.");
		return exitCode;
	}

	private static void PrepareInteractiveStartup()
	{
		RegisterRestartAfterServicing();
		ShortcutCreator.UpdateExistingShortcutAppIds();
		StartupProfiler.RecordCheckpoint("shortcuts");

		CrashTrailReader.RecordStartup();
		StartupProfiler.RecordCheckpoint("crash trail");

		CrashDumpWriter.InstallNativeCrashHandler();
		CrashDumpWriter.ScheduleNativeCrashTest();
	}

	private static void RegisterRestartAfterServicing()
	{
		// Windows closes apps with ENDSESSION_CLOSEAPP during package servicing; only registered apps come back.
		int result = Win32NativeApi.RegisterApplicationRestart(
			RestartedAfterServicingArgument,
			RestartNoCrash | RestartNoHang | RestartNoReboot);
		if (result < 0)
		{
			AppLogger.Log($"Startup: Windows did not register Glimbar for restart after servicing (0x{result:X8})");
		}
	}

	private static int RunInteractiveApplication(string[] arguments, SingleInstanceActivationService activation)
	{
		using StartupExceptionHandlers exceptionHandlers = new();

		try
		{
			StartupProfiler.RecordCheckpoint("crash capture");

			var controller = new IslandController();
			exceptionHandlers.AttachController(controller);
			activation.Start(
				acknowledged => controller.OpenSettingsFromExternalLaunch(true, acknowledged),
				acknowledged => controller.OpenSettingsFromExternalLaunch(false, acknowledged));
			StartupProfiler.RecordCheckpoint("App made");

			controller.ConfigureDemo(StartupCommandLine.GetDemoMode(arguments));
			controller.OpenSettingsOnStartup = StartupCommandLine.HasSettingsArgument(arguments);

			int exitCode = controller.Run();
			activation.Stop();
			SurfaceSafetyGuard.ResetRollout();
			WallpaperSafetyGuard.ClearRecovery();
			CrashTrailReader.RemoveRunMarker();

			bool pendingRestart = GlimbarUpdateService.HasPendingApply;
			bool pendingExitApply = GlimbarUpdateService.HasPendingExitApply;
			bool updating = pendingRestart || pendingExitApply;
			string? updateError = null;
			bool updateArmed = updating && GlimbarUpdateService.TryArmPendingUpdate(pendingRestart, out updateError);
			ManualResetEventSlim shutdownWatchdog = StartShutdownWatchdog(ShutdownWatchdogDelayMilliseconds);
			try
			{
				controller.Dispose();
			}
			catch (Exception cleanupError)
			{
				// A cleanup failure must not open a modal crash dialog and keep the single-instance lock alive.
				AppLogger.Log("Shutdown cleanup failed: " + cleanupError);
				exceptionHandlers.TryRestoreShellAfterCrash();
				AppLogger.Flush();
			}
			finally
			{
				shutdownWatchdog.Set();
			}
			if (updateArmed)
				return 0;
			if (pendingRestart)
			{
				ReportUpdateFailure(updateError);
				exitCode = 1;
			}
			else if (pendingExitApply)
				AppLogger.Log("Update: not installed on exit: " + (updateError ?? "unknown error"));
			NightLightService.WaitForPendingChanges();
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
			StartupCommandKind.OpenShelf => NotifyEndpointClient.TryAddToShelf(arguments[1]) ? 0 : 1,
			StartupCommandKind.Notify => NotifyEndpointClient.TrySendNotification(
				title: arguments[1],
				body: arguments.Length > 2 ? arguments[2] : string.Empty) ? 0 : 1,

			_ => throw new ArgumentOutOfRangeException(nameof(command), command.Kind, "Unknown startup command.")
		};
	}

	private static ManualResetEventSlim StartShutdownWatchdog(int delayMilliseconds)
	{
		var cancellation = new ManualResetEventSlim(false);
		var shutdownWatchdog = new Thread(() =>
		{
			if (cancellation.Wait(delayMilliseconds))
				return;
			AppLogger.Log("Shutdown did not finish in time; exiting anyway.");
			AppLogger.Flush();
			Process.GetCurrentProcess().Kill();
		})
		{
			IsBackground = true,
			Name = "Glimbar shutdown watchdog"
		};

		shutdownWatchdog.Start();
		return cancellation;
	}

	private static void ReportUpdateFailure(string? error)
	{
		AppLogger.Log("Update: not installed: " + (error ?? "unknown error"));
		AppLogger.Flush();
		System.Windows.MessageBox.Show(
			GlimbarLocalization.Translate("Glimbar could not finish installing the update. Open Glimbar and try again."),
			GlimbarLocalization.Translate("Update not installed"),
			System.Windows.MessageBoxButton.OK,
			System.Windows.MessageBoxImage.Warning);
	}
}
