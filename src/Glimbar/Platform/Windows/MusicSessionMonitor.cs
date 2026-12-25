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
	// Sessions and devices belong to this scan. The icon is borrowed from the monitor cache.
	public record MusicSourceSnapshot(List<(AudioSessionControl Session, int Pid)> Sessions, List<MMDevice> Devices, SKImage? Icon) : IDisposable
	{
		public static readonly MusicSourceSnapshot Empty = new([], [], null);
		internal IReadOnlyList<int> ProcessIds { get; } = Sessions.Count == 0
			? Array.Empty<int>()
			: Sessions.Select(session => session.Pid).Where(pid => pid > 0).Distinct().ToArray();
		internal virtual bool HasMeter => Sessions.Count > 0;

		internal virtual float ReadPeak()
		{
			float peak = 0f;
			foreach (var (session, _) in Sessions)
			{
				try { peak = MathF.Max(peak, session.AudioMeterInformation.MasterPeakValue); }
				catch (Exception exception) when (exception is COMException or InvalidOperationException)
				{
					// The player may exit while its peak is being sampled.
				}
			}
			return Math.Clamp(peak, 0f, 1f);
		}

		public virtual void Dispose()
		{
			foreach (var (session, _) in Sessions)
				AudioSessionDisposer.DisposeSession(session, "Music app release");
			foreach (var device in Devices)
			{
				try { device.Dispose(); }
				catch (Exception exception) { PlatformLog.Log("Music app release: " + exception.Message); }
			}
		}
	}

	private const double ScanIntervalSeconds = 5.0;

	private const double PeakReadIntervalSeconds = 1.0 / 30.0;

	private readonly object _gate = new object();
	private readonly Func<string, MusicSourceSnapshot> _scanSessions;

	private volatile MusicSourceSnapshot _snapshot = MusicSourceSnapshot.Empty;
	private MusicSourceSnapshot? _peakRead;
	private Action? _readSessionPeak;
	private volatile float _peak;

	private readonly Dictionary<string, SKImage?> _sourceIcons = new(StringComparer.OrdinalIgnoreCase);

	private bool _scanning;

	private string? _pendingSource;

	private volatile bool _disposed;

	private volatile string _sourceId = "";

	private double _lastScan = double.NegativeInfinity;

	private double _lastPeakRead = double.NegativeInfinity;

	public bool Available => _snapshot.HasMeter;

	// Loudest sample the matched sessions produced, 0..1. Feeds the compact visualizer.
	public float Peak => _peak;

	private const int IconTimeoutMs = 3000;

	public SKImage? SourceIcon => _snapshot.Icon;

	public IReadOnlyList<int> ActiveProcessIds => _snapshot.ProcessIds;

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
				if (sourceChanged)
				{
					previous = ReplaceSnapshot(MusicSourceSnapshot.Empty);
					_lastPeakRead = double.NegativeInfinity;
				}
				_pendingSource = sourceId.Length == 0 ? null : sourceId;
				if (!_scanning && _pendingSource != null)
				{
					_scanning = true;
					_ = Task.Run(ScanPendingSources);
				}
			}
			if (previous != null && !ReferenceEquals(previous, MusicSourceSnapshot.Empty))
				ThreadPool.QueueUserWorkItem(static snapshot => snapshot.Dispose(), previous, preferLocal: false);
		}
		if (wantPeak && Available && nowSeconds - _lastPeakRead >= PeakReadIntervalSeconds)
		{
			lock (_gate)
			{
				if (_disposed || _peakRead is not null || !Available) return;
				_peakRead = _snapshot;
				_lastPeakRead = nowSeconds;
			}
			SoundDispatcher.Instance.Enqueue("the music app's level", _readSessionPeak ??= ReadSessionPeak);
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
				candidate.Dispose();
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
		if (!replacement.HasMeter) _peak = 0f;
		_snapshot = replacement;
		// The sound thread releases a retired snapshot after its last COM read returns.
		return ReferenceEquals(previous, _peakRead) ? MusicSourceSnapshot.Empty : previous;
	}

	private MusicSourceSnapshot ScanSessions(string sourceId)
	{
		List<(AudioSessionControl Session, int Pid)> matchedSessions = new List<(AudioSessionControl, int)>();
		List<MMDevice> devices = new List<MMDevice>();
		Dictionary<int, (string Name, string Path)> processes = new Dictionary<int, (string, string)>();
		bool needsSessionId = BrowserCatalog.GetExtensionId(sourceId) is not null;
		try
		{
			using MMDeviceEnumerator deviceEnumerator = new MMDeviceEnumerator();
			foreach (MMDevice device in deviceEnumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
			{
				devices.Add(device);
				AudioSessionManager audioSessionManager = device.AudioSessionManager;
				audioSessionManager.RefreshSessions();
				SessionCollection sessions = audioSessionManager.Sessions;
				int count = sessions.Count;
				for (int index = 0; index < count; index++)
				{
					AudioSessionControl audioSessionControl = sessions[index];
					if (TryMatchSession(sourceId, needsSessionId, audioSessionControl, processes, out var processId))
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

	private static bool TryMatchSession(string sourceId, bool needsSessionId, AudioSessionControl session, Dictionary<int, (string Name, string Path)> processes, out int processId)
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
			return BrowserCatalog.IsBrowserSession(sourceId, processInfo.Name, needsSessionId ? session.GetSessionIdentifier ?? "" : "");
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
		var sample = _peakRead!;
		float peak = 0f;
		try
		{
			if (ReferenceEquals(sample, _snapshot)) peak = sample.ReadPeak();
		}
		finally
		{
			bool retired;
			lock (_gate)
			{
				retired = !ReferenceEquals(sample, _snapshot);
				if (!retired) _peak = peak;
				_peakRead = null;
			}
			if (retired) sample.Dispose();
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
		previous.Dispose();
	}
}
