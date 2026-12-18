using System;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Services.Updates;
using Glimbar.Windowing;
using Velopack;

namespace Glimbar.App.Features.Updates;

internal sealed class UpdateCoordinator : IDisposable
{
	private static readonly TimeSpan InitialCheckDelay = TimeSpan.FromSeconds(30);
	private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

	private readonly Func<AppSettings> _settings;
	private readonly Func<string> _shutdownReason;
	private readonly Func<bool> _isDemo;
	private readonly Action<Action> _post;
	private readonly Action<string, string, Action> _notify;
	private readonly Action<string, string> _openSettings;
	private readonly object _gate = new();
	private Timer? _timer;
	private int _checkRunning;
	private int _downloadRunning;
	private string? _notifiedVersion;
	private bool _notifiedReady;
	private volatile bool _stopped;

	internal UpdateCoordinator(
		Func<AppSettings> settings,
		Func<string> shutdownReason,
		Func<bool> isDemo,
		Action<Action> post,
		Action<string, string, Action> notify,
		Action<string, string> openSettings)
	{
		_settings = settings;
		_shutdownReason = shutdownReason;
		_isDemo = isDemo;
		_post = post;
		_notify = notify;
		_openSettings = openSettings;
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
		if (previous is not null && previous.AutoCheckForUpdates != settings.AutoCheckForUpdates)
			Sync();
	}

	private void Sync()
	{
		lock (_gate)
		{
			if (_stopped)
				return;
			bool enabled = _settings().AutoCheckForUpdates && GlimbarUpdateService.IsManagedCopy;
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
		if (_stopped || !_settings().AutoCheckForUpdates)
			return;
		if (Interlocked.Exchange(ref _checkRunning, 1) != 0)
			return;
		_ = CheckInBackgroundAsync();
	}

	private async Task CheckInBackgroundAsync()
	{
		try
		{
			UpdateInfo? update = await GlimbarUpdateService.CheckForUpdatesAsync().ConfigureAwait(false);
			if (_stopped || !_settings().AutoCheckForUpdates)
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
			if (!_settings().AutoUpdate)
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
				if (_stopped || !_settings().AutoCheckForUpdates)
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
				_settings().AutoUpdate
					? "Glimbar {0} is ready. It will install when you quit."
					: "Glimbar {0} is ready. Restart to finish updating.", version)
			: GlimbarLocalization.TranslateFormat("Version {0} is ready. Open Settings to download it.", version);
		AppLogger.Log($"Update: {version} available; shown as an island notice.");
		_notify(
			GlimbarLocalization.Translate("Glimbar update available"),
			body,
			() => _openSettings("About", "Updates"));
	}

	internal void PrepareAutomaticUpdateOnExit()
	{
		AppSettings settings = _settings();
		if (_isDemo() || !settings.AutoUpdate || !GlimbarUpdateService.IsManagedCopy)
			return;
		if (GlimbarUpdateService.HasPendingApply)
			return;
		string reason = _shutdownReason();
		if (reason.Length == 0 ||
			reason.Contains("restart", StringComparison.OrdinalIgnoreCase) ||
			reason.Contains("rescue", StringComparison.OrdinalIgnoreCase) ||
			reason.Contains("installing an update", StringComparison.OrdinalIgnoreCase))
			return;
		if (GlimbarUpdateService.PendingRestart is { } release)
			GlimbarUpdateService.RequestApplyOnExit(release);
	}

	public void Dispose() => Stop();
}
