using System;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Updates;
using Glimbar.Windowing;
using Velopack;
using Velopack.Locators;
using Velopack.Logging;

namespace Glimbar.Services.Updates;

internal static class GlimbarUpdateService
{
	private static readonly Lazy<UpdateManager> Manager = new(CreateManager, LazyThreadSafetyMode.ExecutionAndPublication);
	private static readonly SemaphoreSlim DownloadGate = new(1, 1);
	private static VelopackAsset? _pendingApply;
	private static VelopackAsset? _pendingExitApply;
	private static int _updateSource = (int)UpdateSourceKind.Auto;

	internal static UpdateSourceKind CurrentUpdateSource => (UpdateSourceKind)Volatile.Read(ref _updateSource);

	public static void SetUpdateSource(string? value) =>
		Volatile.Write(ref _updateSource, (int)UpdateSourceRules.Parse(value));

	public static bool IsManagedCopy => Manager.Value.IsInstalled;

	public static bool IsPortable => Manager.Value.IsPortable;

	public static VelopackAsset? PendingRestart => Manager.Value.UpdatePendingRestart;

	public static bool HasPendingApply => Volatile.Read(ref _pendingApply) is not null;

	public static bool HasPendingExitApply => Volatile.Read(ref _pendingExitApply) is not null;

	public static async Task<UpdateInfo?> CheckForUpdatesAsync()
	{
		UpdateManager manager = Manager.Value;
		if (!manager.IsInstalled) return null;
		return await manager.CheckForUpdatesAsync().ConfigureAwait(false);
	}

	public static async Task DownloadAsync(UpdateInfo update, Action<int>? progress, CancellationToken cancellationToken)
	{
		await DownloadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			VelopackAsset? pending = PendingRestart;
			if (pending is not null && pending.Version >= update.TargetFullRelease.Version)
			{
				return;
			}
			await Manager.Value.DownloadUpdatesAsync(update, progress, cancellationToken).ConfigureAwait(false);
		}
		finally
		{
			DownloadGate.Release();
		}
	}

	public static void RequestRestart(VelopackAsset release) => Volatile.Write(ref _pendingApply, release);

	public static void RequestApplyOnExit(VelopackAsset release) => Volatile.Write(ref _pendingExitApply, release);

	public static bool TryApplyPendingUpdate(out string? error)
	{
		error = null;
		VelopackAsset? release = Interlocked.Exchange(ref _pendingApply, null);
		if (release is null) return false;
		try
		{
			AppLogger.Log($"Update: applying {release.Version} and restarting.");
			AppLogger.Flush();
			Manager.Value.WaitExitThenApplyUpdates(release, silent: false, restart: true);
			TerminateForUpdate();
			return true;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Update: could not apply: " + exception);
			error = exception.Message;
			return false;
		}
	}

	public static bool TryApplyPendingUpdateOnExit(out string? error)
	{
		error = null;
		VelopackAsset? release = Interlocked.Exchange(ref _pendingExitApply, null);
		if (release is null) return false;
		try
		{
			AppLogger.Log($"Update: applying {release.Version} on exit.");
			AppLogger.Flush();
			Manager.Value.WaitExitThenApplyUpdates(release, silent: true, restart: false);
			TerminateForUpdate();
			return true;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Update: could not apply on exit: " + exception);
			error = exception.Message;
			return false;
		}
	}

	private static void TerminateForUpdate()
	{
		// Velopack's ApplyUpdatesAndRestart ends with Environment.Exit, which can hang in this process's shutdown hooks.
		if (!Win32NativeApi.TerminateProcess(Win32NativeApi.GetCurrentProcess(), 0))
		{
			throw new InvalidOperationException("Windows did not terminate the process for the update.");
		}
	}

	private static UpdateManager CreateManager()
	{
		VelopackLocator.Current.AddLogger(new AppVelopackLogger());
		return new UpdateManager(new GlimbarUpdateSource());
	}

	private sealed class AppVelopackLogger : IVelopackLogger
	{
		public void Log(VelopackLogLevel logLevel, string? message, Exception? exception)
		{
			if (logLevel < VelopackLogLevel.Warning) return;
			string detail = exception is null ? message ?? "" : $"{message ?? ""} ({exception.Message})";
			AppLogger.Log($"Velopack {logLevel}: {detail}");
		}
	}
}
