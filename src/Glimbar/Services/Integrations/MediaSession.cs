using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Media.Lyrics;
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

	private PlayHistory _playHistory = PlayHistory.Empty;

	private int _artworkVersion;

	private SKImage? _artwork;

	private byte[]? _artworkBytes;

	private readonly object _snapshotLock = new object();

	private int _refreshScheduled;

	private volatile bool _refreshPending;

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

	private static readonly bool _traceEnabled = Environment.GetEnvironmentVariable("GLIMBAR_MEDIA_DEBUG") == "1";

	private static readonly string _demoTitleFilter = Environment.GetEnvironmentVariable("GLIMBAR_DEMO_MEDIA_TITLE") ?? "";

	private const int _artworkMaxSize = 512;

	public MediaSnapshot Snapshot { get; private set; } = MediaSnapshot.Empty;

	public event Action? SnapshotChanged;

	private static readonly TimeSpan _managerTimeout = TimeSpan.FromSeconds(10L);

	private const int _managerInitAttempts = 3;

	private string? _lastDiagnosticKey;

	private readonly object _diagnosticLock = new object();

	private readonly TimeProvider _clock;
	private readonly ITimer?[] _trackRetries = new ITimer?[TransitionTimings.RefreshDelays.Count];
	private ITimer? _errorRetry;
	private readonly CancellationTokenSource _monitorStop = new();
	private Task? _monitorTask;
	private long _selectionVersion;

	public MediaSession() : this(TimeProvider.System) { }

	internal MediaSession(TimeProvider clock) => _clock = clock;

	public async Task InitializeAsync()
	{
		if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
		{
			await ConnectAsync();
			return;
		}

		Task connection;
		lock (_attachedSessions)
		{
			if (_disposed || _monitorTask != null) return;
			connection = Task.Run(ConnectAsync);
			_monitorTask = MonitorWindows10Async(connection, _monitorStop.Token);
		}
		await connection.ConfigureAwait(false);
	}

	// Windows 10 can keep returning a paused session after playback moves to another
	// app. Keep the event subscriptions, but periodically check a fresh session list.
	private async Task MonitorWindows10Async(Task connection, CancellationToken stop)
	{
		await connection.ConfigureAwait(false);
		TimeSpan interval = TimeSpan.FromSeconds(3);
		TimeSpan retry = TimeSpan.FromSeconds(30);
		TimeSpan delay = _sessionManager == null ? retry : interval;
		while (!stop.IsCancellationRequested)
		{
			try
			{
				await Task.Delay(delay, _clock, stop).ConfigureAwait(false);
				if (_sessionManager == null)
				{
					await ConnectAsync().ConfigureAwait(false);
					delay = _sessionManager == null ? retry : interval;
					continue;
				}

				long version = Interlocked.Read(ref _selectionVersion);
				using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
				timeout.CancelAfter(_commandTimeout);
				var sample = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync()
					.AsTask(timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(false);
				if (stop.IsCancellationRequested) return;
				if (await NeedsRecoveryAsync(sample, timeout.Token).ConfigureAwait(false))
				{
					lock (_attachedSessions)
					{
						// Never overwrite a more recent event with an in-flight probe.
						if (!_disposed && version == _selectionVersion)
							AdoptManager(sample);
					}
				}
				delay = interval;
			}
			catch (OperationCanceledException) when (stop.IsCancellationRequested)
			{
				return;
			}
			catch (Exception exception)
			{
				if (_disposed) return;
				delay = retry;
				AppLogger.Log("Media session check failed: " + exception.Message);
			}
		}
	}

	private async Task<bool> NeedsRecoveryAsync(GlobalSystemMediaTransportControlsSessionManager sample, CancellationToken token)
	{
		var manager = _sessionManager;
		if (manager == null) return true;
		var fresh = new List<GlobalSystemMediaTransportControlsSession>(sample.GetSessions());
		IReadOnlyList<GlobalSystemMediaTransportControlsSession> previous;
		string? previousCurrentAppId;
		try
		{
			previous = manager.GetSessions();
			previousCurrentAppId = manager.GetCurrentSession()?.SourceAppUserModelId;
		}
		catch
		{
			// A manager that cannot even enumerate its sessions is itself stale.
			return true;
		}
		if (fresh.Count != previous.Count) return true;
		string? freshCurrentAppId;
		try
		{
			freshCurrentAppId = sample.GetCurrentSession()?.SourceAppUserModelId;
		}
		catch
		{
			return true;
		}
		if (!string.Equals(freshCurrentAppId, previousCurrentAppId, StringComparison.OrdinalIgnoreCase)) return true;

		// Enumeration order can change without any player changing state.
		var remaining = new List<SessionFacts>(previous.Count);
		foreach (var item in previous) remaining.Add(ReadSessionFacts(item));
		var snapshot = Snapshot;
		var matching = new List<GlobalSystemMediaTransportControlsSession>();
		for (int i = 0; i < fresh.Count; i++)
		{
			// Different WinRT wrappers are expected even for an unchanged track.
			var session = fresh[i];
			var facts = ReadSessionFacts(session);
			if (!remaining.Remove(facts)) return true;
			if (string.Equals(session.SourceAppUserModelId, snapshot.AppId, StringComparison.OrdinalIgnoreCase))
				matching.Add(session);
		}
		if (matching.Count == 0) return snapshot.HasSession;
		if (!snapshot.HasSession) return true;
		if (!snapshot.IsPlaying && matching.Exists(session => ReadSessionFacts(session).State == Glimbar.Core.Media.PlaybackState.Playing))
			return true;
		// With multiple sessions from the same app, stay stable if any fresh wrapper
		// still matches what is displayed; adopt only when none of them does.
		foreach (var session in matching)
		{
			if (!await SessionDriftsAsync(session, snapshot, token).ConfigureAwait(false))
				return false;
		}
		return true;
	}

	private static async Task<bool> SessionDriftsAsync(GlobalSystemMediaTransportControlsSession session, MediaSnapshot snapshot, CancellationToken token)
	{
		if ((ReadSessionFacts(session).State == Glimbar.Core.Media.PlaybackState.Playing) != snapshot.IsPlaying)
			return true;
		var properties = await session.TryGetMediaPropertiesAsync().AsTask(token).WaitAsync(token).ConfigureAwait(false);
		if (properties == null) return false;
		if (snapshot.Title != properties.Title || snapshot.Artist != properties.Artist || snapshot.Album != properties.AlbumTitle)
			return true;

		var timeline = session.GetTimelineProperties();
		return timeline != null && timeline.EndTime > timeline.StartTime &&
			(timeline.EndTime - timeline.StartTime != snapshot.Timeline.Duration ||
			(timeline.LastUpdatedTime > snapshot.Timeline.LastUpdated &&
			 (timeline.Position - timeline.StartTime - snapshot.Timeline.GetPosition(timeline.LastUpdatedTime)).Duration() > TimeSpan.FromSeconds(1)));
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
		RunSessionCommand((GlobalSystemMediaTransportControlsSession session) => session.TryTogglePlayPauseAsync());
	}

	public void SkipNext()
	{
		RunSessionCommand((GlobalSystemMediaTransportControlsSession session) => session.TrySkipNextAsync());
	}

	public void SkipPrevious()
	{
		RunSessionCommand((GlobalSystemMediaTransportControlsSession session) => session.TrySkipPreviousAsync());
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

	private void RunSessionCommand(Func<GlobalSystemMediaTransportControlsSession, IAsyncOperation<bool>> command, Action? refused = null)
	{
		GlobalSystemMediaTransportControlsSession? session = _currentSession;
		if (session is null)
		{
			return;
		}
		Task.Run(async () =>
		{
			try
			{
				if (!(await command(session).AsTask().WaitAsync(_commandTimeout)))
				{
					refused?.Invoke();
				}
			}
			catch (TimeoutException)
			{
				AppLogger.Log("Media command: the player did not answer in time");
			}
			catch (Exception exception)
			{
				AppLogger.Log("Media command failed: " + exception.Message);
			}
		});
	}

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

	private void SetCurrentSession(GlobalSystemMediaTransportControlsSession? session)
	{
		Interlocked.Increment(ref _selectionVersion);
		lock (_snapshotLock)
		{
			if (_disposed) return;
			if (session is null || !ReferenceEquals(session, _currentSession) || !ReferenceEquals(session, _snapshotSession))
			{
				_currentSession = session;
				ScheduleRefresh();
				return;
			}
		}
		RefreshSnapshot();
	}

	private void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession session, object args)
	{
		if (IsCurrentSession(session))
		{
			NormalizeStaleTitleReads();
			ScheduleRefresh();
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
			_currentSession = null;
			_snapshotSession = null;
			foreach (var timer in _trackRetries) timer?.Dispose();
			_errorRetry?.Dispose();
		}
		_monitorStop.Cancel();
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
