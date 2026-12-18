using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NAudio.CoreAudioApi.Interfaces;
using Glimbar.Core.Media.Lyrics;

namespace Glimbar.Platform.Windows;

public sealed partial class AudioSessionMonitor : IMMNotificationClient, IDisposable
{
	// Publish the switch state and the corresponding privacy list as a single reference.
	public sealed record AudioSnapshot
	{
		public MicSnapshot Snapshot { get; set; }
		public IReadOnlyList<string> Users { get; set; }

		public AudioSnapshot(MicSnapshot snapshot, IReadOnlyList<string> users) =>
			(Snapshot, Users) = (snapshot, users);

		public void Deconstruct(out MicSnapshot snapshot, out IReadOnlyList<string> users) =>
			(snapshot, users) = (Snapshot, Users);
	}

	private readonly object _gate = new();
	private readonly Action<string, Action> _dispatch;
	private volatile bool _disposed;
	private volatile AudioSnapshot _snapshot = new(MicSnapshot.Unavailable, Array.Empty<string>());
	private volatile IReadOnlyCollection<string> _ignoredApps = Array.Empty<string>();
	private int _rebindQueued;
	private int _refreshQueued;
	private int _refreshRequested;
	private int _sessionRescanRequested;
	private int _peakReadQueued;
	private float _lastPeakValue;

	public AudioSessionMonitor() : this(static (description, work) => SoundDispatcher.Instance.Enqueue(description, work)) { }

	internal AudioSessionMonitor(Action<string, Action> dispatch) => _dispatch = dispatch;

	public event Action? SnapshotChanged;
	public event Action? RefreshRequested;
	public event Action? DevicesChanged;
	public event Action<MicMuteMemory>? MuteMemoryChanged;

	public MicSnapshot MicSnapshot => _snapshot.Snapshot;

	// Keep the existing controller entry points together while the sound thread owns the devices.
	public IReadOnlyList<string> GetMicrophoneAppIds() => _snapshot.Users;
	public bool IsMuted() => MicSnapshot.Muted;
	public void Start(MicMuteMemory memory) => StartMonitoring(memory);
	public void RequestDeviceRebind() => QueueDeviceRebind();
	public void DispatchPendingRefresh() => QueuePendingRefresh();
	public void RequestMuteToggle(string source) => QueueMuteToggle(source);
	public float GetLatestPeakLevel() => RequestPeakLevel();
	public void SetIgnoredApps(IReadOnlyCollection<string> ignoredApps) => UpdateIgnoredApps(ignoredApps);

	private void QueueDeviceRebind()
	{
		if (_disposed || Interlocked.Exchange(ref _rebindQueued, 1) != 0)
			return;

		_dispatch("a new default microphone", () =>
		{
			Volatile.Write(ref _rebindQueued, 0);
			if (!_disposed)
				BindCaptureDevices();
		});
	}

	private void RequestRefresh()
	{
		if (_disposed)
			return;

		Interlocked.Exchange(ref _refreshRequested, 1);
		RefreshRequested?.Invoke();
	}

	private void UpdateIgnoredApps(IReadOnlyCollection<string> ignoredApps)
	{
		if (_ignoredApps.SequenceEqual(ignoredApps, StringComparer.OrdinalIgnoreCase))
			return;

		_ignoredApps = ignoredApps;
		Interlocked.Exchange(ref _refreshRequested, 1);
		QueuePendingRefresh();
	}

	private void QueuePendingRefresh()
	{
		if (_disposed || Volatile.Read(ref _refreshRequested) == 0 || Interlocked.Exchange(ref _refreshQueued, 1) != 0)
			return;

		_dispatch("the microphones' state", ProcessPendingRefresh);
	}

	private void ProcessPendingRefresh()
	{
		// A callback during the scan must be able to queue the next refresh.
		Volatile.Write(ref _refreshQueued, 0);
		if (_disposed || Interlocked.Exchange(ref _refreshRequested, 0) == 0)
			return;

		if (Interlocked.Exchange(ref _sessionRescanRequested, 0) == 1)
			RescanSessions();
		PollSessions();
	}

	private float RequestPeakLevel()
	{
		if (!_disposed && Interlocked.Exchange(ref _peakReadQueued, 1) == 0)
		{
			_dispatch("the microphone's level", () =>
			{
				Volatile.Write(ref _lastPeakValue, ReadPeakLevel());
				Volatile.Write(ref _peakReadQueued, 0);
			});
		}
		return Volatile.Read(ref _lastPeakValue);
	}

	private void PublishSnapshot(MicSnapshot snapshot, IReadOnlyList<string>? users = null)
	{
		var previous = _snapshot;
		if (users is null || users.SequenceEqual(previous.Users, StringComparer.OrdinalIgnoreCase))
		{
			if (snapshot == previous.Snapshot)
				return;
			users = previous.Users;
		}

		_snapshot = new AudioSnapshot(snapshot, users);
		SnapshotChanged?.Invoke();
	}

	public void Dispose()
	{
		if (_disposed)
			return;

		_disposed = true;
		_dispatch("the microphones' end", StopMonitoring);
	}
}
