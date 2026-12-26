using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using Glimbar.Core.Activities;
using Glimbar.Platform.Interop;
using static Glimbar.Core.Agents.Activity.AppSessionLog;
using EncoderSample = Glimbar.Core.Agents.Activity.EncodeAppTracker.EncodeAppTrackerValue;

namespace Glimbar.Platform.Windows;

internal sealed class PrivacyConsentMonitor : IDisposable
{
	public sealed class PrivacyConsentStore
	{
		private readonly Dictionary<string, bool> _runningProcesses = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

		private HashSet<string>? _runningProcessNames;

		private HashSet<string>? _runningPackages;

		private int[]? _processIds;

		private bool _packageLookupUnavailable;

		private const uint QueryLimitedInformation = 4096u;

		private const int MaxPackageFamilyLength = 127;

		public bool GetCachedProcessRunningState(string sessionKey)
		{
			if (_runningProcesses.TryGetValue(sessionKey, out var cached))
			{
				return cached;
			}
			EnsureProcessNames();
			string? executableName = AppSessionLog.GetSessionId(sessionKey);
			bool running = executableName == null || (_runningProcessNames?.Contains(Path.GetFileNameWithoutExtension(executableName)) ?? false);
			_runningProcesses[sessionKey] = running;
			return running;
		}

		public bool? IsPackageRunning(string packageFamilyName)
		{
			EnsurePackageSnapshot();
			return _packageLookupUnavailable ? null : _runningPackages?.Contains(packageFamilyName);
		}

		private void EnsureProcessNames()
		{
			if (_runningProcessNames is not null)
				return;
			HashSet<string> processNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			List<int> processIds = new List<int>();
			Process[] processes = Process.GetProcesses();
			try
			{
				foreach (Process process in processes)
				{
					try
					{
						processNames.Add(process.ProcessName);
						processIds.Add(process.Id);
					}
					catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
					{
						continue;
					}
				}
			}
			finally
			{
				foreach (Process process in processes)
				{
					process.Dispose();
				}
			}
			_runningProcessNames = processNames;
			_processIds = processIds.ToArray();
		}

		private void EnsurePackageSnapshot()
		{
			if (_runningPackages is not null || _packageLookupUnavailable)
				return;
			EnsureProcessNames();
			HashSet<string> packageFamilies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			char[] familyBuffer = new char[MaxPackageFamilyLength + 1];
			foreach (int processId in _processIds!)
			{
				nint processHandle = OpenProcess(QueryLimitedInformation, false, (uint)processId);
				if (processHandle == 0)
					continue;
				try
				{
					uint familyLength = (uint)familyBuffer.Length;
					if (GetPackageFamilyName(processHandle, ref familyLength, familyBuffer) == 0 && familyLength > 1)
						packageFamilies.Add(new string(familyBuffer, 0, (int)(familyLength - 1)));
				}
				catch (Exception exception) when (exception is EntryPointNotFoundException or DllNotFoundException)
				{
					_packageLookupUnavailable = true;
				}
				finally
				{
					CloseHandle(processHandle);
				}
			}
			_runningPackages = packageFamilies;
		}

		[DllImport("kernel32.dll", EntryPoint = "OpenProcess", SetLastError = true)]
		private static extern nint OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);

		[DllImport("kernel32.dll", EntryPoint = "CloseHandle")]
		private static extern bool CloseHandle(nint handle);

		[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetPackageFamilyName")]
		private static extern int GetPackageFamilyName(nint packageIdentity, ref uint length, char[] packageFamilyName);
	}

	private const string ConsentStorePath = "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\CapabilityAccessManager\\ConsentStore";

	private static readonly string[] ScreenCapabilities = new string[2]
	{
		"graphicsCaptureProgrammatic",
		"graphicsCaptureWithoutBorder"
	};

	private const int ActivePollMs = 5000;

	private static readonly AppIdentity CurrentApp = new(Environment.ProcessPath ?? "", WindowsPackageIdentity.PackageFamilyName);

	private readonly List<RegistryWatch> _registryWatches = new List<RegistryWatch>();

	private readonly Timer _pollTimer;

	private bool _microphoneInUse;

	private volatile bool _disposed;

	public PrivacySnapshot Snapshot { get; private set; } = PrivacySnapshot.None;

	public event Action? PrivacyChanged;

	private readonly object _gate = new object();

	private IReadOnlyList<string> _microphoneApps = Array.Empty<string>();

	private IReadOnlyCollection<string> _ignoredApps = Array.Empty<string>();

	private long _generation;

	private volatile bool _enabled;
	private bool _watching;

	private bool _refreshWorkerActive;

	private bool _refreshPending;

	public IReadOnlyList<SensorUse> AllSensorUses { get; private set; } = Array.Empty<SensorUse>();

	public IReadOnlyList<SensorUse> FilteredSensorUses { get; private set; } = Array.Empty<SensorUse>();

	private readonly KnownAppRegistry _screenSessions = new KnownAppRegistry();

	private EncodeAppTracker _encoder = new();

	private readonly GpuProcessUsageReader _gpuUsage = new GpuProcessUsageReader();

	public PrivacyConsentMonitor()
	{
		_pollTimer = new Timer(_ => QueueRefresh(), null, Timeout.Infinite, Timeout.Infinite);
	}

	public void SetEnabled(bool enabled)
	{
		if (enabled == _enabled) return;
		lock (_gate)
		{
			if (_disposed || enabled == _enabled) return;
			_enabled = enabled;
			if (!enabled)
			{
				_pollTimer.Change(Timeout.Infinite, Timeout.Infinite);
				_encoder = new();
				Snapshot = PrivacySnapshot.None;
				AllSensorUses = FilteredSensorUses = [];
			}
			QueueWorker();
		}
	}

	private void WatchCapability(string capability)
	{
		RegistryWatch watch = new RegistryWatch(ConsentStorePath + "\\" + capability);
		if (!watch.IsOpen())
		{
			watch.Dispose();
			PlatformLog.Log("Privacy: no consent store for " + capability + " on this build.");
		}
		else
		{
			watch.Changed += QueueRefresh;
			_registryWatches.Add(watch);
		}
	}

	public void SetMicrophoneInUse(bool microphoneInUse)
	{
		lock (_gate)
		{
			if (_microphoneInUse == microphoneInUse)
			{
				return;
			}
			_microphoneInUse = microphoneInUse;
		}
		QueueRefresh();
	}

	public void UpdateMicrophoneActivity(bool microphoneInUse, IReadOnlyList<string> microphoneApps)
	{
		lock (_gate)
		{
			if (_microphoneInUse == microphoneInUse && _microphoneApps.SequenceEqual(microphoneApps, StringComparer.OrdinalIgnoreCase))
			{
				return;
			}
			_screenSessions.UpdateRunningApps(microphoneApps, DateTime.UtcNow.ToFileTimeUtc());
			_microphoneInUse = microphoneInUse;
			_microphoneApps = microphoneApps;
		}
		QueueRefresh();
	}

	public void SetIgnoredApps(IReadOnlyCollection<string> ignoredApps)
	{
		lock (_gate)
		{
			if (_ignoredApps.SequenceEqual(ignoredApps, StringComparer.OrdinalIgnoreCase))
			{
				return;
			}
			_ignoredApps = ignoredApps;
		}
		QueueRefresh();
	}

	private void QueueRefresh()
	{
		lock (_gate)
			if (_enabled) QueueWorker();
	}

	// The same worker owns the registry subscriptions and scans; never join registry threads on a frame.
	private void QueueWorker()
	{
		_generation++;
		_refreshPending = true;
		if (_refreshWorkerActive) return;
		_refreshWorkerActive = true;
		ThreadPool.UnsafeQueueUserWorkItem(static monitor => monitor.RefreshSnapshot(), this, preferLocal: false);
	}

	private void RefreshSnapshot()
	{
		while (true)
		{
			lock (_gate)
			{
				if (!_refreshPending)
				{
					_refreshWorkerActive = false;
					return;
				}
				_refreshPending = false;
			}
			if (!_enabled)
			{
				StopWatching();
				continue;
			}
			try
			{
				if (!_watching)
				{
					WatchCapability("webcam");
					foreach (string capability in ScreenCapabilities) WatchCapability(capability);
					_watching = true;
				}
				RefreshSnapshotCore();
			}
			catch (Exception error)
			{
				if (!_watching) StopWatching();
				PlatformLog.Log("Privacy monitor: " + error.Message);
			}
		}
	}

	private void RefreshSnapshotCore()
	{
		long generation;
		IReadOnlyCollection<string> ignoredApps;
		IReadOnlyList<string> microphoneApps;
		bool microphoneInUse;
		lock (_gate)
		{
			if (!_enabled)
				return;
			generation = _generation;
			ignoredApps = _ignoredApps;
			microphoneApps = _microphoneApps;
			microphoneInUse = _microphoneInUse;
		}

		var consent = new PrivacyConsentStore();
		var cameras = ReadSensorUses("webcam", Sensor.Camera, consent);
		var screens = ScreenCapabilities.SelectMany(capability => ReadSensorUses(capability, Sensor.Screen, consent)).ToArray();
		// ReadSensorUses already applies the active-session and process checks.
		// Use that same observation for the flags and polling decision.
		bool cameraInUse = cameras.Count != 0;
		bool screenInUse = screens.Length != 0;
		var discordApps = EncodeAppTracker.FilterDiscordProcesses(microphoneApps);
		var encoding = SampleEncoderProcesses(discordApps);
		long now = DateTime.UtcNow.ToFileTimeUtc();
		lock (_gate)
		{
			if (!_enabled || generation != _generation)
				return;

			_screenSessions.ReconcileSessions(screens.Select(session => (session.Use.Id, session.Start)));
			var activeScreens = screens.Where(session => _screenSessions.ObserveSession(session.Use.Id, session.Start))
				.Select(session => session.Use).ToArray();
			var cameraIds = cameras.Select(session => session.Use.Id).ToArray();
			var encodedScreens = _encoder.GetEncodedApps(encoding, cameraIds, now)
				.Where(id => !activeScreens.Any(screen => SensorActivityReader.NormalizeProcessName(screen.Id) == SensorActivityReader.NormalizeProcessName(id)))
				.Select(id => new SensorUse(Sensor.Screen, id)).ToArray();

			var uses = new List<SensorUse>();
			uses.AddRange(microphoneApps.Select(id => new SensorUse(Sensor.Microphone, id)));
			uses.AddRange(cameras.Select(session => session.Use));
			uses.AddRange(activeScreens);
			uses.AddRange(encodedScreens);
			var allUses = uses.AsReadOnly();
			var filtered = SensorActivityReader.FilterIgnoredProcesses(allUses, ignoredApps);
			var snapshot = new PrivacySnapshot(
				microphoneInUse && (microphoneApps.Count == 0 || filtered.Any(use => use.Sensor == Sensor.Microphone)),
				cameraInUse && filtered.Any(use => use.Sensor == Sensor.Camera),
				(screenInUse || encodedScreens.Length != 0) && filtered.Any(use => use.Sensor == Sensor.Screen));
			_pollTimer.Change(cameraInUse || screenInUse || discordApps.Count > 0 ? ActivePollMs : Timeout.Infinite, Timeout.Infinite);
			if (snapshot == Snapshot && allUses.SequenceEqual(AllSensorUses) && filtered.SequenceEqual(FilteredSensorUses))
				return;
			AllSensorUses = allUses;
			FilteredSensorUses = filtered;
			Snapshot = snapshot;
		}
		if (_disposed)
			return;
		PrivacyChanged?.Invoke();
	}

	private static IReadOnlyList<(SensorUse Use, long Start)> ReadSensorUses(string capability, Sensor sensor, PrivacyConsentStore consent)
	{
		List<(SensorUse, long)> uses = new List<(SensorUse, long)>();
		try
		{
			using RegistryKey? capabilityKey = Registry.CurrentUser.OpenSubKey(ConsentStorePath + "\\" + capability);
			if (capabilityKey == null)
			{
				return uses;
			}
			string[] appNames = capabilityKey.GetSubKeyNames();
			foreach (string appName in appNames)
			{
				using RegistryKey? appKey = capabilityKey.OpenSubKey(appName);
				if (appKey == null)
				{
					continue;
				}
				if (ActiveSessionStart(appKey, appName, false, consent) is long appStart)
				{
					uses.Add((new SensorUse(sensor, appName), appStart));
				}
				string[] processNames = appKey.GetSubKeyNames();
				foreach (string processName in processNames)
				{
					using RegistryKey? processKey = appKey.OpenSubKey(processName);
					if (processKey != null && ActiveSessionStart(processKey, processName, true, consent) is long processStart)
					{
						uses.Add((new SensorUse(sensor, SensorActivityReader.NormalizeProcessId(processName)), processStart));
					}
				}
			}
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Privacy apps for " + capability + ": " + exception.Message);
		}
		return uses;
	}

	private static long? ActiveSessionStart(RegistryKey sessionKey, string appKeyName, bool nonPackaged, PrivacyConsentStore consent)
	{
		var session = new AppSessionLog.SessionSnapshot(appKeyName, nonPackaged,
			sessionKey.GetValue("LastUsedTimeStart") as long?, sessionKey.GetValue("LastUsedTimeStop") as long?);
		return session.IsStarted && AppSessionLog.ShouldShowSession(session, CurrentApp, consent.GetCachedProcessRunningState, consent.IsPackageRunning)
			? session.Start : null;
	}

	private IReadOnlyList<EncoderSample> SampleEncoderProcesses(IReadOnlyList<string> processNames)
	{
		if (processNames.Count == 0)
		{
			return Array.Empty<EncoderSample>();
		}
		List<EncoderSample> list = new List<EncoderSample>();
		foreach (string item in processNames)
		{
			try
			{
				Process[] processesByName = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(item));
				foreach (Process process in processesByName)
				{
					using (process)
					{
						list.Add(new EncoderSample(item, process.Id, _gpuUsage.ReadProcessVideoEncodeTime(process.Id)));
					}
				}
			}
			catch (Exception exception)
			{
				PlatformLog.Log("Privacy encode time for " + SensorActivityReader.NormalizeProcessName(item) + ": " + exception.Message);
			}
		}
		return list;
	}

	public static IReadOnlyList<string> GetRecentSensorApps()
	{
		List<string> appIds = new List<string>();
		DateTimeOffset now = DateTimeOffset.Now;
		string[] capabilities = ["microphone", "webcam", .. ScreenCapabilities];
		foreach (string capability in capabilities)
		{
			try
			{
				using RegistryKey? capabilityKey = Registry.CurrentUser.OpenSubKey(ConsentStorePath + "\\" + capability);
				if (capabilityKey == null)
				{
					continue;
				}
				foreach (string appName in capabilityKey.GetSubKeyNames())
				{
					using RegistryKey? appKey = capabilityKey.OpenSubKey(appName);
					if (appKey == null)
					{
						continue;
					}
					if (WasUsedRecently(appKey, now))
					{
						appIds.Add(appName);
					}
					foreach (string processName in appKey.GetSubKeyNames())
					{
						using RegistryKey? processKey = appKey.OpenSubKey(processName);
						if (processKey != null && WasUsedRecently(processKey, now))
						{
							appIds.Add(SensorActivityReader.NormalizeProcessId(processName));
						}
					}
				}
			}
			catch (Exception exception)
			{
				PlatformLog.Log("Privacy recent apps for " + capability + ": " + exception.Message);
			}
		}
		return SensorActivityReader.DistinctProcesses(appIds);
	}

	private static bool WasUsedRecently(RegistryKey sessionKey, DateTimeOffset now)
	{
		if (sessionKey.GetValue("LastUsedTimeStart") != null && sessionKey.GetValue("LastUsedTimeStop") is long stopFileTime)
		{
			return SensorActivityReader.IsRecentFileTime(stopFileTime, now);
		}
		return false;
	}

	public void Dispose()
	{
		lock (_gate)
		{
			if (_disposed) return;
			_disposed = true;
			_enabled = false;
			_pollTimer.Dispose();
			if (_refreshWorkerActive)
			{
				_refreshPending = true;
				return;
			}
		}
		StopWatching();
	}

	private void StopWatching()
	{
		foreach (RegistryWatch item in _registryWatches)
		{
			item.Dispose();
		}
		_registryWatches.Clear();
		_watching = false;
	}
}
