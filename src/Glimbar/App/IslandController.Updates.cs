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

	private readonly object _updateCheckGate = new();
	private Timer? _updateCheckTimer;
	private int _updateCheckRunning;
	private int _updateDownloadRunning;
	private string? _notifiedUpdateVersion;
	private bool _notifiedUpdateReady;
	private volatile bool _updateChecksStopped;

	private void StartAutomaticUpdateCheck()
	{
		if (!GlimbarUpdateService.IsManagedCopy)
		{
			AppLogger.Log("Update check: automatic checks are unavailable for this copy.");
			return;
		}
		SyncAutomaticUpdateCheck();
	}

	private void StopAutomaticUpdateCheck()
	{
		_updateChecksStopped = true;
		lock (_updateCheckGate)
		{
			_updateCheckTimer?.Dispose();
			_updateCheckTimer = null;
		}
	}

	private void ApplyUpdateSettings(AppSettings settings, AppSettings? previous)
	{
		if (previous is not null && previous.AutoCheckForUpdates != settings.AutoCheckForUpdates)
		{
			SyncAutomaticUpdateCheck();
		}
	}

	private void SyncAutomaticUpdateCheck()
	{
		lock (_updateCheckGate)
		{
			if (_updateChecksStopped) return;
			bool enabled = _settings.AutoCheckForUpdates && GlimbarUpdateService.IsManagedCopy;
			if (!enabled)
			{
				_updateCheckTimer?.Dispose();
				_updateCheckTimer = null;
				return;
			}
			if (_updateCheckTimer is not null) return;
			_updateCheckTimer = new Timer(_ => BeginAutomaticUpdateCheck(), null, Timeout.Infinite, Timeout.Infinite);
			_updateCheckTimer.Change(InitialUpdateCheckDelay, UpdateCheckInterval);
			AppLogger.Log("Update check: automatic checks scheduled.");
		}
	}

	private void BeginAutomaticUpdateCheck()
	{
		if (_updateChecksStopped || !_settings.AutoCheckForUpdates) return;
		if (Interlocked.Exchange(ref _updateCheckRunning, 1) != 0) return;
		_ = CheckForUpdatesInBackgroundAsync();
	}

	private async Task CheckForUpdatesInBackgroundAsync()
	{
		try
		{
			UpdateInfo? update = await GlimbarUpdateService.CheckForUpdatesAsync().ConfigureAwait(false);
			if (_updateChecksStopped || !_settings.AutoCheckForUpdates) return;
			VelopackAsset? downloaded = GlimbarUpdateService.PendingRestart;
			bool readyToRestart = downloaded is not null &&
				(update is null || downloaded.Version >= update.TargetFullRelease.Version);
			if (readyToRestart)
			{
				string readyVersion = downloaded!.Version.ToString();
				PostToMainThread(() => NotifyUpdateAvailable(readyVersion, readyToRestart: true));
				return;
			}
			if (update is null)
			{
				AppLogger.Log("Update check: no update available.");
				return;
			}
			string version = update.TargetFullRelease.Version.ToString();
			if (!_settings.AutoUpdate)
			{
				PostToMainThread(() => NotifyUpdateAvailable(version, readyToRestart: false));
				return;
			}
			if (Interlocked.Exchange(ref _updateDownloadRunning, 1) != 0)
			{
				AppLogger.Log("Update: automatic download already in progress.");
				return;
			}
			try
			{
				AppLogger.Log($"Update: downloading {version} in the background.");
				await GlimbarUpdateService.DownloadAsync(update, static _ => { }, CancellationToken.None).ConfigureAwait(false);
				if (_updateChecksStopped || !_settings.AutoCheckForUpdates) return;
				PostToMainThread(() => NotifyUpdateAvailable(version, readyToRestart: true));
			}
			finally
			{
				Volatile.Write(ref _updateDownloadRunning, 0);
			}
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
		if (_updateChecksStopped) return;
		if (_notifiedUpdateVersion == version && (_notifiedUpdateReady || !readyToRestart)) return;
		_notifiedUpdateVersion = version;
		_notifiedUpdateReady = readyToRestart;
		string body = readyToRestart
			? GlimbarLocalization.TranslateFormat(
				_settings.AutoUpdate
					? "Glimbar {0} is ready. It will install when you quit."
					: "Glimbar {0} is ready. Restart to finish updating.", version)
			: GlimbarLocalization.TranslateFormat("Version {0} is ready. Open Settings to download it.", version);
		AppLogger.Log($"Update: {version} available; shown as an island notice.");
		ShowNotification(
			GlimbarLocalization.Translate("Glimbar update available"),
			body,
			() => OpenSettingsSection("About", "Updates"),
			8f,
			NoticeGlyph.Download);
	}

	private void PrepareAutomaticUpdateOnExit()
	{
		if (DemoMode is not null || !_settings.AutoUpdate || !GlimbarUpdateService.IsManagedCopy) return;
		if (GlimbarUpdateService.HasPendingApply) return;
		string reason = _shutdownReason;
		if (reason.Length == 0 ||
			reason.Contains("restart", StringComparison.OrdinalIgnoreCase) ||
			reason.Contains("rescue", StringComparison.OrdinalIgnoreCase) ||
			reason.Contains("installing an update", StringComparison.OrdinalIgnoreCase))
		{
			return;
		}
		if (GlimbarUpdateService.PendingRestart is { } release)
		{
			GlimbarUpdateService.RequestApplyOnExit(release);
		}
	}
}
