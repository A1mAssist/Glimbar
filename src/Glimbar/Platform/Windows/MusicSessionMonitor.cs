using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Windowing;
using NAudio.CoreAudioApi;
using Glimbar.Core.Media.Lyrics;
using SkiaSharp;
using Glimbar.Platform.Graphics;
using Glimbar.Services.Integrations;
using Glimbar.Platform.Interop;

namespace Glimbar.Platform.Windows;

internal sealed class MusicSessionMonitor : IDisposable
{
	public sealed record MusicSourceSnapshot
	{
		public List<(AudioSessionControl Session, int Pid)> Sessions { get; set; }

		public List<MMDevice> Devices { get; set; }

		public SKImage? Icon { get; set; }

		public static readonly MusicSourceSnapshot Empty = new MusicSourceSnapshot(new List<(AudioSessionControl, int)>(), new List<MMDevice>(), null);

		public MusicSourceSnapshot(List<(AudioSessionControl Session, int Pid)> sessions, List<MMDevice> devices, SKImage? icon)
		{
			this.Sessions = sessions;
			this.Devices = devices;
			this.Icon = icon;
		}

		public void Deconstruct(out List<(AudioSessionControl Session, int Pid)> Sessions, out List<MMDevice> Devices, out SKImage? Icon)
		{
			Sessions = this.Sessions;
			Devices = this.Devices;
			Icon = this.Icon;
		}
	}

	private const double ScanIntervalSeconds = 5.0;

	private const double PeakReadIntervalSeconds = 1.0 / 30.0;

	private readonly object _gate = new object();
	private readonly Func<string, MusicSourceSnapshot> _scanSessions;

	private MusicSourceSnapshot _snapshot = MusicSourceSnapshot.Empty;

	private IReadOnlyList<int> _activeProcessIds = Array.Empty<int>();

	private readonly Dictionary<string, SKImage?> _sourceIcons = new(StringComparer.OrdinalIgnoreCase);

	private bool _scanning;

	private string? _pendingSource;

	private volatile bool _disposed;

	private volatile string _sourceId = "";

	private double _lastScan = double.NegativeInfinity;

	private double _lastPeakRead = double.NegativeInfinity;

	public bool Available { get; private set; }

	// Loudest sample the matched sessions produced, 0..1. Feeds the compact visualizer.
	public float Peak { get; private set; }

	private const int IconTimeoutMs = 3000;

	public SKImage? SourceIcon { get; private set; }

	public IReadOnlyList<int> ActiveProcessIds
	{
		get
		{
			lock (_gate)
				return _activeProcessIds;
		}
	}

	public MusicSessionMonitor() => _scanSessions = ScanSessions;

	internal MusicSessionMonitor(Func<string, MusicSourceSnapshot> scanSessions) => _scanSessions = scanSessions;

	public void UpdateSource(string sourceId, bool mediaPanelVisible, double nowSeconds, bool wantPeak = false)
	{
		if (_disposed) return;
		bool sourceChanged = !string.Equals(sourceId, _sourceId, StringComparison.OrdinalIgnoreCase);
		// wantPeak also means the compact visualizer is visible without live bands, which must recover after a player restart even when the card is closed.
		if (sourceChanged || ((mediaPanelVisible || wantPeak) && nowSeconds - _lastScan >= ScanIntervalSeconds))
		{
			MusicSourceSnapshot? previous = null;
			lock (_gate)
			{
				if (_disposed) return;
				_sourceId = sourceId;
				_lastScan = nowSeconds;
				if (sourceChanged) previous = ReplaceSnapshot(MusicSourceSnapshot.Empty);
				_pendingSource = sourceId.Length == 0 ? null : sourceId;
				if (!_scanning && _pendingSource != null)
				{
					_scanning = true;
					_ = Task.Run(ScanPendingSources);
				}
			}
			if (previous != null) ReleaseSnapshot(previous);
		}
		if (wantPeak && nowSeconds - _lastPeakRead >= PeakReadIntervalSeconds)
		{
			ReadSessionPeak();
			_lastPeakRead = nowSeconds;
		}
	}

	public void ActivateSourceApp()
	{
		IReadOnlyList<int> processIds = ActiveProcessIds;
		foreach (int processId in processIds)
		{
			if (AgentWindowActivator.TryActivateAppWindow(processId))
			{
				return;
			}
		}
		if (!_sourceId.Contains('!'))
		{
			return;
		}
		try
		{
			ShellApplicationLauncher.LaunchWithExplorerFallback(new ProcessStartInfo
			{
				FileName = "shell:AppsFolder\\" + _sourceId,
				UseShellExecute = true
			});
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Music app: " + exception.Message);
		}
	}

	private void ScanPendingSources()
	{
		while (true)
		{
			string sourceId;
			lock (_gate)
			{
				// Check for a newer request and relinquish the worker under the same lock.
				if (_pendingSource == null)
				{
					_scanning = false;
					return;
				}
				sourceId = _pendingSource;
				_pendingSource = null;
			}
			try
			{
				MusicSourceSnapshot candidate = _scanSessions(sourceId);
				lock (_gate)
				{
					if (!_disposed && string.Equals(sourceId, _sourceId, StringComparison.OrdinalIgnoreCase))
						candidate = ReplaceSnapshot(candidate);
				}
				ReleaseSnapshot(candidate);
			}
			catch (Exception error)
			{
				PlatformLog.Log("Music session scan: " + error.Message);
			}
		}
	}

	private MusicSourceSnapshot ReplaceSnapshot(MusicSourceSnapshot replacement)
	{
		MusicSourceSnapshot previous = _snapshot;
		_snapshot = replacement;
		Available = replacement.Sessions.Count > 0;
		SourceIcon = replacement.Icon;
		_activeProcessIds = replacement.Sessions.Count == 0
			? Array.Empty<int>()
			: replacement.Sessions.Select(session => session.Pid).Where(pid => pid > 0).Distinct().ToArray();
		ReadSessionPeak();
		return previous;
	}

	private MusicSourceSnapshot ScanSessions(string sourceId)
	{
		List<(AudioSessionControl Session, int Pid)> matchedSessions = new List<(AudioSessionControl, int)>();
		List<MMDevice> devices = new List<MMDevice>();
		Dictionary<int, (string Name, string Path)> processes = new Dictionary<int, (string, string)>();
		try
		{
			using MMDeviceEnumerator deviceEnumerator = new MMDeviceEnumerator();
			foreach (MMDevice device in deviceEnumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
			{
				devices.Add(device);
				AudioSessionManager audioSessionManager = device.AudioSessionManager;
				audioSessionManager.RefreshSessions();
				SessionCollection sessions = audioSessionManager.Sessions;
				for (int index = 0; index < sessions.Count; index++)
				{
					AudioSessionControl audioSessionControl = sessions[index];
					if (TryMatchSession(sourceId, audioSessionControl, processes, out var processId))
					{
						matchedSessions.Add((audioSessionControl, processId));
					}
					else
					{
						AudioSessionDisposer.DisposeSession(audioSessionControl, "Music app release");
					}
				}
			}
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Music app sessions: " + exception.Message);
		}
		string processPath = ((matchedSessions.Count > 0 && processes.TryGetValue(matchedSessions[0].Pid, out var processInfo)) ? processInfo.Path : "");
		SKImage? icon = ResolveSourceIcon(sourceId, processPath);
		return new MusicSourceSnapshot(matchedSessions, devices, icon);
	}

	private static bool TryMatchSession(string sourceId, AudioSessionControl session, Dictionary<int, (string Name, string Path)> processes, out int processId)
	{
		processId = 0;
		try
		{
			if (session.IsSystemSoundsSession)
			{
				return false;
			}
			processId = (int)session.GetProcessID;
			if (processId <= 0)
			{
				return false;
			}
			if (!processes.TryGetValue(processId, out var processInfo))
			{
				string processPath = GameProcessDetector.QueryProcessImagePath(processId);
				processInfo = (Path.GetFileNameWithoutExtension(processPath), processPath);
				processes[processId] = processInfo;
			}
			return BrowserCatalog.IsBrowserSession(sourceId, processInfo.Name, session.GetSessionIdentifier ?? "");
		}
		catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException || exception is COMException)
		{
			return false;
		}
	}

	private SKImage? ResolveSourceIcon(string sourceId, string processPath)
	{
		string launchPath = AppLaunchPath.Resolve(sourceId, processPath);
		if (!InstalledAppCatalog.IsAppsFolderPath(launchPath))
		{
			if (launchPath.Length <= 0)
			{
				return null;
			}
			return GetCachedIcon(launchPath);
		}
		lock (_gate)
		{
			if (_sourceIcons.TryGetValue(launchPath, out SKImage? cachedIcon) && cachedIcon != null)
			{
				return cachedIcon;
			}
		}
		SKImage? resolvedIcon = null;
		Thread thread = new Thread(() =>
		{
			try
			{
				string resolvedPath = AppLaunchPath.Resolve(sourceId, processPath, ShellIconExtractor.CanCreateImageFactory);
				if (resolvedPath.Length > 0)
				{
					resolvedIcon = GetCachedIcon(resolvedPath);
				}
			}
			catch (Exception exception)
			{
				PlatformLog.Log("Music app icon: " + exception.Message);
			}
		});
		thread.IsBackground = true;
		thread.Name = "Music app icon";
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		if (!thread.Join(IconTimeoutMs))
		{
			return null;
		}
		return resolvedIcon;
	}

	public void SaveTestSourceIconIfRequested()
	{
		string? testSourceId = Environment.GetEnvironmentVariable("GLIMBAR_TEST_SOURCE_ICON");
		if (string.IsNullOrWhiteSpace(testSourceId))
		{
			return;
		}
		Task.Run(() =>
		{
			SKImage? sourceIcon = ResolveSourceIcon(testSourceId, "");
			string outputPath = Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "source-icon-test.png");
			if (sourceIcon != null)
			{
				using SKData png = sourceIcon.Encode(SKEncodedImageFormat.Png, 100);
				File.WriteAllBytes(outputPath, png.ToArray());
			}
			string result = sourceIcon is null ? "none" : $"{sourceIcon.Width}x{sourceIcon.Height}, saved {outputPath}";
			PlatformLog.Log($"Test: source badge for {testSourceId}: {result}");
		});
	}

	private SKImage? GetCachedIcon(string launchPath)
	{
		if (launchPath.Length == 0)
		{
			return null;
		}
		lock (_gate)
		{
			if (_sourceIcons.TryGetValue(launchPath, out SKImage? cachedIcon))
			{
				return cachedIcon;
			}
		}
		SKImage? loadedIcon = PinnedAppLauncher.LoadAppIcon(launchPath);
		lock (_gate)
		{
			if (_disposed)
			{
				loadedIcon?.Dispose();
				return null;
			}
			if (_sourceIcons.TryGetValue(launchPath, out SKImage? existingIcon))
			{
				loadedIcon?.Dispose();
				return existingIcon;
			}
			_sourceIcons[launchPath] = loadedIcon;
			return loadedIcon;
		}
	}

	private void ReadSessionPeak()
	{
		float loudestSample = 0f;
		lock (_gate)
		{
			foreach (var (session, _) in _snapshot.Sessions)
			{
				try
				{
					loudestSample = MathF.Max(loudestSample, session.AudioMeterInformation.MasterPeakValue);
				}
				catch (Exception exception) when (exception is COMException or InvalidOperationException)
				{
					// A session can expire between the volume and mute reads.
					continue;
				}
			}
			Peak = Math.Clamp(loudestSample, 0f, 1f);
		}
	}

	private static void ReleaseSnapshot(MusicSourceSnapshot snapshot)
	{
		foreach (var (session, _) in snapshot.Sessions)
			AudioSessionDisposer.DisposeSession(session, "Music app release");
		foreach (var device in snapshot.Devices)
		{
			try
			{
				device.Dispose();
			}
			catch (Exception exception)
			{
				PlatformLog.Log("Music app release: " + exception.Message);
			}
		}
	}

	public void Dispose()
	{
		MusicSourceSnapshot previous;
		lock (_gate)
		{
			if (_disposed) return;
			_disposed = true;
			_pendingSource = null;
			previous = ReplaceSnapshot(MusicSourceSnapshot.Empty);
			foreach (SKImage? value in _sourceIcons.Values)
			{
				value?.Dispose();
			}
			_sourceIcons.Clear();
		}
		ReleaseSnapshot(previous);
	}
}
