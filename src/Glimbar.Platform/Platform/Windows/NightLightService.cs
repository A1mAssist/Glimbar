using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security;
using System.Threading;
using Glimbar.Windowing;
using Microsoft.Win32;
using Glimbar.Platform.Graphics;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Interop;

namespace Glimbar.Platform.Windows;

internal static class NightLightService
{
	private static class NightLightSettings
	{
		private const string CloudStoreKey = "Software\\Microsoft\\Windows\\CurrentVersion\\CloudStore\\Store\\DefaultAccount\\Current";

		private const long RefreshKeysMs = 30000L;

		private const long OverrideDurationMs = 3000L;

		private static readonly WindowsOnOffSetting _enabledSetting;

		private static readonly WindowsRangeSetting _strengthSetting;

		private static readonly WindowsButtonSetting _scheduleEnabledSetting;

		private static readonly WindowsButtonSetting _scheduleSunsetSetting;

		private const int RecordUpdateTimeoutMs = 1500;

		private const int ButtonTimeoutMs = 1500;

		private static readonly bool _testMode;

		private static readonly NightLightStateTracker _stateTracker;

		private static readonly string? _forceState;

		private static readonly long _bootUnixTime;

		private static string[] _cachedRegistryKeys;

		private static long _nextRegistryRefreshTicks;

		private static bool _registryFailureLogged;

		static NightLightSettings()
		{
			_enabledSetting = new WindowsOnOffSetting("SystemSettings_Display_BlueLight_ManualToggleQuickAction");
			_strengthSetting = new WindowsRangeSetting("SystemSettings_Display_BlueLight_ColorTemperature");
			_scheduleEnabledSetting = new WindowsButtonSetting("SystemSettings_Display_BlueLight_ManualToggleOn");
			_scheduleSunsetSetting = new WindowsButtonSetting("SystemSettings_Display_BlueLight_ManualToggleOff");
			_testMode = Environment.GetEnvironmentVariable("GLIMBAR_TEST_NIGHTLIGHT_SWITCH") == "dead";
			_stateTracker = new NightLightStateTracker();
			_forceState = Environment.GetEnvironmentVariable("GLIMBAR_TEST_NIGHTLIGHT_RECORD");
			_bootUnixTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - Environment.TickCount64 / 1000;
			_cachedRegistryKeys = Array.Empty<string>();
			_exitWatcherStarted = true;
		}

		public static bool IsSwitchAvailable()
		{
			return _enabledSetting.GetValue().HasValue;
		}

		public static bool IsEnabled()
		{
			long tickCount = Environment.TickCount64;
			long bootTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - tickCount / 1000;
			NightLightRecord? record = _forceState switch
			{
				"stale-on" => new NightLightRecord(true, _bootUnixTime - 86400),
				"stale-on-recent" => new NightLightRecord(true, _bootUnixTime + 60),
				_ => NightLightRegistryReader.SortRegistryKeys(ReadRecords())
			};
			return _stateTracker.Update(record, _enabledSetting.GetValue(), bootTime, tickCount);
		}

		public static bool? ToggleSwitch()
		{
			if (_enabledSetting.GetValue() is bool switchOn)
			{
				bool currentlyOn = IsEnabled();
				bool targetOn = !currentlyOn;
				Interlocked.Exchange(ref _lastPipeActivityTicks, Environment.TickCount64);
				if (!_testMode)
				{
					if (switchOn == targetOn && !_enabledSetting.TrySetValue(currentlyOn))
					{
						return null;
					}
					if (!_enabledSetting.TrySetValue(targetOn))
					{
						return null;
					}
				}
				_stateTracker.Apply(targetOn, Environment.TickCount64 + OverrideDurationMs);
				return targetOn;
			}
			return null;
		}

		public static void ToggleWithButtonFallback()
		{
			NightLightRecord? previousRecord = NightLightRegistryReader.SortRegistryKeys(ReadRecords());
			bool? previousSwitch = _enabledSetting.GetValue();
			if (ToggleSwitch() is bool targetOn)
			{
				bool recordChanged = WaitForRecordChange(targetOn, previousRecord);
				bool buttonPressed = false;
				if (!recordChanged)
				{
					buttonPressed = (targetOn ? _scheduleEnabledSetting : _scheduleSunsetSetting).TryPress(ButtonTimeoutMs);
					if (buttonPressed)
					{
						recordChanged = WaitForRecordChange(targetOn, previousRecord);
						_stateTracker.Apply(targetOn, Environment.TickCount64 + OverrideDurationMs);
					}
				}
				string requestDescription = $"asked for {DescribeSwitch(targetOn)} (switch was {DescribeSwitch(previousSwitch)}, record {DescribeSwitch(previousRecord?.On)}): ";
				string outcome;
				if (recordChanged)
				{
					outcome = (buttonPressed ? "done by Settings' own button, Windows' switch changed nothing" : "done");
				}
				else
				{
					outcome = (buttonPressed ? "Settings' own button pressed too, Windows wrote nothing down" : "Windows wrote nothing down, and Settings' own button does not apply");
				}
				PlatformLog.Log(requestDescription + outcome);
			}
			else
			{
				PlatformLog.Log($"pressed, but Windows' switch did not take it (switch {DescribeSwitch(previousSwitch)}, record {DescribeSwitch(previousRecord?.On)})");
			}
		}

		private static bool WaitForRecordChange(bool expectedOn, NightLightRecord? previousRecord)
		{
			long deadlineTicks = Environment.TickCount64 + RecordUpdateTimeoutMs;
			while (true)
			{
				if (NightLightStateTracker.HasRecordChanged(expectedOn, previousRecord, NightLightRegistryReader.SortRegistryKeys(ReadRecords())))
				{
					return true;
				}
				if (Environment.TickCount64 >= deadlineTicks)
				{
					break;
				}
				Thread.Sleep(50);
			}
			return false;
		}

		private static string DescribeSwitch(bool? enabled) => enabled switch
		{
			true => "on",
			false => "off",
			null => "unknown"
		};

		public static int? ReadStrength()
		{
			if (_strengthSetting.GetValue() is uint percent)
			{
				return (int)Math.Min(percent, 100u);
			}
			return null;
		}

		public static void SetStrengthAndEnable(int strength)
		{
			Interlocked.Exchange(ref _lastPipeActivityTicks, Environment.TickCount64);
			if (_strengthSetting.TrySetValue((uint)Math.Clamp(strength, 0, 100)) && !IsEnabled())
			{
				ToggleSwitch();
			}
		}

		private static List<byte[]?> ReadRecords()
		{
			var records = new List<byte[]?>();
			try
			{
				using RegistryKey? cloudStore = Registry.CurrentUser.OpenSubKey(CloudStoreKey);
				if (cloudStore == null)
				{
					return records;
				}
				long tickCount = Environment.TickCount64;
				if (tickCount >= _nextRegistryRefreshTicks)
				{
					_cachedRegistryKeys = NightLightRegistryReader.GetStateKeyPathsInPriorityOrder(cloudStore.GetSubKeyNames());
					_nextRegistryRefreshTicks = tickCount + RefreshKeysMs;
				}
				foreach (string name in _cachedRegistryKeys)
				{
					using RegistryKey? recordKey = cloudStore.OpenSubKey(name);
					records.Add(recordKey?.GetValue("Data") as byte[]);
				}
			}
			catch (Exception exception) when (exception is SecurityException or UnauthorizedAccessException or IOException)
			{
				if (!_registryFailureLogged)
				{
					PlatformLog.Log("Night light: " + exception.Message);
				}
				_registryFailureLogged = true;
			}
			return records;
		}
	}

	private static class NightLightPipeServer
	{
		private const long ReadThrottleMs = 900L;

		private const long IdleTimeoutMs = 30000L;

		private const long HelperRetryMs = 60000L;

		private const long ReconnectDelayMs = 5000L;

		private static readonly object PipeLock = new object();

		private const int ConnectTimeoutMs = 10000;

		private static NamedPipeServerStream? _pipe;

		private static StreamWriter? _writer;

		private static bool _pendingToggle;

		private static long _lastRequestTicks;

		private static long _lastWriteTicks;

		private static long _nextAttemptTicks;

		private static volatile bool _available = true;

		private static volatile bool _useInProcess;

		private static volatile bool _enabled;

		private static volatile int _strength = -1;

		private static int? _pendingStrength;

		private static int _pendingResponses;

		private static Timer? _idleTimer;

		private static bool _helperFailureLogged;
		private static int _readQueued;

		public static bool? CachedState => _available ? _enabled : null;

		public static void QueueRead()
		{
			if (Interlocked.Exchange(ref _readQueued, 1) != 0) return;
			ThreadPool.QueueUserWorkItem(static _ =>
			{
				try
				{
					if (!_useInProcess) TrySend("read", true);
				}
				finally { Volatile.Write(ref _readQueued, 0); }
			});
		}

		public static bool UseInProcessSettings()
		{
			return _useInProcess;
		}

		public static bool IsAvailable()
		{
			TrySend("read", true);
			return _available;
		}

		public static bool IsEnabled()
		{
			TrySend("read", true);
			return _enabled;
		}

		public static int? GetCachedStrength()
		{
			if (_strength < 0)
			{
				return null;
			}
			return _strength;
		}

		public static void QueueStrengthChange(int strength)
		{
			if (!_available)
			{
				return;
			}
			lock (PipeLock)
			{
				_pendingStrength = strength;
				_strength = strength;
				_enabled = true;
				if (_writer is not null && _pendingResponses == 0)
				{
					SendPendingStrength();
				}
				else if (_writer is null)
				{
					TrySend("read", false);
				}
			}
		}

		private static void SendPendingStrength()
		{
			if (_pendingStrength is not { } strength)
				return;
			_pendingStrength = null;
			TrySend(VolumeControlProtocol.FormatStrength(strength), false);
		}

		public static bool? RequestToggle()
		{
			lock (PipeLock)
			{
				if (!_available || !TrySend("toggle", false))
				{
					PlatformLog.Log("Night light: pressed, but " + (_available ? "its helper is not there" : "Windows says it cannot be switched here"));
					return null;
				}
				_enabled = !_enabled;
				return _enabled;
			}
		}

		private static bool TrySend(string command, bool throttleRead)
		{
			lock (PipeLock)
			{
				long now = Environment.TickCount64;
				_lastRequestTicks = now;
				if (throttleRead && _pipe != null && now - _lastWriteTicks < ReadThrottleMs)
				{
					return true;
				}
				if (_pipe == null && !TryStartHelper(now))
				{
					return false;
				}
				if (_writer is null)
				{
					if (command == "toggle")
					{
						_pendingToggle = true;
					}
					return true;
				}
				try
				{
					_writer.WriteLine(command);
					_pendingResponses++;
					_lastWriteTicks = now;
					return true;
				}
				catch (Exception error) when (error is IOException or ObjectDisposedException)
				{
					PlatformLog.Log("Night light: helper disconnected while sending a request: " + error.Message);
					ClosePipe(sendQuit: false);
					return false;
				}
			}
		}

		private static bool TryStartHelper(long nowTicks)
		{
			if (nowTicks < _nextAttemptTicks)
			{
				return false;
			}
			try
			{
				NamedPipeServerStream pipe = new NamedPipeServerStream(NightLightService.GetPipeName(Environment.ProcessId), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
				try
				{
					ProcessLauncher.StartHelperProcess($"{HelperSwitch} {Environment.ProcessId}");
				}
				catch
				{
					pipe.Dispose();
					throw;
				}
				_pipe = pipe;
				_writer = null;
				Thread thread = new Thread(() =>
				{
					ReadHelperResponses(pipe);
				});
				thread.IsBackground = true;
				thread.Name = "Glimbar night light";
				thread.Start();
				_idleTimer ??= new Timer(delegate
				{
					CloseIdlePipe();
				}, null, Timeout.Infinite, Timeout.Infinite);
				_idleTimer.Change(IdleTimeoutMs, IdleTimeoutMs);
				return true;
			}
			catch (Exception exception) when (exception is Win32Exception or IOException or InvalidOperationException)
			{
				_nextAttemptTicks = nowTicks + HelperRetryMs;
				_useInProcess = true;
				if (!_helperFailureLogged)
				{
					PlatformLog.Log("Night light: the helper did not start, switching in-process: " + exception.Message);
				}
				_helperFailureLogged = true;
				return false;
			}
		}

		private static void ReadHelperResponses(NamedPipeServerStream connectedPipe)
		{
			try
			{
				using (CancellationTokenSource cancellationTokenSource = new CancellationTokenSource(ConnectTimeoutMs))
				{
					connectedPipe.WaitForConnectionAsync(cancellationTokenSource.Token).GetAwaiter().GetResult();
				}
				lock (PipeLock)
				{
					if (_pipe != connectedPipe)
					{
						return;
					}
					_writer = new StreamWriter(connectedPipe, null, -1, leaveOpen: true)
					{
						AutoFlush = true
					};
					_writer.WriteLine(_pendingToggle ? "toggle" : "read");
					_pendingResponses = 1;
					_pendingToggle = false;
				}
				using StreamReader streamReader = new StreamReader(connectedPipe, null, detectEncodingFromByteOrderMarks: true, -1, leaveOpen: true);
				while (streamReader.ReadLine() is { } responseLine)
				{
					string? note = VolumeControlProtocol.TryParseNote(responseLine);
					if (note != null)
					{
						PlatformLog.Log("Night light: " + note);
						continue;
					}
					if (VolumeControlProtocol.TryParseToggle(responseLine) is not { } reply)
						continue;
					lock (PipeLock)
					{
						if (_pipe != connectedPipe)
							return;
						if (_pendingResponses > 0)
							_pendingResponses--;
						var (available, enabled, strength) = reply;
						_available = available;
						if (_pendingResponses > 0)
							continue;
						if (_pendingStrength.HasValue)
							SendPendingStrength();
						else
						{
							_enabled = enabled;
							_strength = strength ?? -1;
						}
					}
				}
			}
			catch (OperationCanceledException)
			{
				lock (PipeLock)
				{
					if (_pipe != connectedPipe)
						return;
					_nextAttemptTicks = Environment.TickCount64 + HelperRetryMs;
					_useInProcess = true;
					if (!_helperFailureLogged)
						PlatformLog.Log("Night light: the helper did not connect, switching in-process");
					_helperFailureLogged = true;
				}
			}
			catch (Exception error) when (error is IOException or ObjectDisposedException)
			{
				lock (PipeLock)
				{
					if (_pipe != connectedPipe)
						return;
					if (_pendingResponses > 0)
						PlatformLog.Log("Night light: helper disconnected before replying: " + error.Message);
				}
			}
			lock (PipeLock)
			{
				if (_pipe != connectedPipe)
					return;
				_nextAttemptTicks = Math.Max(_nextAttemptTicks, Environment.TickCount64 + ReconnectDelayMs);
				ClosePipe(sendQuit: false);
			}
		}

		private static void CloseIdlePipe()
		{
			lock (PipeLock)
			{
				if (_pipe != null && Environment.TickCount64 - _lastRequestTicks >= IdleTimeoutMs)
				{
					ClosePipe();
				}
			}
		}

		private static void ClosePipe(bool sendQuit = true)
		{
			var pipe = _pipe;
			var writer = _writer;
			_pipe = null;
			_writer = null;
			_pendingToggle = false;
			_pendingStrength = null;
			_pendingResponses = 0;
			try
			{
				if (sendQuit && writer is not null)
					writer.WriteLine("quit");
			}
			catch (Exception error) when (error is IOException or ObjectDisposedException)
			{
				// A helper that disconnected first needs no quit message.
				return;
			}
			finally
			{
				_idleTimer?.Change(Timeout.Infinite, Timeout.Infinite);
				try
				{
					pipe?.Dispose();
				}
				catch (IOException error)
				{
					PlatformLog.Log("Night light: closing the helper pipe failed: " + error.Message);
				}
			}
		}
	}

	public const string HelperSwitch = "--nightlight-helper";

	private const long ShutdownGraceMs = 5000L;

	private static volatile bool _exitWatcherStarted;

	private static long _lastPipeActivityTicks;

	private const long SettingsTimeoutMs = 4000L;

	private static bool UseHelper()
	{
		return !NightLightPipeServer.UseInProcessSettings();
	}

	// The in-process settings objects stay on the caller's UI thread; only pipe work is queued.
	internal static bool? ReadCardState(bool? previous, bool refresh)
	{
		if (!UseHelper())
			return refresh ? (NightLightSettings.IsSwitchAvailable() ? NightLightSettings.IsEnabled() : null) : previous;
		if (refresh) NightLightPipeServer.QueueRead();
		return NightLightPipeServer.CachedState;
	}

	public static bool IsAvailable()
	{
		if (!UseHelper())
		{
			return NightLightSettings.IsSwitchAvailable();
		}
		return NightLightPipeServer.IsAvailable();
	}

	public static bool IsEnabled()
	{
		if (!UseHelper())
		{
			return NightLightSettings.IsEnabled();
		}
		return NightLightPipeServer.IsEnabled();
	}

	public static bool? Toggle()
	{
		if (!UseHelper())
		{
			return NightLightSettings.ToggleSwitch();
		}
		return NightLightPipeServer.RequestToggle();
	}

	public static int? GetStrength()
	{
		if (!UseHelper())
		{
			return NightLightSettings.ReadStrength();
		}
		return NightLightPipeServer.GetCachedStrength();
	}

	public static void SetStrength(int strength)
	{
		if (UseHelper())
		{
			NightLightPipeServer.QueueStrengthChange(strength);
		}
		else
		{
			NightLightSettings.SetStrengthAndEnable(strength);
		}
	}

	internal static void WaitForPendingChanges()
	{
		if (!_exitWatcherStarted) return;
		long remainingGraceMs = Interlocked.Read(in _lastPipeActivityTicks) + ShutdownGraceMs - Environment.TickCount64;
		if (remainingGraceMs > 0)
			Thread.Sleep((int)remainingGraceMs);
	}

	private static void CompleteShutdown(int exitCode)
	{
		if (_exitWatcherStarted)
		{
			WaitForPendingChanges();
			PlatformLog.Flush();
			Win32NativeApi.TerminateProcess(Win32NativeApi.GetCurrentProcess(), (uint)exitCode);
		}
	}

	public static int RunHelperCommand(string[] args)
	{
		if (args.Length < 2 || !int.TryParse(args[1], out var parentProcessId))
		{
			return 1;
		}
		WatchParent(parentProcessId);
		using NamedPipeClientStream namedPipeClientStream = new NamedPipeClientStream(".", GetPipeName(parentProcessId), PipeDirection.InOut);
		try
		{
			namedPipeClientStream.Connect(5000);
		}
		catch (TimeoutException)
		{
			return 1;
		}
		try
		{
			using StreamReader streamReader = new StreamReader(namedPipeClientStream, null, detectEncodingFromByteOrderMarks: true, -1, leaveOpen: true);
			using StreamWriter streamWriter = new StreamWriter(namedPipeClientStream, null, -1, leaveOpen: true)
			{
				AutoFlush = true
			};
			ConcurrentQueue<string> notes = new ConcurrentQueue<string>();
			PlatformLog.Sink = notes.Enqueue;
			long startedAtTicks = Environment.TickCount64;
			while (streamReader.ReadLine() is { } line)
			{
				string command = line.Trim();
				if (command == "quit")
				{
					break;
				}
				int? strength = VolumeControlProtocol.TryParseStrength(command);
				if (command is "toggle" or "read" || strength.HasValue)
				{
					bool settingsAvailable = WaitForSettings(startedAtTicks);
					if (settingsAvailable && command == "toggle")
					{
						NightLightSettings.ToggleWithButtonFallback();
					}
					if (settingsAvailable && strength is int percent)
					{
						NightLightSettings.SetStrengthAndEnable(percent);
					}
					while (notes.TryDequeue(out var note))
					{
						streamWriter.WriteLine(VolumeControlProtocol.PrefixNote(note));
					}
					streamWriter.WriteLine(VolumeControlProtocol.FormatToggle(settingsAvailable, settingsAvailable && NightLightSettings.IsEnabled(), settingsAvailable ? NightLightSettings.ReadStrength() : ((int?)null)));
				}
			}
		}
		catch (Exception exception) when (exception is IOException or ObjectDisposedException)
		{
			CompleteShutdown(0);
			return 0;
		}
		CompleteShutdown(0);
		return 0;
	}

	private static bool WaitForSettings(long startedAtTicks)
	{
		bool available = NightLightSettings.IsSwitchAvailable();
		while (!available && Environment.TickCount64 - startedAtTicks < SettingsTimeoutMs)
		{
			Thread.Sleep(100);
			available = NightLightSettings.IsSwitchAvailable();
		}
		return available;
	}

	private static string GetPipeName(int parentProcessId)
	{
		return $"Glimbar.NightLight.{parentProcessId}";
	}

	private static void WatchParent(int parentProcessId)
	{
		try
		{
			Process parent = Process.GetProcessById(parentProcessId);
			Thread thread = new Thread(() =>
			{
				parent.WaitForExit();
				CompleteShutdown(0);
				Environment.Exit(0);
			});
			thread.IsBackground = true;
			thread.Name = "Glimbar night light parent";
			thread.Start();
		}
		catch (ArgumentException)
		{
			Environment.Exit(0);
		}
	}
}
