using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Media.NetEase;
using SkiaSharp;
using Windows.Foundation;
using Windows.Media.Control;

namespace Glimbar.Services.Integrations;

public sealed partial class MediaSession : IDisposable
{
	public sealed record MediaSourceFilter
	{
		public string Mode { get; set; }

		public IReadOnlyList<string> Apps { get; set; }

		public MediaSourceFilter(string mode, IReadOnlyList<string> apps)
		{
			this.Mode = mode;
			this.Apps = apps;
		}

		public void Deconstruct(out string mode, out IReadOnlyList<string> apps)
		{
			mode = Mode;
			apps = Apps;
		}
	}

	public record struct MediaClock(bool IsPlaying, LyricMediaTimeline Timeline, bool CanSeek, bool CanSkipNext, bool CanSkipPrevious);

	private readonly object _artworkLock = new object();

	private readonly List<GlobalSystemMediaTransportControlsSession> _attachedSessions = new List<GlobalSystemMediaTransportControlsSession>();

	private GlobalSystemMediaTransportControlsSessionManager? _sessionManager;

	private volatile GlobalSystemMediaTransportControlsSession? _currentSession;

	private readonly NetEaseMediaSource _netease;

	private volatile bool _neteaseFallbackSelected;

	private PlayHistory _playHistory = PlayHistory.Empty;

	private int _artworkVersion;

	private SKImage? _artwork;

	private byte[]? _artworkBytes;

	private readonly object _snapshotLock = new object();

	private int _refreshScheduled;

	private volatile bool _refreshPending;

	private int _refreshGeneration;
	private long _propertyEventAt;

	private CancellationTokenSource? _refreshStop;

	private int _artworkRefreshVersion;

	private int _artworkRefreshSeen;

	private long _artworkRetryNotBefore;

	private long _optimisticSkipUntil;

	private int _optimisticSkipVersion;

	private MediaSnapshot? _optimisticSkipRollback;

	private long _optimisticPlaybackUntil;

	private bool _optimisticPlaybackExpected;

	private int _optimisticPlaybackVersion;

	private int _optimisticPlaybackSkipVersion;

	private MediaSnapshot? _optimisticPlaybackRollback;

	private ArtworkRequest? _artworkLoad;

	private int _refreshFailures;

	private int _managerUnhealthy;

	private const int _managerFailureLimit = 3;

	private static readonly TimeSpan _sessionCheckInterval = TimeSpan.FromSeconds(3);

	private static readonly TimeSpan _metadataReconcileInterval = TimeSpan.FromSeconds(15);

	private static readonly TimeSpan _managerRetryInterval = TimeSpan.FromSeconds(30);

	private TimeSpan _timelineStart;

	private GlobalSystemMediaTransportControlsSession? _snapshotSession;

	private TimelineReport? _lastTimeline;

	private static readonly TimeSpan _timelineClockTolerance = TimeSpan.FromSeconds(5L);

	private const int _maxTitleRetries = 3;

	private int _staleTitleReads;

	private string _lastArtworkTitle = "";

	private volatile MediaSourceFilter _sourceFilter = new MediaSourceFilter("all", Array.Empty<string>());

	private readonly HashSet<string> _seenAppIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private volatile bool _disposed;

	private static readonly TimeSpan _commandTimeout = TimeSpan.FromSeconds(3L);

	// Relative intervals: sample at 50, 130, 240 and 380 ms after a skip command.
	private static readonly TimeSpan[] _trackFollowUps =
	{
		TimeSpan.FromMilliseconds(50),
		TimeSpan.FromMilliseconds(80),
		TimeSpan.FromMilliseconds(110),
		TimeSpan.FromMilliseconds(140)
	};

	private static readonly bool _traceEnabled = Environment.GetEnvironmentVariable("GLIMBAR_MEDIA_DEBUG") == "1";

	private static readonly string _demoTitleFilter = Environment.GetEnvironmentVariable("GLIMBAR_DEMO_MEDIA_TITLE") ?? "";

	private const int _artworkMaxSize = 512;

	private volatile MediaSnapshot _snapshot = MediaSnapshot.Empty;
	public MediaSnapshot Snapshot { get => _snapshot; private set => _snapshot = value; }

	public event Action? SnapshotChanged;

	private static readonly TimeSpan _managerTimeout = TimeSpan.FromSeconds(10L);

	private const int _managerInitAttempts = 3;

	private string? _lastDiagnosticKey;

	private readonly object _diagnosticLock = new object();

	private readonly TimeProvider _clock;
	private readonly ITimer?[] _trackRetries = new ITimer?[TransitionTimings.RefreshDelays.Count];
	private ITimer? _errorRetry;
	private ITimer? _currentSessionPollTimer;
	private readonly CancellationTokenSource _monitorStop = new();
	private Task? _monitorTask;

	private static readonly TimeSpan _currentSessionPollInterval = TimeSpan.FromMilliseconds(200);

	public MediaSession() : this(TimeProvider.System) { }

	internal MediaSession(TimeProvider clock)
	{
		_clock = clock;
		_netease = new NetEaseMediaSource(clock);
	}

	public async Task InitializeAsync()
	{
		Task connection;
		lock (_attachedSessions)
		{
			if (_disposed || _monitorTask != null) return;
			_netease.Changed += OnNeteaseChanged;
			_netease.Start();
			_currentSessionPollTimer ??= _clock.CreateTimer(
				static state => ((MediaSession)state!).PollCurrentSession(),
				this, _currentSessionPollInterval, _currentSessionPollInterval);
			connection = Task.Run(ConnectAsync);
			_monitorTask = MonitorWindows10Async(connection, _monitorStop.Token);
		}
		await connection.ConfigureAwait(false);
	}

	// Reading the same manager again recovers missed player events without creating a
	// new NPSMSvc subscription on every check.
	private async Task MonitorWindows10Async(Task connection, CancellationToken stop)
	{
		await connection.ConfigureAwait(false);
		TimeSpan delay = _sessionManager == null ? _managerRetryInterval : _sessionCheckInterval;
		DateTimeOffset nextManagerConnect = DateTimeOffset.MinValue;
		DateTimeOffset nextMetadataRefresh = _clock.GetUtcNow() + _metadataReconcileInterval;
		DateTimeOffset nextManagerProbe = _clock.GetUtcNow() + _managerProbeInterval;
		while (!stop.IsCancellationRequested)
		{
			try
			{
				await Task.Delay(delay, _clock, stop).ConfigureAwait(false);
				if (stop.IsCancellationRequested || _disposed) return;

				DateTimeOffset now = _clock.GetUtcNow();
				bool reconnect;
				lock (_attachedSessions)
				{
					if (_disposed) return;
					reconnect = _sessionManager == null || Volatile.Read(ref _managerUnhealthy) != 0;
					if (reconnect && _sessionManager != null) DetachManager();
				}
				if (reconnect)
				{
					if (now < nextManagerConnect)
					{
						delay = nextManagerConnect - now;
						continue;
					}
					await ConnectAsync().ConfigureAwait(false);
					if (_sessionManager == null)
					{
						nextManagerConnect = _clock.GetUtcNow() + _managerRetryInterval;
						delay = _managerRetryInterval;
						continue;
					}
					Interlocked.Exchange(ref _refreshFailures, 0);
					Volatile.Write(ref _managerUnhealthy, 0);
					nextManagerConnect = DateTimeOffset.MinValue;
					nextMetadataRefresh = _clock.GetUtcNow() + _metadataReconcileInterval;
					nextManagerProbe = _clock.GetUtcNow() + _managerProbeInterval;
					delay = _sessionCheckInterval;
					continue;
				}

				lock (_attachedSessions)
				{
					if (_disposed || _sessionManager is not { } manager) return;
					AdoptManager(manager);
				}
				if (stop.IsCancellationRequested || _disposed) return;
				if (now >= nextManagerProbe)
				{
					nextManagerProbe = now + _managerProbeInterval;
					await ProbeSessionManagerAsync().ConfigureAwait(false);
					if (stop.IsCancellationRequested || _disposed) return;
				}
				if (_clock.GetUtcNow() >= nextMetadataRefresh)
				{
					nextMetadataRefresh = _clock.GetUtcNow() + _metadataReconcileInterval;
					if (_currentSession != null) ScheduleRefresh();
				}
				delay = _sessionCheckInterval;
			}
			catch (OperationCanceledException) when (stop.IsCancellationRequested)
			{
				return;
			}
			catch (Exception exception)
			{
				if (_disposed) return;
				Volatile.Write(ref _managerUnhealthy, 1);
				nextManagerConnect = _clock.GetUtcNow() + _managerRetryInterval;
				delay = _managerRetryInterval;
				AppLogger.Log("Media session check failed: " + exception.Message);
			}
		}
	}

	private async Task ConnectAsync()
	{
		for (int attempt = 1; attempt <= _managerInitAttempts; attempt++)
		{
			if (_disposed)
			{
				break;
			}
			try
			{
				GlobalSystemMediaTransportControlsSessionManager manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().WaitAsync(_managerTimeout);
				lock (_attachedSessions)
				{
					if (_disposed || _sessionManager != null) return;
					AdoptManager(manager);
				}
				break;
			}
			catch (TimeoutException) when (attempt < _managerInitAttempts)
			{
				AppLogger.Log("MediaService: the media manager did not answer; asking again");
			}
			catch (Exception exception)
			{
				AppLogger.Log("MediaService unavailable: " + exception.Message);
				break;
			}
		}
	}

	public void TogglePlayPause()
	{
		bool netease = _neteaseFallbackSelected;
		int version = BeginOptimisticPlayPause();
		Action? refused = version == 0 ? null : () => RestorePlaybackAfterRefused(version);
		Action? accepted = version == 0 ? null : () => ExtendOptimisticPlayback(version);
		if (netease)
		{
			RunNeteaseCommand(NetEaseMediaCommand.TogglePlayPause, refused, accepted);
			return;
		}
		RunSessionCommand((GlobalSystemMediaTransportControlsSession session) => session.TryTogglePlayPauseAsync(),
			refused: refused, accepted: accepted);
	}

	public void SkipNext()
	{
		if (_neteaseFallbackSelected)
		{
			SkipNeteaseTrack(next: true);
			return;
		}
		SkipTrack((GlobalSystemMediaTransportControlsSession session) => session.TrySkipNextAsync());
	}

	public void SkipPrevious()
	{
		if (_neteaseFallbackSelected)
		{
			SkipNeteaseTrack(next: false);
			return;
		}
		SkipTrack((GlobalSystemMediaTransportControlsSession session) => session.TrySkipPreviousAsync());
	}

	private void SkipTrack(Func<GlobalSystemMediaTransportControlsSession, IAsyncOperation<bool>> command)
	{
		int version = BeginOptimisticSkip();
		Action? refused = version == 0 ? null : () => RestoreTimelineAfterRefusedSkip(version);
		Action? accepted = version == 0 ? null : () => ExtendOptimisticSkip(version);
		RunSessionCommand(command, refused: refused, skipVersion: version, accepted: accepted);
	}

	private int BeginOptimisticSkip()
	{
		bool changed = false;
		DateTimeOffset now = DateTimeOffset.UtcNow;
		int version;
		lock (_snapshotLock)
		{
			MediaSnapshot current = Snapshot;
			if (!current.HasSession) return 0;
			_lastClockRead = Stopwatch.GetTimestamp();
			bool alreadyPending = IsOptimisticSkipPending();
			version = ++_optimisticSkipVersion;
			if (!alreadyPending)
			{
				_optimisticSkipRollback = current;
				Snapshot = ResetTimelineForSkip(current, now);
				changed = true;
			}
			_optimisticSkipUntil = OptimisticDeadline(_commandTimeout);
		}
		if (changed) SnapshotChanged?.Invoke();
		return version;
	}

	internal static MediaSnapshot ResetTimelineForSkip(MediaSnapshot previous, DateTimeOffset now)
	{
		LyricMediaTimeline timeline = previous.Timeline;
		timeline.Position = TimeSpan.Zero;
		timeline.LastUpdated = now;
		return previous with { Timeline = timeline };
	}

	private bool IsOptimisticSkipPending() =>
		_optimisticSkipUntil != 0 && Stopwatch.GetTimestamp() < _optimisticSkipUntil;

	private int BeginOptimisticPlayPause()
	{
		int version;
		lock (_snapshotLock)
		{
			MediaSnapshot previous = Snapshot;
			if (!previous.HasSession) return 0;
			_lastClockRead = Stopwatch.GetTimestamp();
			DateTimeOffset now = DateTimeOffset.UtcNow;
			bool next = !previous.IsPlaying;
			LyricMediaTimeline timeline = previous.Timeline;
			timeline.Position = previous.Timeline.GetPosition(now);
			timeline.LastUpdated = now;
			timeline.IsPlaying = next;
			Snapshot = previous with { IsPlaying = next, Timeline = timeline };
			version = ++_optimisticPlaybackVersion;
			_optimisticPlaybackRollback = previous;
			_optimisticPlaybackSkipVersion = _optimisticSkipVersion;
			_optimisticPlaybackExpected = next;
			_optimisticPlaybackUntil = OptimisticDeadline(_commandTimeout);
		}
		SnapshotChanged?.Invoke();
		return version;
	}

	private bool IsOptimisticPlaybackPending() =>
		_optimisticPlaybackUntil != 0 && Stopwatch.GetTimestamp() < _optimisticPlaybackUntil;

	private static long OptimisticDeadline(TimeSpan duration) =>
		Stopwatch.GetTimestamp() + (long)(Stopwatch.Frequency * duration.TotalSeconds);

	internal static MediaClock HoldOptimisticSkipClock(MediaSnapshot previous, MediaClock clock) =>
		new(previous.IsPlaying, previous.Timeline, clock.CanSeek, clock.CanSkipNext, clock.CanSkipPrevious);

	internal static MediaClock HoldOptimisticPlaybackClock(MediaSnapshot previous, MediaClock clock)
	{
		LyricMediaTimeline timeline = previous.Timeline;
		timeline.IsPlaying = previous.IsPlaying;
		return new MediaClock(previous.IsPlaying, timeline, clock.CanSeek, clock.CanSkipNext, clock.CanSkipPrevious);
	}

	internal static bool ShouldHoldOptimisticSkip(LyricMediaTimeline fresh, LyricMediaTimeline optimistic, DateTimeOffset now)
	{
		if (!fresh.HasDuration) return true;
		TimeSpan allowed = optimistic.GetPosition(now) + TimeSpan.FromMilliseconds(500);
		return fresh.GetPosition(now) > allowed;
	}

	public void SeekToFraction(double fraction)
	{
		MediaSnapshot snapshot = Snapshot;
		if (!snapshot.CanSeek || !snapshot.Timeline.HasDuration)
		{
			return;
		}
		TimeSpan position = TimeSpan.FromTicks((long)(snapshot.Timeline.Duration.Ticks * Math.Clamp(fraction, 0.0, 1.0)));
		long targetTicks = (_timelineStart + position).Ticks;
		lock (_snapshotLock)
		{
			if (ReferenceEquals(Snapshot, snapshot))
			{
				_lastClockRead = Stopwatch.GetTimestamp();
				LyricMediaTimeline timeline = snapshot.Timeline;
				timeline.Position = position;
				timeline.LastUpdated = DateTimeOffset.UtcNow;
				Snapshot = snapshot with { Timeline = timeline };
			}
		}
		SnapshotChanged?.Invoke();
		RunSessionCommand(session => session.TryChangePlaybackPositionAsync(targetTicks), () =>
		{
			lock (_snapshotLock)
			{
				_lastTimeline = null;
			}
			RefreshSnapshot();
		});
	}

	private void RunSessionCommand(
		Func<GlobalSystemMediaTransportControlsSession, IAsyncOperation<bool>> command,
		Action? refused = null,
		int? skipVersion = null,
		Action? accepted = null)
	{
		GlobalSystemMediaTransportControlsSession? session = _currentSession;
		if (session is null)
		{
			refused?.Invoke();
			return;
		}
		Task.Run(async () =>
		{
			try
			{
				bool succeeded = await command(session).AsTask().WaitAsync(_commandTimeout);
				if (!StillCurrent()) return;
				if (!succeeded)
				{
					refused?.Invoke();
					ScheduleRefresh(invalidateCurrent: true);
				}
				else
				{
					accepted?.Invoke();
					ScheduleRefresh(invalidateCurrent: true);
					_ = DelayedSessionRecoveryCheckAsync(this);
					if (skipVersion.HasValue)
					{
						foreach (TimeSpan delay in _trackFollowUps)
						{
							await Task.Delay(delay).ConfigureAwait(false);
							if (!StillCurrent()) return;
							ScheduleRefresh();
						}
					}
				}
			}
			catch (TimeoutException)
			{
				if (!StillCurrent()) return;
				AppLogger.Log("Media command: the player did not answer in time");
				refused?.Invoke();
				ScheduleRefresh(invalidateCurrent: true);
			}
			catch (Exception exception)
			{
				if (!StillCurrent()) return;
				AppLogger.Log("Media command failed: " + exception.Message);
				refused?.Invoke();
				ScheduleRefresh(invalidateCurrent: true);
			}
		});

		bool StillCurrent() => !_disposed && (!skipVersion.HasValue ||
			(ReferenceEquals(session, _currentSession) && (skipVersion.Value == 0 || skipVersion.Value == Volatile.Read(ref _optimisticSkipVersion))));
	}

	private void ExtendOptimisticSkip(int version)
	{
		lock (_snapshotLock)
		{
			if (version == _optimisticSkipVersion && IsOptimisticSkipPending())
				_optimisticSkipUntil = Math.Max(_optimisticSkipUntil,
					OptimisticDeadline(TimeSpan.FromSeconds(1.5)));
		}
	}

	private void ClearOptimisticSkip()
	{
		_optimisticSkipUntil = 0;
		_optimisticSkipRollback = null;
	}

	private void RestoreTimelineAfterRefusedSkip(int version)
	{
		bool restored = false;
		lock (_snapshotLock)
		{
			if (version != _optimisticSkipVersion) return;
			MediaSnapshot? previous = _optimisticSkipRollback;
			ClearOptimisticSkip();
			if (previous is not null && Snapshot.HasSession && Snapshot.AppId == previous.AppId &&
				Snapshot.Title == previous.Title && Snapshot.Artist == previous.Artist &&
				Snapshot.Timeline.Duration == previous.Timeline.Duration)
			{
				DateTimeOffset now = DateTimeOffset.UtcNow;
				bool playing = Snapshot.IsPlaying;
				LyricMediaTimeline timeline = previous.Timeline;
				timeline.Position = previous.Timeline.GetPosition(now);
				timeline.LastUpdated = now;
				timeline.IsPlaying = playing;
				Snapshot = Snapshot with { Timeline = timeline };
				restored = true;
			}
		}
		if (restored) SnapshotChanged?.Invoke();
	}

	private void ExtendOptimisticPlayback(int version)
	{
		lock (_snapshotLock)
		{
			if (version == _optimisticPlaybackVersion && IsOptimisticPlaybackPending())
				_optimisticPlaybackUntil = Math.Max(_optimisticPlaybackUntil,
					OptimisticDeadline(TimeSpan.FromSeconds(1.5)));
		}
	}

	private void RestorePlaybackAfterRefused(int version)
	{
		bool restored = false;
		lock (_snapshotLock)
		{
			if (version != _optimisticPlaybackVersion) return;
			MediaSnapshot? previous = _optimisticPlaybackRollback;
			_optimisticPlaybackUntil = 0;
			_optimisticPlaybackRollback = null;
			if (previous is not null && Snapshot.HasSession)
			{
				DateTimeOffset now = DateTimeOffset.UtcNow;
				LyricMediaTimeline timeline = _optimisticSkipVersion == _optimisticPlaybackSkipVersion
					? previous.Timeline : Snapshot.Timeline;
				timeline.Position = timeline.GetPosition(now);
				timeline.LastUpdated = now;
				timeline.IsPlaying = previous.IsPlaying;
				Snapshot = Snapshot with { IsPlaying = previous.IsPlaying, Timeline = timeline };
				restored = true;
			}
		}
		if (restored) SnapshotChanged?.Invoke();
	}

	private static async Task DelayedSessionRecoveryCheckAsync(MediaSession session)
	{
		await Task.Delay(500).ConfigureAwait(false);
		if (!session._disposed) session.RequestSessionRecoveryCheck();
	}

	// Windows 11 players often update their session data without raising a property event.
	// Poll only the selected session; the expensive manager lookup stays on its slow cadence.
	private void PollCurrentSession()
	{
		if (!CanPollCurrentSession(_currentSession is not null, Volatile.Read(ref _refreshScheduled),
			_refreshPending, Volatile.Read(ref _refreshFailures)))
		{
			return;
		}
		ScheduleRefresh();
	}

	internal static bool CanPollCurrentSession(bool hasSession, int refreshScheduled, bool refreshPending, int refreshFailures) =>
		hasSession && refreshScheduled == 0 && !refreshPending && refreshFailures == 0;

	// Manager ownership, event subscriptions and player selection share one gate.
	private void AdoptManager(GlobalSystemMediaTransportControlsSessionManager manager)
	{
		var sessions = new List<GlobalSystemMediaTransportControlsSession>(manager.GetSessions());
		bool replacing = !ReferenceEquals(manager, _sessionManager);
		var added = new List<GlobalSystemMediaTransportControlsSession>();
		try
		{
			if (replacing)
			{
				manager.CurrentSessionChanged += OnSessionsChanged;
				manager.SessionsChanged += OnSessionsChanged;
			}
			foreach (var session in sessions)
			{
				if (_attachedSessions.Exists(item => ReferenceEquals(item, session))) continue;
				added.Add(session);
				session.MediaPropertiesChanged += OnMediaPropertiesChanged;
				session.PlaybackInfoChanged += OnPlaybackInfoChanged;
				session.TimelinePropertiesChanged += OnTimelineChanged;
			}
		}
		catch
		{
			foreach (var session in added) DetachSessionEvents(session);
			if (replacing)
			{
				TryUnsubscribe(() => manager.CurrentSessionChanged -= OnSessionsChanged);
				TryUnsubscribe(() => manager.SessionsChanged -= OnSessionsChanged);
			}
			throw;
		}
		if (replacing)
		{
			DetachManager();
			_sessionManager = manager;
		}
		foreach (var previous in _attachedSessions)
		{
			if (!sessions.Exists(item => ReferenceEquals(item, previous))) DetachSessionEvents(previous);
		}
		_attachedSessions.Clear();
		_attachedSessions.AddRange(sessions);
		RefreshSessions();
	}

	private void DetachManager()
	{
		if (_sessionManager is not { } manager) return;
		_sessionManager = null;
		TryUnsubscribe(() => manager.CurrentSessionChanged -= OnSessionsChanged);
		TryUnsubscribe(() => manager.SessionsChanged -= OnSessionsChanged);
	}

	private void OnSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, object args)
	{
		lock (_attachedSessions)
		{
			if (_disposed || !ReferenceEquals(sender, _sessionManager)) return;
			try { AdoptManager(sender); }
			catch (Exception exception) { AppLogger.Log("Media reattach: " + exception.Message); }
		}
	}

	private void DetachSessionEvents(GlobalSystemMediaTransportControlsSession session)
	{
		TryUnsubscribe(() => session.MediaPropertiesChanged -= OnMediaPropertiesChanged);
		TryUnsubscribe(() => session.PlaybackInfoChanged -= OnPlaybackInfoChanged);
		TryUnsubscribe(() => session.TimelinePropertiesChanged -= OnTimelineChanged);
	}

	private static void TryUnsubscribe(Action unsubscribe)
	{
		// A player can disconnect while its WinRT event tokens are being removed.
		try { unsubscribe(); }
		catch (Exception error) { AppLogger.Log("Media unsubscribe failed: " + error.Message); }
	}

	private void SetCurrentSource(GlobalSystemMediaTransportControlsSession? session, bool useNetease)
	{
		bool fallback = useNetease && session is null;
		if (fallback)
		{
			lock (_snapshotLock)
			{
				if (_disposed) return;
				if (!_neteaseFallbackSelected)
				{
					_propertyEventAt = 0;
					_ = _refreshStop?.CancelAsync();
					CancelArtworkLoad();
				}
				_neteaseFallbackSelected = true;
				_currentSession = null;
			}
			PublishNeteaseSnapshot(_clock.GetUtcNow());
			return;
		}
		bool schedule = false;
		lock (_snapshotLock)
		{
			if (_disposed) return;
			// Repeated playback events can reselect this wrapper before its first title
			// arrives. Only an actual source or metadata change should interrupt that read.
			if (!_neteaseFallbackSelected && ReferenceEquals(session, _currentSession) &&
				!ReferenceEquals(session, _snapshotSession) && _refreshScheduled != 0) return;
			if (_neteaseFallbackSelected || session is null ||
				!ReferenceEquals(session, _currentSession) || !ReferenceEquals(session, _snapshotSession))
			{
				if (_neteaseFallbackSelected || !ReferenceEquals(session, _currentSession)) CancelArtworkLoad();
				_neteaseArtworkLoadedUrl = "";
				_neteaseFallbackSelected = false;
				_currentSession = session;
				schedule = true;
			}
		}
		if (schedule)
		{
			ScheduleRefresh(invalidateCurrent: true);
			return;
		}
		RefreshSnapshot();
	}

	private void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession session, object args)
	{
		if (IsCurrentSession(session))
		{
			NormalizeStaleTitleReads();
			ScheduleRefresh(refreshArtwork: true, invalidateCurrent: true, propertyEventAt: _traceEnabled ? Stopwatch.GetTimestamp() : 0);
		}
	}

	private void OnPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession session, object args)
	{
		lock (_attachedSessions)
		{
			if (_attachedSessions.Exists(item => ReferenceEquals(item, session))) RefreshSessions();
		}
	}

	private void OnTimelineChanged(GlobalSystemMediaTransportControlsSession session, object args)
	{
		if (IsCurrentSession(session))
		{
			RefreshSnapshot();
		}
	}

	private bool IsCurrentSession(GlobalSystemMediaTransportControlsSession session) =>
		ReferenceEquals(session, _currentSession);

	public void Dispose()
	{
		lock (_snapshotLock)
		{
			if (_disposed) return;
			_disposed = true;
			_ = _refreshStop?.CancelAsync();
			CancelArtworkLoad();
			_currentSession = null;
			_snapshotSession = null;
			Interlocked.Increment(ref _trackBoundaryResyncVersion);
			foreach (var timer in _trackRetries) timer?.Dispose();
			_errorRetry?.Dispose();
			_currentSessionPollTimer?.Dispose();
			_currentSessionPollTimer = null;
		}
		_monitorStop.Cancel();
		_netease.Changed -= OnNeteaseChanged;
		_netease.Dispose();
		lock (_attachedSessions)
		{
			DetachManager();
			foreach (GlobalSystemMediaTransportControlsSession session in _attachedSessions)
			{
				DetachSessionEvents(session);
			}
			_attachedSessions.Clear();
		}
		if (_monitorTask is { IsCompleted: false } monitor)
			_ = monitor.ContinueWith(_ => _monitorStop.Dispose(), TaskScheduler.Default);
		else
			_monitorStop.Dispose();
		lock (_artworkLock)
		{
			_artwork?.Dispose();
			_artwork = null;
			_artworkBytes = null;
		}
	}
}
