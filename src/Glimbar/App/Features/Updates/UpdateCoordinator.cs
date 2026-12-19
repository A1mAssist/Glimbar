using System;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App.Features.Demo;
using Glimbar.App.Features.Lifecycle;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.Settings;
using Glimbar.App.Runtime;
using Glimbar.Core.Updates;
using Glimbar.Scene;
using Glimbar.Services.Updates;
using Glimbar.Windowing;
using Velopack;

namespace Glimbar.App.Features.Updates;

internal sealed class UpdateCoordinator : IDisposable
{
	private static readonly TimeSpan InitialCheckDelay = TimeSpan.FromSeconds(30);
	private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

	private readonly RuntimeSettingsStore _settingsStore;
	private readonly NotificationCoordinator _notifications;
	private readonly SettingsCoordinator _settingsCoordinator;
	private readonly Action<Action> _post;
	private LifecycleCoordinator _lifecycle = null!;
	private DemoCoordinator _demo = null!;
	private readonly object _gate = new();
	private Timer? _timer;
	private int _checkRunning;
	private int _downloadRunning;
	private string? _notifiedVersion;
	private bool _notifiedReady;
	private volatile bool _stopped;

	internal UpdateCoordinator(
		RuntimeSettingsStore settingsStore,
		NotificationCoordinator notifications,
		SettingsCoordinator settingsCoordinator,
		Action<Action> post)
	{
		_settingsStore = settingsStore;
		_notifications = notifications;
		_settingsCoordinator = settingsCoordinator;
		_post = post;
		GlimbarUpdateService.SetUpdateSource(settingsStore.Current.UpdateSource);
	}

	internal void AttachCollaborators(LifecycleCoordinator lifecycle, DemoCoordinator demo)
	{
		_lifecycle = lifecycle;
		_demo = demo;
	}

	internal void Start()
	{
		if (!GlimbarUpdateService.IsManagedCopy)
		{
			AppLogger.Log("Update check: automatic checks are unavailable for this copy.");
			return;
		}
		Sync();
	}

	internal void Stop()
	{
		_stopped = true;
		lock (_gate)
		{
			_timer?.Dispose();
			_timer = null;
		}
	}

	internal void ApplySettings(AppSettings settings, AppSettings? previous)
	{
		if (previous is null || !string.Equals(previous.UpdateSource, settings.UpdateSource, StringComparison.Ordinal))
			GlimbarUpdateService.SetUpdateSource(settings.UpdateSource);
		if (previous is not null && previous.AutoCheckForUpdates != settings.AutoCheckForUpdates)
			Sync();
	}

	private void Sync()
	{
		lock (_gate)
		{
			if (_stopped)
				return;
			bool enabled = _settingsStore.Current.AutoCheckForUpdates && GlimbarUpdateService.IsManagedCopy;
			if (!enabled)
			{
				_timer?.Dispose();
				_timer = null;
				return;
			}
			if (_timer is not null)
				return;
			_timer = new Timer(_ => BeginCheck(), null, Timeout.Infinite, Timeout.Infinite);
			_timer.Change(InitialCheckDelay, CheckInterval);
			AppLogger.Log("Update check: automatic checks scheduled.");
		}
	}

	private void BeginCheck()
	{
		if (_stopped || !_settingsStore.Current.AutoCheckForUpdates)
			return;
		if (Interlocked.Exchange(ref _checkRunning, 1) != 0)
			return;
		_ = CheckInBackgroundAsync();
	}

	private async Task CheckInBackgroundAsync()
	{
		try
		{
			UpdateInfo? update;
			try
			{
				update = await GlimbarUpdateService.CheckForUpdatesAsync().ConfigureAwait(false);
			}
			catch (Exception exception)
			{
				VelopackAsset? pending = GlimbarUpdateService.PendingRestart;
				if (pending is null)
					throw;
				AppLogger.Log("Update check: remote check failed; offering the downloaded update instead: " + exception.Message);
				if (_stopped || !_settingsStore.Current.AutoCheckForUpdates)
					return;
				_post(() => NotifyAvailable(pending.Version.ToString(), readyToRestart: true));
				return;
			}
			if (_stopped || !_settingsStore.Current.AutoCheckForUpdates)
				return;
			VelopackAsset? downloaded = GlimbarUpdateService.PendingRestart;
			bool readyToRestart = downloaded is not null &&
				(update is null || downloaded.Version >= update.TargetFullRelease.Version);
			if (readyToRestart)
			{
				string readyVersion = downloaded!.Version.ToString();
				_post(() => NotifyAvailable(readyVersion, readyToRestart: true));
				return;
			}
			if (update is null)
			{
				AppLogger.Log("Update check: no update available.");
				return;
			}
			string version = update.TargetFullRelease.Version.ToString();
			if (!_settingsStore.Current.AutoUpdate)
			{
				_post(() => NotifyAvailable(version, readyToRestart: false));
				return;
			}
			if (Interlocked.Exchange(ref _downloadRunning, 1) != 0)
			{
				AppLogger.Log("Update: automatic download already in progress.");
				return;
			}
			try
			{
				AppLogger.Log($"Update: downloading {version} in the background.");
				await GlimbarUpdateService.DownloadAsync(update, static _ => { }, CancellationToken.None).ConfigureAwait(false);
				if (_stopped || !_settingsStore.Current.AutoCheckForUpdates)
					return;
				_post(() => NotifyAvailable(version, readyToRestart: true));
			}
			finally
			{
				Volatile.Write(ref _downloadRunning, 0);
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Update check: " + exception.Message);
		}
		finally
		{
			Volatile.Write(ref _checkRunning, 0);
		}
	}

	private void NotifyAvailable(string version, bool readyToRestart)
	{
		if (_stopped)
			return;
		if (_notifiedVersion == version && (_notifiedReady || !readyToRestart))
			return;
		_notifiedVersion = version;
		_notifiedReady = readyToRestart;
		string body = readyToRestart
			? GlimbarLocalization.TranslateFormat(
				_settingsStore.Current.AutoUpdate
					? "Glimbar {0} is ready. It will install when you quit."
					: "Glimbar {0} is ready. Restart to finish updating.", version)
			: GlimbarLocalization.TranslateFormat("Version {0} is ready. Open Settings to download it.", version);
		AppLogger.Log(readyToRestart
			? $"Update: {version} is downloaded and ready; shown as an island notice."
			: $"Update: {version} available; shown as an island notice.");
		_notifications.Show(
			GlimbarLocalization.Translate("Glimbar update available"),
			body,
			() => _settingsCoordinator.OpenSettingsSection("About", "Updates"),
			8f,
			NoticeGlyph.Download);
	}

	internal void PrepareAutomaticUpdateOnExit()
	{
		if (!UpdateExitRules.ShouldApplyOnExit(
				_demo.Mode is not null,
				_settingsStore.Current.AutoUpdate,
				GlimbarUpdateService.IsManagedCopy,
				GlimbarUpdateService.HasPendingApply,
				_lifecycle.ShutdownReason,
				_lifecycle.SessionEnded))
			return;
		if (GlimbarUpdateService.PendingRestart is { } release)
			GlimbarUpdateService.RequestApplyOnExit(release);
	}

	public void Dispose() => Stop();
}
