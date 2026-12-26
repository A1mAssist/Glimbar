using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Windows;
using Glimbar.Windowing;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace Glimbar.Services.Integrations;

internal sealed record AppVolume(int Id, string Identity, string Name, VolumeSnapshot Volume)
{
	internal static VolumeSnapshot Step(VolumeSnapshot current, int steps) =>
		new(QuickPartLayout.ApplyVolumeSteps(current.Level, steps), current.Muted && steps <= 0);

	// IDs are unique for each lifetime, and Publish keeps the snapshots ordered by ID.
	internal static bool SameBadges(IReadOnlyList<AppVolume> previous, IReadOnlyList<AppVolume> next)
	{
		if (previous.Count != next.Count) return false;
		for (int i = 0; i < next.Count; i++)
			if (previous[i].Id != next[i].Id || previous[i].Volume.Muted != next[i].Volume.Muted) return false;
		return true;
	}
}

// Only immutable app snapshots cross the sound thread boundary. A hit carries a live group ID, never a row number.
internal sealed class AppVolumeMixer(Action<IReadOnlyList<AppVolume>> changed) : IAudioSessionEventsHandler, IDisposable
{
	private readonly List<MMDevice> _devices = [];
	private readonly List<(AudioSessionControl Control, string Identity)> _sessions = [];
	private AppVolume[] _apps = [];
	private int _nextId;
	private int _refreshQueued;
	private int _rescan;
	private volatile bool _enabled;
	private readonly Lock _dragLock = new();
	private SliderChange? _pendingDrag;

	private sealed class SliderChange(int id, float level)
	{
		internal int Id => id;
		internal float Level = level;
	}

	internal void SetEnabled(bool enabled)
	{
		if (_enabled == enabled) return;
		_enabled = enabled;
		if (enabled) Rebind();
		else SoundDispatcher.Instance.Enqueue("stop app mixer", () =>
		{
			ReleaseDevices();
			_apps = [];
		});
	}

	internal void Rebind()
	{
		if (!_enabled) return;
		SoundDispatcher.Instance.Enqueue("bind app mixer", () =>
		{
			if (!_enabled) return;
			ReleaseDevices();
			try
			{
				using var enumerator = new MMDeviceEnumerator();
				foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
				{
					try
					{
						device.AudioSessionManager.OnSessionCreated += OnSessionCreated;
						_devices.Add(device);
					}
					catch (Exception error)
					{
						Log(error);
						ReleaseDevice(device);
					}
				}
				Scan();
			}
			finally { Publish(); }
		});
	}

	private void Scan()
	{
		ReleaseSessions();
		foreach (var device in _devices)
		{
			try
			{
				var manager = device.AudioSessionManager;
				manager.RefreshSessions();
				var sessions = manager.Sessions;
				for (int i = 0; i < sessions.Count; i++)
				{
					AudioSessionControl? session = null;
					try
					{
						session = sessions[i];
						if (session.IsSystemSoundsSession || session.SimpleAudioVolume is null ||
							session.State == AudioSessionState.AudioSessionStateExpired ||
							ReadIdentity(session.GetProcessID) is not { } identity) continue;
						session.RegisterEventClient(this);
						_sessions.Add((session, identity));
						session = null;
					}
					catch (Exception error) { Log(error); }
					finally { if (session != null) ReleaseSession(session); }
				}
			}
			catch (Exception error) { Log(error); }
		}
	}

	private static string? ReadIdentity(uint pid)
	{
		if (pid == 0 || pid == Environment.ProcessId) return null;
		nint handle = Win32NativeApi.OpenProcess(0x1000, false, pid);
		if (handle == 0) return null;
		try
		{
			char[] buffer = new char[1024];
			uint length = (uint)buffer.Length;
			if (GetApplicationUserModelId(handle, ref length, buffer) == 0 && length > 1)
				return new string(buffer, 0, (int)length - 1);
			length = (uint)buffer.Length;
			if (!Win32NativeApi.QueryFullProcessImageName(handle, 0, buffer, ref length) || length == 0) return null;
			string path = new(buffer, 0, (int)length);
			return TrayAppResolver.IsApplicationFrameHost(path) ? null : path;
		}
		finally { Win32NativeApi.CloseHandle(handle); }
	}

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern int GetApplicationUserModelId(nint process, ref uint length, [Out] char[] appId);

	private void Publish()
	{
		var levels = new Dictionary<string, VolumeSnapshot>(StringComparer.OrdinalIgnoreCase);
		for (int i = _sessions.Count - 1; i >= 0; i--)
		{
			var (session, identity) = _sessions[i];
			try
			{
				var state = session.State;
				if (state == AudioSessionState.AudioSessionStateInactive) continue;
				if (state == AudioSessionState.AudioSessionStateActive)
				{
					var volume = session.SimpleAudioVolume;
					levels[identity] = levels.TryGetValue(identity, out var other)
						? new(Math.Max(other.Level, volume.Volume), other.Muted && volume.Mute)
						: new(volume.Volume, volume.Mute);
					continue;
				}
			}
			catch (Exception error) { Log(error); }
			_sessions.RemoveAt(i);
			ReleaseSession(session);
		}

		var apps = new AppVolume[levels.Count];
		int next = 0;
		foreach (var (identity, volume) in levels)
		{
			var previous = _apps.FirstOrDefault(app => app.Identity.Equals(identity, StringComparison.OrdinalIgnoreCase));
			if (previous != null)
				apps[next++] = previous.Volume == volume ? previous : previous with { Volume = volume };
			else
			{
				int separator = identity.IndexOf('!');
				string name = PackageDisplayNameResolver.GetDisplayName(separator > 0 && !System.IO.Path.IsPathFullyQualified(identity)
					? identity[..separator] : identity);
				apps[next++] = new AppVolume(++_nextId, identity, name, volume);
			}
		}
		Array.Sort(apps, static (left, right) => left.Id.CompareTo(right.Id));
		if (_apps.AsSpan().SequenceEqual(apps)) return;
		_apps = apps;
		changed(apps);
	}

	internal void Step(int id, int steps, Action<AppVolume> feedback) => Change(id, (volume, app) =>
	{
		// Share the level, but preserve each session's mute on a downward step.
		var current = new VolumeSnapshot(app.Volume.Level, volume.Mute);
		var next = AppVolume.Step(current, steps);
		volume.Volume = next.Level;
		if (current.Muted != next.Muted) volume.Mute = next.Muted;
	}, feedback);

	internal void SetLevel(int id, float level)
	{
		var drag = new SliderChange(id, Math.Clamp(level, 0f, 1f));
		Change(id, (volume, _) =>
		{
			volume.Volume = drag.Level;
			if (volume.Mute) volume.Mute = false;
		}, null, drag);
	}

	internal void ToggleMute(int id, Action<AppVolume>? feedback) =>
		Change(id, (volume, app) => volume.Mute = !app.Volume.Muted, feedback);

	private void Change(int id, Action<SimpleAudioVolume, AppVolume> apply, Action<AppVolume>? feedback, SliderChange? drag = null)
	{
		if (!_enabled) return;
		// Coalesce only consecutive samples for the same slider, never across a mute or wheel event.
		lock (_dragLock)
		{
			if (drag != null && _pendingDrag?.Id == id)
			{
				_pendingDrag.Level = drag.Level;
				return;
			}
			_pendingDrag = drag;
		}
		SoundDispatcher.Instance.Enqueue("app volume", () =>
		{
			if (drag != null)
			{
				lock (_dragLock)
					if (_pendingDrag == drag) _pendingDrag = null;
			}
			if (!_enabled || _apps.FirstOrDefault(app => app.Id == id) is not { } target) return;
			bool applied = false;
			foreach (var (session, identity) in _sessions)
			{
				if (!identity.Equals(target.Identity, StringComparison.OrdinalIgnoreCase)) continue;
				try
				{
					if (session.State != AudioSessionState.AudioSessionStateActive) continue;
					apply(session.SimpleAudioVolume, target);
					applied = true;
				}
				catch (Exception error) { Log(error); }
			}
			Publish();
			if (applied && feedback != null && _apps.FirstOrDefault(app => app.Id == id) is { } result) feedback(result);
		});
	}

	private void Refresh(bool rescan = false)
	{
		if (!_enabled) return;
		if (rescan) Interlocked.Exchange(ref _rescan, 1);
		if (Interlocked.Exchange(ref _refreshQueued, 1) != 0) return;
		SoundDispatcher.Instance.Enqueue("refresh app mixer", () =>
		{
			Volatile.Write(ref _refreshQueued, 0);
			if (!_enabled) return;
			if (Interlocked.Exchange(ref _rescan, 0) != 0) Scan();
			Publish();
		});
	}

	private void OnSessionCreated(object? sender, IAudioSessionControl session) => Refresh(rescan: true);
	public void OnSessionDisconnected(AudioSessionDisconnectReason reason) => Refresh(rescan: true);
	public void OnStateChanged(AudioSessionState state) => Refresh();
	public void OnVolumeChanged(float volume, bool muted) => Refresh();
	public void OnDisplayNameChanged(string displayName) { }
	public void OnIconPathChanged(string iconPath) { }
	public void OnChannelVolumeChanged(uint channelCount, nint volumes, uint changedChannel) { }
	public void OnGroupingParamChanged(ref Guid groupingId) { }

	private static void Log(Exception error) => AppLogger.Log($"App mixer: 0x{error.HResult:X8} {error.Message}");

	private static void ReleaseSession(AudioSessionControl session)
	{
		session.SimpleAudioVolume?.Dispose();
		AudioSessionDisposer.DisposeSession(session, "App mixer session release");
	}

	private void ReleaseSessions()
	{
		foreach (var (session, _) in _sessions) ReleaseSession(session);
		_sessions.Clear();
	}

	private static void ReleaseDevice(MMDevice device)
	{
		try { device.Dispose(); }
		catch (Exception error) { Log(error); }
	}

	private void ReleaseDevices()
	{
		ReleaseSessions();
		foreach (var device in _devices)
		{
			device.AudioSessionManager.OnSessionCreated -= OnSessionCreated;
			ReleaseDevice(device);
		}
		_devices.Clear();
	}

	public void Dispose() => SetEnabled(false);
}
