using System;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Scene;
using Glimbar.Services.Updates;
using Glimbar.Windowing;
using Velopack;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private static readonly TimeSpan InitialUpdateCheckDelay = TimeSpan.FromSeconds(30);
	private static readonly TimeSpan UpdateCheckInterval = TimeSpan.FromHours(6);

	private Timer? _updateCheckTimer;
	private int _updateCheckRunning;
	private string? _notifiedUpdateVersion;
	private volatile bool _updateChecksStopped;

	private void StartAutomaticUpdateCheck()
	{
		if (!GlimbarUpdateService.IsManagedCopy)
		{
			AppLogger.Log("Update check: automatic checks are unavailable for this copy.");
			return;
		}
		var timer = new Timer(_ => BeginAutomaticUpdateCheck(), null, Timeout.Infinite, Timeout.Infinite);
		_updateCheckTimer = timer;
		timer.Change(InitialUpdateCheckDelay, UpdateCheckInterval);
		AppLogger.Log("Update check: automatic checks scheduled.");
	}

	private void StopAutomaticUpdateCheck()
	{
		_updateChecksStopped = true;
		Interlocked.Exchange(ref _updateCheckTimer, null)?.Dispose();
	}

	private void BeginAutomaticUpdateCheck()
	{
		if (_updateChecksStopped || Interlocked.Exchange(ref _updateCheckRunning, 1) != 0) return;
		_ = CheckForUpdatesInBackgroundAsync();
	}

	private async Task CheckForUpdatesInBackgroundAsync()
	{
		try
		{
			UpdateInfo? update = await GlimbarUpdateService.CheckForUpdatesAsync().ConfigureAwait(false);
			VelopackAsset? downloaded = GlimbarUpdateService.PendingRestart;
			bool readyToRestart = downloaded is not null &&
				(update is null || downloaded.Version >= update.TargetFullRelease.Version);
			string? version = readyToRestart
				? downloaded!.Version.ToString()
				: update?.TargetFullRelease.Version.ToString();
			if (version is null)
			{
				AppLogger.Log("Update check: no update available.");
				return;
			}
			if (_updateChecksStopped) return;
			PostToMainThread(() => NotifyUpdateAvailable(version, readyToRestart));
		}
		catch (Exception exception)
		{
			AppLogger.Log("Update check: " + exception.Message);
		}
		finally
		{
			Volatile.Write(ref _updateCheckRunning, 0);
		}
	}

	private void NotifyUpdateAvailable(string version, bool readyToRestart)
	{
		if (_updateChecksStopped || _notifiedUpdateVersion == version) return;
		_notifiedUpdateVersion = version;
		string body = readyToRestart
			? GlimbarLocalization.TranslateFormat("Glimbar {0} is ready. Restart to finish updating.", version)
			: GlimbarLocalization.TranslateFormat("Version {0} is ready. Open Settings to download it.", version);
		AppLogger.Log($"Update: {version} available; shown as an island notice.");
		ShowNotification(
			GlimbarLocalization.Translate("Glimbar update available"),
			body,
			() => OpenSettingsSection("About", "Updates"),
			8f,
			NoticeGlyph.Download);
	}
}
