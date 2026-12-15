using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using Glimbar.App;
using Glimbar.Services.Integrations;

namespace Glimbar.Platform.Windows;

public sealed partial class AudioSessionMonitor
{
	private readonly List<AudioSessionEventsSink> _sessionSinks = [];

	private void OnSessionCreated(object? sender, IAudioSessionControl session)
	{
		// Re-enumerate on the sound thread instead of retaining the callback's COM reference.
		Interlocked.Exchange(ref _sessionRescanRequested, 1);
		RequestRefresh();
	}

	private void RescanSessions()
	{
		lock (_gate)
		{
			try
			{
				RebuildSessionSubscriptions();
			}
			catch (Exception exception)
			{
				AppLogger.Log($"Mic session rescan failed: {exception.Message}");
			}
		}
	}

	private void RebuildSessionSubscriptions()
	{
		ReleaseSessionSubscriptions();
		foreach (var (_, manager) in _watchedDevices)
		{
			try
			{
				manager.RefreshSessions();
				var sessions = manager.Sessions;
				for (int index = 0; index < sessions.Count; index++)
				{
					try
					{
						_sessionSinks.Add(new AudioSessionEventsSink(sessions[index], RequestRefresh));
					}
					catch (Exception exception)
					{
						AppLogger.Log($"Mic session hook failed: {exception.Message}");
					}
				}
			}
			catch (Exception exception)
			{
				LogDeviceErrorOnce(exception);
			}
		}
	}

	private void ReleaseSessionSubscriptions()
	{
		foreach (var sink in _sessionSinks)
			sink.Dispose();
		_sessionSinks.Clear();
	}

	private void PollSessions()
	{
		var users = new MicrophoneSessionUsers();
		MicSnapshot snapshot;
		lock (_gate)
		{
			if (_disposed || _captureDevice is null)
				return;

			try
			{
				foreach (var (_, manager) in _watchedDevices)
					CollectActiveUsers(manager, users);

				var (inUse, byApp, app) = users.GetActivity(_ignoredApps);
				bool muted = ReadAndReconcileMute(_captureDevice);
				snapshot = new MicSnapshot(inUse, muted, true, app, byApp);
			}
			catch (Exception exception)
			{
				AppLogger.Log($"Microphone refresh failed: {exception.Message}");
				return;
			}
		}
		PublishSnapshot(snapshot, users.Ids);
	}

	private void CollectActiveUsers(AudioSessionManager manager, MicrophoneSessionUsers users)
	{
		try
		{
			manager.RefreshSessions();
			var sessions = manager.Sessions;
			for (int index = 0; index < sessions.Count; index++)
			{
				// Polling controls are short-lived and separate from the subscribed controls.
				using var session = sessions[index];
				if (session.State != AudioSessionState.AudioSessionStateActive || session.GetProcessID == (uint)Environment.ProcessId)
					continue;

				string processName = ReadProcessName(session);
				if (MicrophoneSessionUsers.IsBackgroundAudioProcess(processName))
					continue;

				string appId = PackageDisplayNameResolver.GetProcessAppId((int)session.GetProcessID, processName);
				users.Add(appId, processName);
			}
		}
		catch (Exception exception)
		{
			LogDeviceErrorOnce(exception);
		}
	}

	private static string ReadProcessName(AudioSessionControl session)
	{
		try
		{
			int processId = (int)session.GetProcessID;
			if (processId == 0)
				return "";

			using var process = Process.GetProcessById(processId);
			return process.ProcessName;
		}
		catch (Exception)
		{
			return "";
		}
	}

	private sealed class AudioSessionEventsSink : IAudioSessionEventsHandler, IDisposable
	{
		private readonly AudioSessionControl _session;
		private readonly Action _requestRefresh;

		public AudioSessionEventsSink(AudioSessionControl session, Action requestRefresh)
		{
			_session = session;
			_requestRefresh = requestRefresh;
			try
			{
				_session.RegisterEventClient(this);
			}
			catch
			{
				Dispose();
				throw;
			}
		}

		public void OnStateChanged(AudioSessionState state) => _requestRefresh();
		public void OnSessionDisconnected(AudioSessionDisconnectReason reason) => _requestRefresh();
		public void OnVolumeChanged(float volume, bool muted) { }
		public void OnDisplayNameChanged(string displayName) { }
		public void OnIconPathChanged(string iconPath) { }
		public void OnChannelVolumeChanged(uint channelCount, nint volumes, uint changedChannel) { }
		public void OnGroupingParamChanged(ref Guid groupingId) { }

		public void Dispose() => AudioSessionDisposer.DisposeSession(_session, "Mic session release");
	}
}
